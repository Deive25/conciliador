using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Conciliador.Testes.Integracao;

/// <summary>A lista paginada das divergências (plano do 1.5, decisões 1 a 4).</summary>
[Collection(ApiCollection.Nome)]
public class DivergenciasTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private readonly AuxiliarDeFila _fila = new(fabrica);

    /// <summary>A ordem do domínio (data, tipo, id_venda, NSUs) dos exemplos de novembro, como no gabarito.</summary>
    private static readonly string[] OrdemDoGabarito =
    [
        "VendaSemPagamento;V-007", "PagamentoSemVenda;", "DadosDiferentes;V-009", "TaxaDiferente;V-010", "ForaDoPrazo;V-011",
        "PossivelCobrancaEmDobro;", "EstornoSemCancelamento;V-013", "CanceladaECobrada;V-014", "AConferir;V-015A", "AConferir;V-015B",
    ];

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

    private async Task<long> PedirAsync()
    {
        using var cliente = fabrica.CreateClient();
        var corpo = new StringContent("""{"de":"2026-11-01","ate":"2026-11-30"}""", Encoding.UTF8, "application/json");
        var resposta = await cliente.PostAsync("/conciliacoes", corpo, Parada);
        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada)).GetProperty("id").GetInt64();
    }

    private async Task<(HttpStatusCode Status, JsonElement Corpo)> LerAsync(string url)
    {
        using var cliente = fabrica.CreateClient();
        var resposta = await cliente.GetAsync(url, Parada);
        return (resposta.StatusCode, await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada));
    }

    private static string[] Chaves(JsonElement pagina) =>
        pagina.GetProperty("itens").EnumerateArray()
            .Select(i => $"{i.GetProperty("tipo").GetString()};{i.GetProperty("idVenda").GetString()}")
            .ToArray();

    [Fact]
    public async Task Lista_pagina_e_filtra()
    {
        var id = await ConciliarExemplosAsync();

        var todas = new List<string>();
        for (var pagina = 1; pagina <= 4; pagina++)
        {
            var (status, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias?pagina={pagina}&tamanho=3");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(pagina, corpo.GetProperty("pagina").GetInt32());
            Assert.Equal(3, corpo.GetProperty("tamanho").GetInt32());
            Assert.Equal(10, corpo.GetProperty("total").GetInt64());
            Assert.Equal(4, corpo.GetProperty("totalDePaginas").GetInt32());
            todas.AddRange(Chaves(corpo));
        }

        Assert.Equal(OrdemDoGabarito, todas);

        var (_, conferir) = await LerAsync($"/conciliacoes/{id}/divergencias?tipo=AConferir");
        Assert.Equal(2, conferir.GetProperty("total").GetInt64());
        Assert.Equal(1, conferir.GetProperty("totalDePaginas").GetInt32());
        Assert.Equal(["AConferir;V-015A", "AConferir;V-015B"], Chaves(conferir));
    }

    [Fact]
    public async Task Item_traz_descricao_detalhe_e_nsus()
    {
        var id = await ConciliarExemplosAsync();

        var (_, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias?tipo=TaxaDiferente");

        var item = Assert.Single(corpo.GetProperty("itens").EnumerateArray());
        Assert.True(DateOnly.TryParseExact(item.GetProperty("data").GetString(), "yyyy-MM-dd", out _));
        Assert.Equal("V-010", item.GetProperty("idVenda").GetString());
        Assert.Equal([100010L], item.GetProperty("nsus").EnumerateArray().Select(n => n.GetInt64()));
        Assert.Equal(1.50m, item.GetProperty("valor").GetDecimal());
        Assert.Equal("Taxa contratada de 2,99%. Parcela 1: esperada R$ 8,97, cobrada R$ 10,47.", item.GetProperty("descricao").GetString());
        Assert.Equal(2.99m, item.GetProperty("detalhe").GetProperty("taxaContratada").GetDecimal());

        var (_, semDetalhe) = await LerAsync($"/conciliacoes/{id}/divergencias?tipo=VendaSemPagamento");
        var venda = Assert.Single(semDetalhe.GetProperty("itens").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, venda.GetProperty("detalhe").ValueKind);
        Assert.Equal(JsonValueKind.Array, venda.GetProperty("nsus").ValueKind);
        Assert.Equal(0, venda.GetProperty("nsus").GetArrayLength());
    }

    [Fact]
    public async Task Todos_os_tipos_voltam_com_descricao()
    {
        var id = await ConciliarExemplosAsync();

        var (_, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias?tamanho=200");

        Assert.Equal(10, corpo.GetProperty("itens").GetArrayLength());
        Assert.All(corpo.GetProperty("itens").EnumerateArray(), i => Assert.False(string.IsNullOrWhiteSpace(i.GetProperty("descricao").GetString())));
    }

    [Theory]
    [InlineData("pagina=0", "pagina")]
    [InlineData("pagina=-1", "pagina")]
    [InlineData("pagina=abc", "pagina")]
    [InlineData("pagina=1.5", "pagina")]
    [InlineData("pagina=99999999999", "pagina")]
    [InlineData("tamanho=0", "tamanho")]
    [InlineData("tamanho=201", "tamanho")]
    [InlineData("tamanho=abc", "tamanho")]
    [InlineData("tipo=Inexistente", "tipo")]
    [InlineData("tipo=taxadiferente", "tipo")]
    [InlineData("tipo=3", "tipo")]
    public async Task Parametros_invalidos_respondem_400(string consulta, string campo)
    {
        await fabrica.LimparAsync(Parada);

        // Id que não existe: o 400 vem antes do 404.
        var (status, problema) = await LerAsync($"/conciliacoes/999999/divergencias?{consulta}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Requisição inválida", problema.GetProperty("title").GetString());
        Assert.True(problema.GetProperty("errors").TryGetProperty(campo, out var mensagens), problema.ToString());
        Assert.NotEmpty(mensagens[0].GetString()!);
    }

    [Fact]
    public async Task Cada_erro_sai_no_seu_campo_e_o_tipo_lista_os_validos()
    {
        var (status, problema) = await LerAsync("/conciliacoes/1/divergencias?pagina=0&tamanho=0&tipo=x");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        var erros = problema.GetProperty("errors");
        Assert.True(erros.TryGetProperty("pagina", out _));
        Assert.True(erros.TryGetProperty("tamanho", out _));
        Assert.Contains("TaxaDiferente", erros.GetProperty("tipo")[0].GetString());
    }

    [Fact]
    public async Task Id_inexistente_responde_404()
    {
        await fabrica.LimparAsync(Parada);

        var (status, problema) = await LerAsync("/conciliacoes/999999/divergencias");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("Conciliação não encontrada.", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Conciliacao_pendente_tem_a_lista_vazia()
    {
        await fabrica.LimparAsync(Parada);
        var id = await PedirAsync();

        var (status, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, corpo.GetProperty("total").GetInt64());
        Assert.Equal(0, corpo.GetProperty("totalDePaginas").GetInt32());
        Assert.Equal(0, corpo.GetProperty("itens").GetArrayLength());
        Assert.Equal(1, corpo.GetProperty("pagina").GetInt32());
        Assert.Equal(50, corpo.GetProperty("tamanho").GetInt32());
    }

    [Fact]
    public async Task Pagina_depois_da_ultima_vem_vazia()
    {
        var id = await ConciliarExemplosAsync();

        var (status, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias?pagina=5&tamanho=3");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(5, corpo.GetProperty("pagina").GetInt32());
        Assert.Equal(10, corpo.GetProperty("total").GetInt64());
        Assert.Equal(4, corpo.GetProperty("totalDePaginas").GetInt32());
        Assert.Equal(0, corpo.GetProperty("itens").GetArrayLength());
    }

    [Fact]
    public async Task Pagina_enorme_nao_estoura()
    {
        var id = await ConciliarExemplosAsync();

        var (status, corpo) = await LerAsync($"/conciliacoes/{id}/divergencias?pagina=2147483647&tamanho=200");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, corpo.GetProperty("itens").GetArrayLength());
    }

    [Fact]
    public async Task OpenApi_descreve_o_200_das_consultas_e_das_rotas_novas()
    {
        using var cliente = fabrica.CreateClient();
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Parada);
        var caminhos = documento.GetProperty("paths");

        JsonElement Resposta(string caminho, string codigo) =>
            caminhos.GetProperty(caminho).GetProperty("get").GetProperty("responses").GetProperty(codigo);

        // O corpo do 200 tem de ter um schema (antes, o GET /importacoes/{id} só dizia "200 OK").
        foreach (var caminho in new[] { "/importacoes", "/importacoes/{id}", "/conciliacoes", "/conciliacoes/{id}", "/conciliacoes/{id}/divergencias" })
        {
            var conteudo = Resposta(caminho, "200").GetProperty("content").GetProperty("application/json");
            Assert.True(conteudo.TryGetProperty("schema", out _), caminho);
        }

        foreach (var caminho in new[] { "/conciliacoes/{id}/divergencias" })
        {
            Assert.True(caminhos.GetProperty(caminho).GetProperty("get").GetProperty("responses").TryGetProperty("400", out _), caminho);
            Assert.True(caminhos.GetProperty(caminho).GetProperty("get").GetProperty("responses").TryGetProperty("404", out _), caminho);
        }
    }

    /// <summary>Insere divergências direto no banco, numa conciliação criada para o teste (usado também pelos testes do CSV).</summary>
    internal static async Task InserirEmMassaAsync(string connectionString, long conciliacaoId, int quantidade, CancellationToken parada)
    {
        await using var conexao = new NpgsqlConnection(connectionString);
        await conexao.OpenAsync(parada);
        await using var comando = new NpgsqlCommand(
            """
            INSERT INTO divergencias (conciliacao_id, tipo, data, id_venda, nsus, valor, detalhe)
            SELECT @id, 'VendaSemPagamento', DATE '2026-11-10', 'V-' || n, ARRAY[]::bigint[], 10.00, NULL
            FROM generate_series(1, @n) AS n
            """, conexao);
        comando.Parameters.AddWithValue("id", conciliacaoId);
        comando.Parameters.AddWithValue("n", quantidade);
        await comando.ExecuteNonQueryAsync(parada);
    }
}
