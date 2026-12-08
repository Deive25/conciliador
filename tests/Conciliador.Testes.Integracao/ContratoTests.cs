using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class ContratoTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private static StringContent Json(string corpo) => new(corpo, Encoding.UTF8, "application/json");

    private static async Task<JsonElement[]> CondicoesAsync(HttpClient cliente)
    {
        var resposta = await cliente.GetAsync("/contrato", Parada);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        return corpo.GetProperty("condicoes").EnumerateArray().ToArray();
    }

    private static string Resumo(JsonElement c) =>
        $"{c.GetProperty("bandeira").GetString()}|{c.GetProperty("faixa").GetString()}|{c.GetProperty("taxa").GetDecimal().ToString("0.##", CultureInfo.InvariantCulture)}|{c.GetProperty("prazoDias").GetInt32()}";

    private async Task<long> ContarCondicoesAsync()
    {
        await using var conexao = new NpgsqlConnection(fabrica.ConnectionString);
        await conexao.OpenAsync(Parada);
        await using var comando = new NpgsqlCommand("SELECT count(*) FROM condicoes_contrato", conexao);
        return (long)(await comando.ExecuteScalarAsync(Parada))!;
    }

    [Fact]
    public async Task Subida_cria_o_contrato_de_exemplo()
    {
        // Como no primeiro start de um banco novo: a tabela está vazia quando a API sobe.
        await fabrica.LimparAsync(Parada);
        await using (var conexao = new NpgsqlConnection(fabrica.ConnectionString))
        {
            await conexao.OpenAsync(Parada);
            await using var comando = new NpgsqlCommand("TRUNCATE condicoes_contrato", conexao);
            await comando.ExecuteNonQueryAsync(Parada);
        }

        using var segunda = new FabricaSemBanco(new Dictionary<string, string?> { ["ConnectionStrings:Conciliador"] = fabrica.ConnectionString });
        using var cliente = segunda.CreateClient();

        var condicoes = await CondicoesAsync(cliente);

        Assert.Equal(20, condicoes.Length);
        Assert.Equal("VISA|Debito|1.49|1", Resumo(condicoes[0]));
        Assert.Equal("VISA|CreditoAVista|2.99|30", Resumo(condicoes[1]));
        Assert.Equal("MASTERCARD|Debito|1.49|1", Resumo(condicoes[4]));
        Assert.Equal("HIPERCARD|Parcelado7a12|4.49|30", Resumo(condicoes[^1]));
    }

    [Fact]
    public async Task Subida_nao_mexe_num_contrato_que_ja_existe()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var put = await cliente.PutAsync(
            "/contrato", Json("""{"condicoes":[{"bandeira":"ELO","faixa":"Debito","taxa":1.25,"prazoDias":2}]}"""), Parada);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        using var segunda = new FabricaSemBanco(new Dictionary<string, string?> { ["ConnectionStrings:Conciliador"] = fabrica.ConnectionString });
        using var clienteDaSegunda = segunda.CreateClient();

        var condicoes = await CondicoesAsync(clienteDaSegunda);
        Assert.Equal(["ELO|Debito|1.25|2"], condicoes.Select(Resumo));
    }

    [Fact]
    public async Task Put_substitui_o_contrato_inteiro()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PutAsync(
            "/contrato",
            Json("""{"condicoes":[{"bandeira":"VISA","faixa":"CreditoAVista","taxa":2.5,"prazoDias":30},{"bandeira":"AMEX","faixa":"Debito","taxa":0,"prazoDias":0}]}"""),
            Parada);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var devolvido = (await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada)).GetProperty("condicoes").EnumerateArray();
        // Em ordem de bandeira e de faixa (a ordem dos enums), e não na ordem do envio.
        Assert.Equal(["VISA|CreditoAVista|2.5|30", "AMEX|Debito|0|0"], devolvido.Select(Resumo));
        Assert.Equal(["VISA|CreditoAVista|2.5|30", "AMEX|Debito|0|0"], (await CondicoesAsync(cliente)).Select(Resumo));
        Assert.Equal(2, await ContarCondicoesAsync());
    }

    [Theory]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":20.01,"prazoDias":1}]}""", "condicoes[0].taxa")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":2.999,"prazoDias":1}]}""", "condicoes[0].taxa")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":-0.01,"prazoDias":1}]}""", "condicoes[0].taxa")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":2,"prazoDias":366}]}""", "condicoes[0].prazoDias")]
    [InlineData("""{"condicoes":[{"bandeira":"DINERS","faixa":"Debito","taxa":2,"prazoDias":1}]}""", "condicoes[0].bandeira")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Parcelado13a24","taxa":2,"prazoDias":1}]}""", "condicoes[0].faixa")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","prazoDias":1}]}""", "condicoes[0].taxa")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":2}]}""", "condicoes[0].prazoDias")]
    [InlineData("""{"condicoes":[null]}""", "condicoes[0]")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":2,"prazoDias":1},{"bandeira":"VISA","faixa":"Debito","taxa":3,"prazoDias":2}]}""", "condicoes[1]")]
    [InlineData("""{"condicoes":[]}""", "condicoes")]
    [InlineData("""{}""", "condicoes")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":"abc","prazoDias":1}]}""", "corpo")]
    [InlineData("""{"condicoes":[{"bandeira":"VISA","faixa":"Debito","taxa":2,"prazoDias":1.5}]}""", "corpo")]
    [InlineData("""{ "condicoes": [""", "corpo")]
    [InlineData("""null""", "corpo")]
    public async Task Put_invalido_responde_400_e_mantem_o_contrato(string corpo, string campo)
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var antes = (await CondicoesAsync(cliente)).Select(Resumo).ToArray();

        var resposta = await cliente.PutAsync("/contrato", Json(corpo), Parada);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        var problema = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.Equal("Requisição inválida", problema.GetProperty("title").GetString());
        var erros = problema.GetProperty("errors");
        Assert.True(erros.TryGetProperty(campo, out var mensagens), $"Faltou o campo {campo}: {erros}");
        Assert.NotEmpty(mensagens[0].GetString()!);
        Assert.Equal(antes, (await CondicoesAsync(cliente)).Select(Resumo));
        Assert.Equal(20, antes.Length);
    }

    [Fact]
    public async Task Put_sem_corpo_ou_sem_json_responde_400_no_campo_corpo()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        foreach (var conteudo in new HttpContent?[] { null, new StringContent("texto", Encoding.UTF8, "text/plain") })
        {
            var resposta = await cliente.PutAsync("/contrato", conteudo, Parada);

            Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
            var problema = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
            Assert.True(problema.GetProperty("errors").TryGetProperty("corpo", out _));
        }

        Assert.Equal(20, await ContarCondicoesAsync());
    }

    [Fact]
    public async Task Put_invalido_devolve_todos_os_erros_de_uma_vez()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PutAsync(
            "/contrato",
            Json("""
                {"condicoes":[
                  {"bandeira":"VISA","faixa":"Debito","taxa":25,"prazoDias":1},
                  {"bandeira":"XPTO","faixa":"Debito","taxa":2,"prazoDias":1},
                  {"bandeira":"VISA","faixa":"Debito","taxa":2,"prazoDias":400}]}
                """),
            Parada);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        var erros = (await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada)).GetProperty("errors");
        // O índice é o da posição no corpo, mesmo com uma condição incompleta no meio.
        var campos = erros.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(["condicoes[0].taxa", "condicoes[1].bandeira", "condicoes[2]", "condicoes[2].prazoDias"], campos);
    }

    [Fact]
    public async Task Puts_simultaneos_nao_misturam_contratos()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var bandeiras = new[] { "VISA", "MASTERCARD", "ELO", "AMEX", "HIPERCARD" };

        for (var rodada = 0; rodada < 4; rodada++)
        {
            // Cada contrato tem um tamanho e uma taxa diferentes, e todos disputam a mesma chave (VISA/Debito).
            var corpos = Enumerable.Range(0, 8).Select(i =>
            {
                var itens = new List<string> { $$"""{"bandeira":"VISA","faixa":"Debito","taxa":{{i + 1}},"prazoDias":{{i}}}""" };
                itens.AddRange(bandeiras.Skip(1).Take(i % 4).Select(b => $$"""{"bandeira":"{{b}}","faixa":"Debito","taxa":{{i + 1}},"prazoDias":{{i}}}"""));
                return $$"""{"condicoes":[{{string.Join(',', itens)}}]}""";
            }).ToArray();

            var respostas = await Task.WhenAll(corpos.Select(c => Task.Run(() => cliente.PutAsync("/contrato", Json(c), Parada), Parada)));

            Assert.All(respostas, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var final = (await CondicoesAsync(cliente)).Select(Resumo).ToArray();
            var possiveis = Enumerable.Range(0, 8)
                .Select(i => Enumerable.Range(0, 1 + i % 4).Select(k => $"{bandeiras[k]}|Debito|{i + 1}|{i}").ToArray())
                .ToList();
            Assert.Contains(possiveis, p => p.Order().SequenceEqual(final.Order()));
        }
    }
}
