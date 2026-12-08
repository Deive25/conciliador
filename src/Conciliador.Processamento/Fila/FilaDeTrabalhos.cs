using System.Runtime.ExceptionServices;
using Conciliador.Processamento.Conciliacoes;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Importacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Conciliador.Processamento.Fila;

/// <summary>
/// A fila no PostgreSQL (ADR 0005). Cada trabalho roda numa transação: <c>FOR UPDATE SKIP LOCKED</c> pega o mais antigo
/// que ninguém pegou (e que não está esperando uma importação anterior), e a trava dura até o <c>COMMIT</c>. Um <c>SAVEPOINT</c> logo depois da trava deixa desfazer só o
/// que o trabalho gravou, contar a tentativa e seguir com a trava ainda presa, sem que outro processador pegue o trabalho no meio.
/// </summary>
public sealed class FilaDeTrabalhos(
    IServiceScopeFactory escopos,
    OpcoesDeImportacao opcoes,
    TimeProvider relogio,
    ILogger<FilaDeTrabalhos> log)
{
    public const int MaximoDeTentativas = 3;

    private const string Savepoint = "trabalho";

    /// <summary>
    /// Pega e processa o trabalho pendente mais antigo. Devolve <c>false</c> quando não havia nenhum (ou todos estavam
    /// travados por outro processador), sem esperar. Cancelamento e falha do próprio banco sobem como exceção e não
    /// contam tentativa: a transação é desfeita e o trabalho volta como estava.
    /// </summary>
    public async Task<bool> ProcessarProximoAsync(CancellationToken parada)
    {
        await using var escopo = escopos.CreateAsyncScope();
        var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();

        // Sem o COMMIT, o dispose desfaz a transação (e o PostgreSQL faz o mesmo se o processo morrer).
        await using var transacao = await banco.Database.BeginTransactionAsync(parada);

        // O SQL tem de continuar sendo o do FOR UPDATE SKIP LOCKED: sem ele dois processadores pegariam o mesmo trabalho.
        // ToListAsync (e não FirstOrDefault) para o EF não compor mais nada em cima do SQL.
        // A conciliação espera as importações criadas antes dela (plano do 1.4, decisão 9): uma importação em andamento
        // noutro processador ainda está Pendente para quem consulta. Uma que falhou, ou uma criada depois, não segura nada.
        var trabalhos = await banco.Trabalhos
            .FromSql($"""
                SELECT * FROM trabalhos
                WHERE situacao = 'Pendente'
                  AND NOT (tipo = 'Conciliacao' AND EXISTS (
                    SELECT 1 FROM trabalhos i
                    WHERE i.tipo = 'Importacao' AND i.situacao = 'Pendente' AND i.id < trabalhos.id))
                ORDER BY id FOR UPDATE SKIP LOCKED LIMIT 1
                """)
            .ToListAsync(parada);
        var trabalho = trabalhos.FirstOrDefault();
        if (trabalho is null)
        {
            return false;
        }

        var trabalhoId = trabalho.Id;
        var ehImportacao = trabalho.Tipo == TipoDeTrabalho.Importacao;

        // A fila despacha pelo tipo: só a importação tem arquivo para apagar e a marca "falhou" para pôr.
        Importacao? importacao = null;
        ConciliacaoGravada? conciliacao = null;
        if (ehImportacao)
        {
            importacao = await banco.Importacoes.SingleAsync(i => i.TrabalhoId == trabalhoId, parada);
        }
        else
        {
            conciliacao = await banco.Conciliacoes.SingleAsync(c => c.TrabalhoId == trabalhoId, parada);
        }

        var nomeDoArquivo = importacao?.Arquivo;
        var importacaoId = importacao?.Id;
        var rotulo = ehImportacao ? $"Importação {importacao!.Id}" : $"Conciliação {conciliacao!.Id}";

        await transacao.CreateSavepointAsync(Savepoint, parada);

        bool terminou;
        try
        {
            if (importacao is not null)
            {
                var importador = escopo.ServiceProvider.GetRequiredService<ImportadorDeArquivos>();
                var desfecho = await importador.ImportarAsync(banco, importacao, parada);
                trabalho.Situacao = desfecho == DesfechoDaImportacao.Concluida ? SituacaoDoTrabalho.Concluido : SituacaoDoTrabalho.Falhou;
            }
            else
            {
                var executor = escopo.ServiceProvider.GetRequiredService<ExecutorDeConciliacoes>();
                await executor.ExecutarAsync(banco, conciliacao!, parada);
                trabalho.Situacao = SituacaoDoTrabalho.Concluido;
            }

            trabalho.Erro = null;
            trabalho.AtualizadoEm = relogio.GetUtcNow();
            await banco.SaveChangesAsync(parada);
            await transacao.CommitAsync(parada);
            terminou = true;
            log.LogInformation("{Trabalho} processada: {Situacao}.", rotulo, trabalho.Situacao);
        }
        // A parada do host não é falha do trabalho. Qualquer outra exceção é "inesperada" e conta tentativa.
        catch (Exception erro) when (!(erro is OperationCanceledException && parada.IsCancellationRequested))
        {
            // Se até o ROLLBACK TO SAVEPOINT falhar, o banco é que caiu: a tentativa não conta e sobe a exceção ORIGINAL
            // do trabalho (o motivo verdadeiro, ex.: 57P01), e não a "Transaction is already completed" do rollback.
            try
            {
                await transacao.RollbackToSavepointAsync(Savepoint, parada);
            }
            catch
            {
                ExceptionDispatchInfo.Throw(erro);
            }

            // As entidades rastreadas ficaram com o estado do trabalho desfeito: recomeça do que está no banco.
            banco.ChangeTracker.Clear();
            var atual = await banco.Trabalhos.SingleAsync(t => t.Id == trabalhoId, parada);

            atual.Tentativas++;
            atual.Erro = erro.GetBaseException().Message;
            atual.AtualizadoEm = relogio.GetUtcNow();
            terminou = atual.Tentativas >= MaximoDeTentativas;
            if (terminou)
            {
                atual.Situacao = SituacaoDoTrabalho.Falhou;
                if (importacaoId is not null)
                {
                    await banco.Importacoes.Where(i => i.Id == importacaoId)
                        .ExecuteUpdateAsync(s => s.SetProperty(i => i.Falhou, true), parada);
                }
            }

            await banco.SaveChangesAsync(parada);
            await transacao.CommitAsync(parada);
            log.LogWarning(
                "{Trabalho}: tentativa {Tentativa} de {Maximo} falhou: {Motivo}",
                rotulo, atual.Tentativas, MaximoDeTentativas, atual.Erro);
        }

        if (terminou && nomeDoArquivo is not null)
        {
            ApagarArquivo(nomeDoArquivo);
        }

        return true;
    }

    /// <summary>O arquivo sai da pasta depois do COMMIT. Se não der, só registra: o trabalho já terminou.</summary>
    private void ApagarArquivo(string nome)
    {
        var caminho = Path.Combine(opcoes.PastaDeEntrada, nome);
        try
        {
            if (!File.Exists(caminho))
            {
                log.LogWarning("O arquivo {Arquivo} já não estava na pasta de entrada.", nome);
                return;
            }

            File.Delete(caminho);
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Não foi possível apagar o arquivo {Arquivo}: {Motivo}", nome, erro.Message);
        }
    }
}
