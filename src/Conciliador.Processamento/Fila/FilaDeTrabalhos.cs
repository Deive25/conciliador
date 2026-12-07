using System.Runtime.ExceptionServices;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Importacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Conciliador.Processamento.Fila;

/// <summary>
/// A fila no PostgreSQL (ADR 0005). Cada trabalho roda numa transação: <c>FOR UPDATE SKIP LOCKED</c> pega o mais antigo
/// que ninguém pegou, e a trava dura até o <c>COMMIT</c>. Um <c>SAVEPOINT</c> logo depois da trava deixa desfazer só o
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
        var importador = escopo.ServiceProvider.GetRequiredService<ImportadorDeArquivos>();

        // Sem o COMMIT, o dispose desfaz a transação (e o PostgreSQL faz o mesmo se o processo morrer).
        await using var transacao = await banco.Database.BeginTransactionAsync(parada);

        // O SQL tem de continuar sendo o do FOR UPDATE SKIP LOCKED: sem ele dois processadores pegariam o mesmo trabalho.
        // ToListAsync (e não FirstOrDefault) para o EF não compor mais nada em cima do SQL.
        var trabalhos = await banco.Trabalhos
            .FromSql($"SELECT * FROM trabalhos WHERE situacao = 'Pendente' ORDER BY id FOR UPDATE SKIP LOCKED LIMIT 1")
            .ToListAsync(parada);
        var trabalho = trabalhos.FirstOrDefault();
        if (trabalho is null)
        {
            return false;
        }

        var trabalhoId = trabalho.Id;
        var importacao = await banco.Importacoes.SingleAsync(i => i.TrabalhoId == trabalhoId, parada);
        var nomeDoArquivo = importacao.Arquivo;
        var importacaoId = importacao.Id;

        await transacao.CreateSavepointAsync(Savepoint, parada);

        bool apagarArquivo;
        try
        {
            var desfecho = await importador.ImportarAsync(banco, importacao, parada);

            trabalho.Situacao = desfecho == DesfechoDaImportacao.Concluida ? SituacaoDoTrabalho.Concluido : SituacaoDoTrabalho.Falhou;
            trabalho.Erro = null;
            trabalho.AtualizadoEm = relogio.GetUtcNow();
            await banco.SaveChangesAsync(parada);
            await transacao.CommitAsync(parada);
            apagarArquivo = true;
            log.LogInformation("Importação {Importacao} processada: {Situacao}.", importacaoId, trabalho.Situacao);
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
            apagarArquivo = atual.Tentativas >= MaximoDeTentativas;
            if (apagarArquivo)
            {
                atual.Situacao = SituacaoDoTrabalho.Falhou;
                await banco.Importacoes.Where(i => i.Id == importacaoId)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.Falhou, true), parada);
            }

            await banco.SaveChangesAsync(parada);
            await transacao.CommitAsync(parada);
            log.LogWarning(
                "Importação {Importacao}: tentativa {Tentativa} de {Maximo} falhou: {Motivo}",
                importacaoId, atual.Tentativas, MaximoDeTentativas, atual.Erro);
        }

        if (apagarArquivo)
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
