using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Conciliador.Testes.Integracao;

/// <summary>Os arquivos dos testes: pequenos, válidos por padrão, e com um parâmetro para cada coisa que o teste quer estragar.</summary>
internal static class Arquivos
{
    public const string CabecalhoDeVendas = "id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao";

    public const string CabecalhoDeRecebiveis =
        "nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao";

    public static string Venda(string id, string valor = "150,00") =>
        $"{id};03/11/2026 09:15;{valor};credito;VISA;1;100001;concluida";

    public static string Parcela(
        long nsu,
        int parcela,
        int total,
        string autorizacao = "AUT001",
        string dataHora = "2026-11-03T09:15:42",
        string bandeira = "VISA",
        string modalidade = "CREDITO",
        string final = "4242",
        long bruto = 10000) =>
        $"{nsu},{autorizacao},{dataHora},{bandeira},{modalidade},{parcela},{total},{final},{bruto},0,{bruto},2026-12-03,PAGA";

    public static string Vendas(params string[] linhas) => Juntar(CabecalhoDeVendas, linhas);

    public static string Recebiveis(params string[] linhas) => Juntar(CabecalhoDeRecebiveis, linhas);

    private static string Juntar(string cabecalho, string[] linhas) =>
        string.Join('\n', [cabecalho, .. linhas]) + "\n";
}

/// <summary>Uma trava de linha do trabalho, numa transação à parte: faz de conta que outro processador está com ele.</summary>
internal sealed class TravaDeTrabalho : IAsyncDisposable
{
    private readonly NpgsqlConnection _conexao;
    private readonly NpgsqlTransaction _transacao;

    private TravaDeTrabalho(NpgsqlConnection conexao, NpgsqlTransaction transacao)
    {
        _conexao = conexao;
        _transacao = transacao;
    }

    public static async Task<TravaDeTrabalho> TravarAsync(string connectionString, long importacaoId, CancellationToken parada)
    {
        var conexao = new NpgsqlConnection(connectionString);
        await conexao.OpenAsync(parada);
        var transacao = await conexao.BeginTransactionAsync(parada);
        await using var comando = new NpgsqlCommand(
            "SELECT id FROM trabalhos WHERE id = (SELECT trabalho_id FROM importacoes WHERE id = @id) FOR UPDATE", conexao, transacao);
        comando.Parameters.AddWithValue("id", importacaoId);
        await comando.ExecuteScalarAsync(parada);
        return new TravaDeTrabalho(conexao, transacao);
    }

    public async ValueTask DisposeAsync()
    {
        await _transacao.RollbackAsync();
        await _transacao.DisposeAsync();
        await _conexao.DisposeAsync();
    }
}

/// <summary>
/// Um <i>trigger</i> de teste no <c>UPDATE</c> de <c>importacoes</c>, que lança erro enquanto o <c>nextval</c> de uma
/// sequência for menor ou igual ao limite (decisão 12 do plano). A sequência não volta no <c>ROLLBACK</c>, então dá para falhar
/// uma vez ou sempre. O <c>UPDATE</c> que marca <c>falhou = true</c> não dispara o <i>trigger</i>.
/// O teste apaga tudo no fim, porque a coleção divide o banco.
/// </summary>
internal sealed class FalhaForcada : IAsyncDisposable
{
    private readonly string _connectionString;

    private FalhaForcada(string connectionString) => _connectionString = connectionString;

    public static async Task<FalhaForcada> CriarAsync(string connectionString, long falhasAntesDeFuncionar, CancellationToken parada)
    {
        var falha = new FalhaForcada(connectionString);
        await falha.ExecutarAsync(
            $"""
            CREATE SEQUENCE falha_teste_seq;
            CREATE FUNCTION falha_teste() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF nextval('falha_teste_seq') <= {falhasAntesDeFuncionar} THEN
                    RAISE EXCEPTION 'falha forçada pelo teste';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER falha_teste BEFORE UPDATE ON importacoes
                FOR EACH ROW WHEN (NOT NEW.falhou) EXECUTE FUNCTION falha_teste();
            """,
            parada);
        return falha;
    }

    public async ValueTask DisposeAsync() =>
        await ExecutarAsync(
            "DROP TRIGGER IF EXISTS falha_teste ON importacoes; DROP FUNCTION IF EXISTS falha_teste(); DROP SEQUENCE IF EXISTS falha_teste_seq;",
            CancellationToken.None);

    private async Task ExecutarAsync(string sql, CancellationToken parada)
    {
        await using var conexao = new NpgsqlConnection(_connectionString);
        await conexao.OpenAsync(parada);
        await using var comando = new NpgsqlCommand(sql, conexao);
        await comando.ExecuteNonQueryAsync(parada);
    }
}

/// <summary>
/// Um <i>trigger</i> de teste com o corpo que o teste quiser (ex.: <c>pg_sleep</c> ou derrubar a própria conexão).
/// Apaga tudo no fim, porque a coleção divide o banco.
/// </summary>
internal sealed class GatilhoDeTeste : IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly string _tabela;

    private GatilhoDeTeste(string connectionString, string tabela)
    {
        _connectionString = connectionString;
        _tabela = tabela;
    }

    /// <param name="corpo">Os comandos PL/pgSQL; o <c>RETURN NEW</c> é acrescentado.</param>
    /// <param name="quando">A condição do <c>WHEN</c>, ou <c>null</c> para disparar sempre.</param>
    public static async Task<GatilhoDeTeste> CriarAsync(
        string connectionString, string tabela, string evento, string corpo, string? quando, CancellationToken parada)
    {
        var gatilho = new GatilhoDeTeste(connectionString, tabela);
        var condicao = quando is null ? "" : $"WHEN ({quando})";
        await gatilho.ExecutarAsync(
            $"""
            CREATE FUNCTION gatilho_teste() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                {corpo}
                RETURN NEW;
            END $$;
            CREATE TRIGGER gatilho_teste BEFORE {evento} ON {tabela}
                FOR EACH ROW {condicao} EXECUTE FUNCTION gatilho_teste();
            """,
            parada);
        return gatilho;
    }

    public async ValueTask DisposeAsync() =>
        await ExecutarAsync(
            $"DROP TRIGGER IF EXISTS gatilho_teste ON {_tabela}; DROP FUNCTION IF EXISTS gatilho_teste();",
            CancellationToken.None);

    private async Task ExecutarAsync(string sql, CancellationToken parada)
    {
        await using var conexao = new NpgsqlConnection(_connectionString);
        await conexao.OpenAsync(parada);
        await using var comando = new NpgsqlCommand(sql, conexao);
        await comando.ExecuteNonQueryAsync(parada);
    }
}

/// <summary>O que os testes da fila e do importador fazem o tempo todo: enviar, processar e olhar o banco.</summary>
internal sealed class AuxiliarDeFila(FabricaDaApi fabrica)
{
    public static CancellationToken Parada => TestContext.Current.CancellationToken;

    public FilaDeTrabalhos Fila => fabrica.Services.GetRequiredService<FilaDeTrabalhos>();

    /// <summary>Envia pelo <c>POST /importacoes</c> (como o cliente real) e devolve o id da importação.</summary>
    public Task<long> EnviarAsync(string tipo, string conteudo) => EnviarAsync(tipo, Encoding.UTF8.GetBytes(conteudo));

    /// <summary>O mesmo envio, com os bytes do arquivo como estão (os exemplos têm BOM).</summary>
    public async Task<long> EnviarAsync(string tipo, byte[] conteudo)
    {
        using var cliente = fabrica.CreateClient();
        using var formulario = new MultipartFormDataContent();
        var arquivo = new ByteArrayContent(conteudo);
        arquivo.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        formulario.Add(arquivo, "arquivo", "teste.csv");

        var resposta = await cliente.PostAsync($"/importacoes?tipo={tipo}", formulario, Parada);
        Assert.Equal(System.Net.HttpStatusCode.Accepted, resposta.StatusCode);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync(Parada));
        return documento.RootElement.GetProperty("id").GetInt64();
    }

    public Task<bool> ProcessarAsync() => Fila.ProcessarProximoAsync(Parada);

    public async Task<Importacao> ImportacaoAsync(long id)
    {
        await using var escopo = fabrica.Services.CreateAsyncScope();
        var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
        return await banco.Importacoes.AsNoTracking().Include(i => i.Trabalho).SingleAsync(i => i.Id == id, Parada);
    }

    public Task<IAsyncDisposable> TravarAsync(long importacaoId) => TravarComoDisposableAsync(importacaoId);

    private async Task<IAsyncDisposable> TravarComoDisposableAsync(long importacaoId) =>
        await TravaDeTrabalho.TravarAsync(fabrica.ConnectionString, importacaoId, Parada);

    public async Task<T> EscalarAsync<T>(string sql)
    {
        await using var conexao = new NpgsqlConnection(fabrica.ConnectionString);
        await conexao.OpenAsync(Parada);
        await using var comando = new NpgsqlCommand(sql, conexao);
        return (T)(await comando.ExecuteScalarAsync(Parada))!;
    }

    public Task<long> ContarAsync(string tabela) => EscalarAsync<long>($"SELECT count(*) FROM {tabela}");
}
