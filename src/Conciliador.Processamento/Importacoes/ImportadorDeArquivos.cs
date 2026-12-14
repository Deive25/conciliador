using System.Diagnostics;
using Conciliador.Dominio.Leitura;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Conciliador.Processamento.Importacoes;

public enum DesfechoDaImportacao
{
    /// <summary>As linhas foram gravadas e as contagens guardadas na importação.</summary>
    Concluida,

    /// <summary>O arquivo tem erros: a importação ficou <c>Falhou</c>, com os erros, e nada foi gravado. Não é exceção.</summary>
    RecusadaPorErros,
}

/// <summary>
/// Importa um arquivo dentro da transação que a fila abriu (ADR 0005): lê com os leitores do 1.2, grava cada linha
/// válida por <c>COPY</c> binário numa tabela temporária, confere as regras de conjunto em SQL e, sem erro nenhum,
/// grava nas tabelas finais, sob uma trava consultiva por tipo, com <c>UPDATE</c> e <c>INSERT</c> (sem <c>ON CONFLICT</c>). Nada do arquivo fica na memória: o <c>COPY</c> recebe uma linha por vez.
/// </summary>
public sealed class ImportadorDeArquivos(OpcoesDeImportacao opcoes, ILogger<ImportadorDeArquivos> log)
{
    private const int MaximoDeErros = 100;

    /// <summary>
    /// O último passo é o <c>UPDATE</c> da importação (as contagens, ou os erros): se ele falhar, o que foi gravado
    /// antes volta junto, porque a fila desfaz tudo até o <c>SAVEPOINT</c>.
    /// </summary>
    public async Task<DesfechoDaImportacao> ImportarAsync(ConciliadorDbContext banco, Importacao importacao, CancellationToken parada)
    {
        try
        {
            return await ImportarSemTraduzirTempoLimiteAsync(banco, importacao, parada);
        }
        // O Npgsql avisa o estouro como NpgsqlException com TimeoutException por dentro. Só ele é traduzido; o resto sobe como veio.
        // Sem a exceção original como interna: a fila grava a mensagem da exceção base, que precisa ser esta.
        catch (Exception erro) when (erro is TimeoutException || erro is NpgsqlException { InnerException: TimeoutException })
        {
            throw new TimeoutException(
                $"A importação passou do tempo limite de {TempoLimitePorExtenso()} por comando (Importacao:TempoLimiteDoComando).");
        }
    }

    private async Task<DesfechoDaImportacao> ImportarSemTraduzirTempoLimiteAsync(
        ConciliadorDbContext banco, Importacao importacao, CancellationToken parada)
    {
        if (banco.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("O importador precisa rodar dentro da transação da fila.");
        }

        var tipo = importacao.Tipo;
        var erros = new ColetorDeErros();
        var validas = 0;

        // O tempo de cada etapa vai para o log, numa linha por importação: é a evidência de onde o tempo é gasto.
        var cronometro = Stopwatch.StartNew();

        await using (var arquivo = AbrirArquivo(importacao))
        {
            validas = tipo == TipoDeImportacao.Vendas
                ? await CopiarVendasAsync(banco, arquivo, erros, parada)
                : await CopiarParcelasAsync(banco, arquivo, erros, parada);
        }

        var leituraMs = cronometro.ElapsedMilliseconds;
        cronometro.Restart();

        // Sem nenhuma linha e sem nenhum erro, só havia o cabeçalho.
        if (validas == 0 && erros.Total == 0)
        {
            var registro = tipo == TipoDeImportacao.Vendas ? "venda" : "parcela";
            erros.Adicionar(new ErroDeLeitura(1, null, $"O arquivo não tem nenhuma {registro}: depois do cabeçalho, inclua ao menos uma {registro}."));
        }

        // Com erro de linha, as regras de conjunto não rodam: uma parcela com erro de campo pareceria faltar.
        if (erros.Total == 0)
        {
            await CriarTabelaDeErrosAsync(banco, parada);
            await ConferirRegrasDeConjuntoAsync(banco, tipo, erros, parada);
        }

        var regrasMs = cronometro.ElapsedMilliseconds;
        cronometro.Restart();

        if (erros.Total > 0)
        {
            importacao.Falhou = true;
            importacao.TotalErros = erros.Total;
            importacao.Erros.AddRange(erros.Guardados);
            await banco.SaveChangesAsync(parada);
            RegistrarTempos(importacao.Id, validas, leituraMs, regrasMs, cronometro.ElapsedMilliseconds);
            return DesfechoDaImportacao.RecusadaPorErros;
        }

        var (lidas, novas, atualizadas) = tipo == TipoDeImportacao.Vendas
            ? await GravarAsync(banco, SqlDoImportador.GravarVendas, importacao.Id, parada)
            : await GravarAsync(banco, SqlDoImportador.GravarParcelas, importacao.Id, parada);

        importacao.Lidas = lidas;
        importacao.Novas = novas;
        importacao.Atualizadas = atualizadas;
        importacao.SemMudanca = lidas - novas - atualizadas;
        await banco.SaveChangesAsync(parada);
        RegistrarTempos(importacao.Id, validas, leituraMs, regrasMs, cronometro.ElapsedMilliseconds);
        return DesfechoDaImportacao.Concluida;
    }

    private void RegistrarTempos(long importacaoId, int linhas, long leituraMs, long regrasMs, long gravacaoMs) =>
        log.LogInformation(
            "Importação {ImportacaoId}: {Linhas} linhas; leitura e COPY em {LeituraMs} ms, regras de conjunto em {RegrasMs} ms, gravação em {GravacaoMs} ms.",
            importacaoId, linhas, leituraMs, regrasMs, gravacaoMs);

    private FileStream AbrirArquivo(Importacao importacao)
    {
        var caminho = Path.Combine(opcoes.PastaDeEntrada, importacao.Arquivo);
        try
        {
            return new FileStream(
                caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception erro) when (erro is FileNotFoundException or DirectoryNotFoundException)
        {
            // Sem a exceção original como interna: a fila grava a mensagem da exceção base, que precisa ser esta.
            throw new FileNotFoundException($"O arquivo {importacao.Arquivo} não está na pasta de entrada.");
        }
    }

    // ------------------------------------------------------------------ leitura e COPY

    private async Task<int> CopiarVendasAsync(
        ConciliadorDbContext banco, Stream arquivo, ColetorDeErros erros, CancellationToken parada)
    {
        await ExecutarAsync(banco, SqlDoImportador.CriarTemporariaDeVendas, parada);

        var validas = 0;
        await using var copia = await Conexao(banco).BeginBinaryImportAsync(SqlDoImportador.CopiarVendas, parada);
        copia.Timeout = opcoes.TempoLimiteDoComando;
        await foreach (var lida in LeitorDeVendas.LerAsync(arquivo, parada))
        {
            if (lida.Registro is not { } venda)
            {
                erros.Adicionar(lida.Erros);
                continue;
            }

            // Depois do primeiro erro o arquivo vai ser recusado: só continua lendo, para contar e guardar os erros.
            if (erros.Total > 0)
            {
                continue;
            }

            await copia.StartRowAsync(parada);
            await copia.WriteAsync(lida.Linha, NpgsqlDbType.Integer, parada);
            await copia.WriteAsync(venda.IdVenda, NpgsqlDbType.Varchar, parada);
            await copia.WriteAsync(venda.DataHora, NpgsqlDbType.Timestamp, parada);
            await copia.WriteAsync(venda.Valor, NpgsqlDbType.Numeric, parada);
            await copia.WriteAsync(venda.Forma.ToString(), NpgsqlDbType.Text, parada);
            if (venda.Bandeira is { } bandeira)
            {
                await copia.WriteAsync(bandeira.ToString(), NpgsqlDbType.Text, parada);
            }
            else
            {
                await copia.WriteNullAsync(parada);
            }

            await copia.WriteAsync(venda.Parcelas, NpgsqlDbType.Integer, parada);
            if (venda.Nsu is { } nsu)
            {
                await copia.WriteAsync(nsu, NpgsqlDbType.Bigint, parada);
            }
            else
            {
                await copia.WriteNullAsync(parada);
            }

            await copia.WriteAsync(venda.Situacao.ToString(), NpgsqlDbType.Text, parada);
            validas++;
        }

        await copia.CompleteAsync(parada);
        return validas;
    }

    private async Task<int> CopiarParcelasAsync(
        ConciliadorDbContext banco, Stream arquivo, ColetorDeErros erros, CancellationToken parada)
    {
        await ExecutarAsync(banco, SqlDoImportador.CriarTemporariaDeParcelas, parada);

        var validas = 0;
        await using var copia = await Conexao(banco).BeginBinaryImportAsync(SqlDoImportador.CopiarParcelas, parada);
        copia.Timeout = opcoes.TempoLimiteDoComando;
        await foreach (var lida in LeitorDeRecebiveis.LerAsync(arquivo, parada))
        {
            if (lida.Registro is not { } parcela)
            {
                erros.Adicionar(lida.Erros);
                continue;
            }

            if (erros.Total > 0)
            {
                continue;
            }

            await copia.StartRowAsync(parada);
            await copia.WriteAsync(lida.Linha, NpgsqlDbType.Integer, parada);
            await copia.WriteAsync(parcela.Nsu, NpgsqlDbType.Bigint, parada);
            await copia.WriteAsync(parcela.Autorizacao, NpgsqlDbType.Varchar, parada);
            await copia.WriteAsync(parcela.DataHoraVenda, NpgsqlDbType.Timestamp, parada);
            await copia.WriteAsync(parcela.Bandeira.ToString(), NpgsqlDbType.Text, parada);
            await copia.WriteAsync(parcela.Modalidade.ToString(), NpgsqlDbType.Text, parada);
            await copia.WriteAsync(parcela.Numero, NpgsqlDbType.Integer, parada);
            await copia.WriteAsync(parcela.TotalParcelas, NpgsqlDbType.Integer, parada);
            await copia.WriteAsync(parcela.FinalCartao, NpgsqlDbType.Varchar, parada);
            await copia.WriteAsync(parcela.ValorBruto, NpgsqlDbType.Numeric, parada);
            await copia.WriteAsync(parcela.Taxa, NpgsqlDbType.Numeric, parada);
            await copia.WriteAsync(parcela.ValorLiquido, NpgsqlDbType.Numeric, parada);
            await copia.WriteAsync(parcela.DataPagamento, NpgsqlDbType.Date, parada);
            await copia.WriteAsync(parcela.Situacao.ToString(), NpgsqlDbType.Text, parada);
            validas++;
        }

        await copia.CompleteAsync(parada);
        return validas;
    }

    // ------------------------------------------------------------------ regras de conjunto

    private Task CriarTabelaDeErrosAsync(ConciliadorDbContext banco, CancellationToken parada) =>
        ExecutarAsync(banco, SqlDoImportador.CriarTabelaDeErros, parada);

    private async Task ConferirRegrasDeConjuntoAsync(
        ConciliadorDbContext banco, TipoDeImportacao tipo, ColetorDeErros erros, CancellationToken parada)
    {
        if (tipo == TipoDeImportacao.Vendas)
        {
            await ExecutarAsync(banco, SqlDoImportador.ConjuntoDeVendas, parada);
        }
        else
        {
            await ExecutarAsync(banco, SqlDoImportador.ParcelaRepetida, parada);
            await ExecutarAsync(banco, SqlDoImportador.ParcelasFaltando, parada);
            await ExecutarAsync(banco, SqlDoImportador.ParcelasQueDiscordam, parada);
        }

        // Os erros de conjunto também ficam no banco: só os 100 primeiros vêm para a memória, e o total vem de uma contagem.
        await using (var contagem = Comando(banco, SqlDoImportador.ContarErrosDoConjunto))
        {
            erros.DefinirTotal(Convert.ToInt32(await contagem.ExecuteScalarAsync(parada)));
        }

        if (erros.Total == 0)
        {
            return;
        }

        await using var comando = Comando(banco, SqlDoImportador.LerErrosDoConjunto);
        await using var leitor = await comando.ExecuteReaderAsync(parada);
        while (await leitor.ReadAsync(parada))
        {
            erros.Guardar(new ErroDaImportacao { Linha = leitor.GetInt32(0), Coluna = leitor.GetString(1), Mensagem = leitor.GetString(2) });
        }
    }

    // ------------------------------------------------------------------ gravação

    private async Task<(int Lidas, int Novas, int Atualizadas)> GravarAsync(
        ConciliadorDbContext banco, SqlDoImportador.SqlDeGravacao sql, long importacaoId, CancellationToken parada)
    {
        // A trava vai antes de tudo: quem chega depois espera aqui e só então vê o que a importação anterior gravou.
        await using (var trava = Comando(banco, "SELECT pg_advisory_xact_lock(@chave)"))
        {
            trava.Parameters.AddWithValue("chave", NpgsqlDbType.Bigint, sql.Chave);
            await trava.ExecuteNonQueryAsync(parada);
        }

        (int Lidas, int Novas, int Atualizadas) contagens;
        await using (var contar = Comando(banco, sql.Contar))
        {
            contar.Parameters.AddWithValue("importacao_id", NpgsqlDbType.Bigint, importacaoId);
            await using var leitor = await contar.ExecuteReaderAsync(parada);
            await leitor.ReadAsync(parada);
            contagens = ((int)leitor.GetInt64(0), (int)leitor.GetInt64(1), (int)leitor.GetInt64(2));
        }

        foreach (var texto in new[] { sql.Atualizar, sql.Inserir })
        {
            await using var comando = Comando(banco, texto);
            comando.Parameters.AddWithValue("importacao_id", NpgsqlDbType.Bigint, importacaoId);
            await comando.ExecuteNonQueryAsync(parada);
        }

        return contagens;
    }

    // ------------------------------------------------------------------ banco

    private static NpgsqlConnection Conexao(ConciliadorDbContext banco) => (NpgsqlConnection)banco.Database.GetDbConnection();

    /// <summary>Um comando na conexão e na transação do <c>DbContext</c> (a da fila), com o tempo limite da importação.</summary>
    private NpgsqlCommand Comando(ConciliadorDbContext banco, string sql) =>
        new(sql, Conexao(banco), (NpgsqlTransaction?)banco.Database.CurrentTransaction?.GetDbTransaction())
        {
            CommandTimeout = SegundosDoTempoLimite(),
        };

    private int SegundosDoTempoLimite() =>
        (int)Math.Min(int.MaxValue, Math.Ceiling(opcoes.TempoLimiteDoComando.TotalSeconds));

    private string TempoLimitePorExtenso()
    {
        var segundos = SegundosDoTempoLimite();
        return segundos >= 60 && segundos % 60 == 0 ? $"{segundos / 60} min" : $"{segundos} s";
    }

    private async Task ExecutarAsync(ConciliadorDbContext banco, string sql, CancellationToken parada)
    {
        await using var comando = Comando(banco, sql);
        await comando.ExecuteNonQueryAsync(parada);
    }

    /// <summary>Conta todos os erros, mas guarda só os 100 primeiros (já chegam em ordem de linha).</summary>
    private sealed class ColetorDeErros
    {
        public int Total { get; private set; }

        public List<ErroDaImportacao> Guardados { get; } = [];

        public void Adicionar(IEnumerable<ErroDeLeitura> erros)
        {
            foreach (var erro in erros)
            {
                Adicionar(erro);
            }
        }

        public void Adicionar(ErroDeLeitura erro)
        {
            Total++;
            Guardar(new ErroDaImportacao { Linha = erro.Linha, Coluna = erro.Coluna, Mensagem = erro.Mensagem });
        }

        /// <summary>Os erros de conjunto vêm já limitados do banco, com o total à parte.</summary>
        public void DefinirTotal(int total) => Total = total;

        public void Guardar(ErroDaImportacao erro)
        {
            if (Guardados.Count < MaximoDeErros)
            {
                Guardados.Add(erro);
            }
        }
    }
}
