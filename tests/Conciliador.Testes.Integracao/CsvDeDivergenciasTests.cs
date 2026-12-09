using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Conciliador.Api.Conciliacoes;

namespace Conciliador.Testes.Integracao;

/// <summary>O escritor do CSV, sem banco: aspas, fórmulas e os números no formato do Excel brasileiro.</summary>
public class EscritorDeCsvTests
{
    [Theory]
    [InlineData("simples", "simples")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("ele disse \"oi\"", "\"ele disse \"\"oi\"\"\"")]
    [InlineData("duas\nlinhas", "\"duas\nlinhas\"")]
    [InlineData("com\rretorno", "\"com\rretorno\"")]
    public void Escritor_poe_aspas_quando_precisa(string campo, string esperado) =>
        Assert.Equal(esperado + "\r\n", EscritorDeCsv.Linha(campo));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SOMA(1)", "'@SOMA(1)")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("\r=1", "'\r=1")]
    [InlineData("V-001", "V-001")]
    [InlineData("A=B", "A=B")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Escritor_protege_formulas_nas_colunas_de_texto(string? texto, string esperado) =>
        Assert.Equal(esperado, EscritorDeCsv.Texto(texto));

    [Fact]
    public void Protecao_e_aspas_se_combinam()
    {
        Assert.Equal("\"'=A;B\"\r\n", EscritorDeCsv.Linha(EscritorDeCsv.Texto("=A;B")));
    }

    [Theory]
    [InlineData("1250", "1250,00")]
    [InlineData("1250.5", "1250,50")]
    [InlineData("-1.5", "-1,50")]
    [InlineData("1234567.89", "1234567,89")]
    [InlineData("0", "0,00")]
    public void Numero_sai_com_virgula_sem_milhar_e_o_negativo_sem_apostrofo(string valor, string esperado) =>
        Assert.Equal(esperado, EscritorDeCsv.Numero(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Data_sai_como_dia_mes_ano() =>
        Assert.Equal("03/12/2026", EscritorDeCsv.Data(new DateOnly(2026, 12, 3)));

    [Fact]
    public void Linha_une_com_ponto_e_virgula_e_termina_em_crlf() =>
        Assert.Equal("a;b;c\r\n", EscritorDeCsv.Linha("a", "b", "c"));
}

/// <summary>O CSV das divergências (plano do 1.5, decisões 5 a 7).</summary>
[Collection(ApiCollection.Nome)]
public class CsvDeDivergenciasTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private const string Cabecalho = "tipo;data;id_venda;nsus;valor;descricao";

    private readonly AuxiliarDeFila _fila = new(fabrica);

    private async Task<long> PedirAsync()
    {
        using var cliente = fabrica.CreateClient();
        var corpo = new StringContent("""{"de":"2026-11-01","ate":"2026-11-30"}""", Encoding.UTF8, "application/json");
        var resposta = await cliente.PostAsync("/conciliacoes", corpo, Parada);
        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada)).GetProperty("id").GetInt64();
    }

    private async Task<long> ConciliarExemplosAsync()
    {
        await fabrica.LimparAsync(Parada);
        await _fila.EnviarAsync("vendas", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "exemplos", "vendas.csv")));
        await _fila.EnviarAsync("recebiveis", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "exemplos", "recebiveis.csv")));
        var id = await PedirAsync();
        while (await _fila.ProcessarAsync())
        {
        }

        return id;
    }

    private async Task<(HttpResponseMessage Resposta, byte[] Bytes)> BaixarAsync(string url)
    {
        using var cliente = fabrica.CreateClient();
        var resposta = await cliente.GetAsync(url, Parada);
        return (resposta, await resposta.Content.ReadAsByteArrayAsync(Parada));
    }

    private static string[] Linhas(byte[] bytes) =>
        new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3)
            .Split("\r\n")
            .SkipLast(1) // o CRLF final deixa um vazio
            .ToArray();

    [Fact]
    public async Task Csv_dos_exemplos()
    {
        var id = await ConciliarExemplosAsync();

        var (resposta, bytes) = await BaixarAsync($"/conciliacoes/{id}/divergencias.csv");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("text/csv", resposta.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", resposta.Content.Headers.ContentType.CharSet);
        Assert.Equal($"attachment; filename=\"conciliacao-{id}-divergencias.csv\"", resposta.Content.Headers.ContentDisposition!.ToString());
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal(new byte[] { 0x0D, 0x0A }, bytes[^2..]);

        var linhas = Linhas(bytes);
        Assert.Equal(Cabecalho, linhas[0]);
        Assert.Equal(11, linhas.Length);

        var gabarito = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "exemplos", "gabarito.csv"), new UTF8Encoding(true, true))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1)
            .Select(l => l.Split(';'))
            .Select(c => $"{c[0]};{c[1]};{c[2]}")
            .ToArray();
        var obtidas = linhas.Skip(1).Select(l => l.Split(';')).Select(c => $"{c[0]};{c[2]};{c[3]}").ToArray();
        // As linhas são as do gabarito, na ordem do domínio (data, tipo, id_venda, NSUs).
        Assert.Equal(gabarito.Order(StringComparer.Ordinal), obtidas.Order(StringComparer.Ordinal));
        Assert.Equal(await ExemplosNoDominio.DivergenciasEmOrdemAsync(TestContext.Current.CancellationToken), obtidas);

        var taxa = linhas.Single(l => l.StartsWith("TaxaDiferente;", StringComparison.Ordinal)).Split(';');
        Assert.Equal(6, taxa.Length);
        Assert.Equal("1,50", taxa[4]);
        Assert.Matches(@"^\d{2}/\d{2}/2026$", taxa[1]);
        Assert.Equal("Taxa contratada de 2,99%. Parcela 1: esperada R$ 8,97, cobrada R$ 10,47.", taxa[5]);
    }

    [Fact]
    public async Task Csv_filtra_por_tipo()
    {
        var id = await ConciliarExemplosAsync();

        var (resposta, bytes) = await BaixarAsync($"/conciliacoes/{id}/divergencias.csv?tipo=AConferir");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal($"attachment; filename=\"conciliacao-{id}-divergencias-AConferir.csv\"", resposta.Content.Headers.ContentDisposition!.ToString());
        var linhas = Linhas(bytes);
        Assert.Equal(3, linhas.Length);
        Assert.All(linhas.Skip(1), l => Assert.StartsWith("AConferir;", l, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Csv_de_conciliacao_pendente_tem_so_o_cabecalho()
    {
        await fabrica.LimparAsync(Parada);
        var id = await PedirAsync();

        var (resposta, bytes) = await BaixarAsync($"/conciliacoes/{id}/divergencias.csv");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal([Cabecalho], Linhas(bytes));
    }

    [Fact]
    public async Task Csv_protege_formulas_do_id_da_venda_e_deixa_o_negativo_como_numero()
    {
        await fabrica.LimparAsync(Parada);
        var id = await PedirAsync();
        await using (var conexao = new Npgsql.NpgsqlConnection(fabrica.ConnectionString))
        {
            await conexao.OpenAsync(Parada);
            await using var comando = new Npgsql.NpgsqlCommand(
                """
                INSERT INTO divergencias (conciliacao_id, tipo, data, id_venda, nsus, valor, detalhe) VALUES
                (@id, 'VendaSemPagamento', DATE '2026-11-10', '=1+1', ARRAY[]::bigint[], 10.00, NULL),
                (@id, 'VendaSemPagamento', DATE '2026-11-10', '@SOMA(1)', ARRAY[]::bigint[], 10.00, NULL),
                (@id, 'VendaSemPagamento', DATE '2026-11-10', '-2+3', ARRAY[]::bigint[], 10.00, NULL),
                (@id, 'VendaSemPagamento', DATE '2026-11-10', 'A;B"C', ARRAY[]::bigint[], -1.50, NULL)
                """, conexao);
            comando.Parameters.AddWithValue("id", id);
            await comando.ExecuteNonQueryAsync(Parada);
        }

        var (_, bytes) = await BaixarAsync($"/conciliacoes/{id}/divergencias.csv");

        var linhas = Linhas(bytes);
        Assert.StartsWith("VendaSemPagamento;10/11/2026;'=1+1;;10,00;", linhas[1], StringComparison.Ordinal);
        Assert.StartsWith("VendaSemPagamento;10/11/2026;'@SOMA(1);;10,00;", linhas[2], StringComparison.Ordinal);
        Assert.StartsWith("VendaSemPagamento;10/11/2026;'-2+3;;10,00;", linhas[3], StringComparison.Ordinal);
        Assert.StartsWith("VendaSemPagamento;10/11/2026;\"A;B\"\"C\";;-1,50;", linhas[4], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Csv_de_id_inexistente_responde_404()
    {
        await fabrica.LimparAsync(Parada);

        var (resposta, bytes) = await BaixarAsync("/conciliacoes/999999/divergencias.csv");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("tipo;data", Encoding.UTF8.GetString(bytes));
        Assert.False(resposta.Content.Headers.Contains("Content-Disposition"));
    }

    [Theory]
    [InlineData("tipo=Inexistente")]
    [InlineData("tipo=taxadiferente")]
    public async Task Csv_com_tipo_invalido_responde_400(string consulta)
    {
        await fabrica.LimparAsync(Parada);
        var id = await PedirAsync();

        var (resposta, bytes) = await BaixarAsync($"/conciliacoes/{id}/divergencias.csv?{consulta}");

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType!.MediaType);
        var problema = JsonSerializer.Deserialize<JsonElement>(bytes);
        Assert.True(problema.GetProperty("errors").TryGetProperty("tipo", out _));
        Assert.False(resposta.Content.Headers.Contains("Content-Disposition"));
    }

    [Fact]
    public async Task OpenApi_descreve_o_csv_o_400_e_o_404()
    {
        using var cliente = fabrica.CreateClient();
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Parada);

        var respostas = documento.GetProperty("paths").GetProperty("/conciliacoes/{id}/divergencias.csv").GetProperty("get").GetProperty("responses");

        Assert.True(respostas.GetProperty("200").GetProperty("content").TryGetProperty("text/csv", out _));
        Assert.True(respostas.TryGetProperty("400", out _));
        Assert.True(respostas.TryGetProperty("404", out _));
    }

    [Fact]
    public async Task Csv_grande_sai_inteiro()
    {
        await fabrica.LimparAsync(Parada);
        var id = await PedirAsync();
        await DivergenciasTests.InserirEmMassaAsync(fabrica.ConnectionString, id, 50_000, Parada);

        // Lê o corpo como fluxo, sem juntar tudo antes.
        using var cliente = fabrica.CreateClient();
        using var resposta = await cliente.GetAsync($"/conciliacoes/{id}/divergencias.csv", HttpCompletionOption.ResponseHeadersRead, Parada);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        await using var corpo = await resposta.Content.ReadAsStreamAsync(Parada);
        using var leitor = new StreamReader(corpo, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        var linhas = 0;
        string? primeira = null;
        string? ultima = null;
        while (await leitor.ReadLineAsync(Parada) is { } linha)
        {
            primeira ??= linha;
            ultima = linha;
            linhas++;
        }

        Assert.Equal(50_001, linhas);
        Assert.Equal("﻿" + Cabecalho, primeira);
        Assert.StartsWith("VendaSemPagamento;10/11/2026;V-50000;;10,00;", ultima, StringComparison.Ordinal);
    }
}
