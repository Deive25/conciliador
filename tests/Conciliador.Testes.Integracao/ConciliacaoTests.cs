using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Conciliador.Processamento.Dados;
using Npgsql;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class ConciliacaoTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private readonly AuxiliarDeFila _fila = new(fabrica);

    private static StringContent Json(string corpo) => new(corpo, Encoding.UTF8, "application/json");

    private static string PeriodoDeNovembro => """{"de":"2026-11-01","ate":"2026-11-30"}""";

    private async Task<long> CriarAsync(string corpo = """{"de":"2026-11-01","ate":"2026-11-30"}""")
    {
        using var cliente = fabrica.CreateClient();
        var resposta = await cliente.PostAsync("/conciliacoes", Json(corpo), Parada);
        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada)).GetProperty("id").GetInt64();
    }

    private async Task<JsonElement> ConsultarAsync(long id)
    {
        using var cliente = fabrica.CreateClient();
        var resposta = await cliente.GetAsync($"/conciliacoes/{id}", Parada);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        return await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
    }

    private static byte[] Exemplo(string nome) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "exemplos", nome));

    private async Task EnviarExemplosAsync()
    {
        await _fila.EnviarAsync("vendas", Exemplo("vendas.csv"));
        await _fila.EnviarAsync("recebiveis", Exemplo("recebiveis.csv"));
    }

    private async Task<int> ProcessarTudoAsync()
    {
        var processados = 0;
        while (await _fila.ProcessarAsync())
        {
            processados++;
        }

        return processados;
    }

    private sealed record Gravada(string Tipo, string? IdVenda, long[] Nsus, decimal Valor, DateOnly Data, string? Detalhe);

    private async Task<List<Gravada>> DivergenciasAsync(long conciliacaoId)
    {
        await using var conexao = new NpgsqlConnection(fabrica.ConnectionString);
        await conexao.OpenAsync(Parada);
        await using var comando = new NpgsqlCommand(
            "SELECT tipo, id_venda, nsus, valor, data, detalhe::text FROM divergencias WHERE conciliacao_id = @id ORDER BY id", conexao);
        comando.Parameters.AddWithValue("id", conciliacaoId);
        await using var leitor = await comando.ExecuteReaderAsync(Parada);
        var lista = new List<Gravada>();
        while (await leitor.ReadAsync(Parada))
        {
            lista.Add(new Gravada(
                leitor.GetString(0),
                leitor.IsDBNull(1) ? null : leitor.GetString(1),
                leitor.GetFieldValue<long[]>(2),
                leitor.GetDecimal(3),
                leitor.GetFieldValue<DateOnly>(4),
                leitor.IsDBNull(5) ? null : leitor.GetString(5)));
        }

        return lista;
    }

    // --- as rotas ---

    [Fact]
    public async Task Post_cria_a_conciliacao_pendente()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync("/conciliacoes", Json(PeriodoDeNovembro), Parada);

        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        var id = corpo.GetProperty("id").GetInt64();
        Assert.Equal($"/conciliacoes/{id}", resposta.Headers.Location!.OriginalString);
        Assert.Equal("2026-11-01", corpo.GetProperty("de").GetString());
        Assert.Equal("2026-11-30", corpo.GetProperty("ate").GetString());
        Assert.Equal("pendente", corpo.GetProperty("situacao").GetString());
        Assert.Equal(0, corpo.GetProperty("tentativas").GetInt32());
        Assert.Equal(JsonValueKind.Null, corpo.GetProperty("erro").ValueKind);
        Assert.Equal(JsonValueKind.Null, corpo.GetProperty("resumo").ValueKind);
        Assert.NotEqual(default, corpo.GetProperty("criadaEm").GetDateTimeOffset());
        Assert.Equal(1, await _fila.EscalarAsync<long>("SELECT count(*) FROM trabalhos WHERE tipo = 'Conciliacao' AND situacao = 'Pendente'"));
        Assert.Equal(1, await _fila.ContarAsync("conciliacoes"));
    }

    [Theory]
    [InlineData("""{"ate":"2026-11-30"}""", "de")]
    [InlineData("""{"de":"2026-11-01"}""", "ate")]
    [InlineData("""{"de":null,"ate":"2026-11-30"}""", "de")]
    [InlineData("""{"de":"","ate":"2026-11-30"}""", "de")]
    [InlineData("""{"de":"01/11/2026","ate":"2026-11-30"}""", "de")]
    [InlineData("""{"de":"2026-11-01","ate":"2026-02-30"}""", "ate")]
    [InlineData("""{"de":"2026-11-01T00:00:00","ate":"2026-11-30"}""", "de")]
    [InlineData("""{"de":"2026-11-30","ate":"2026-11-01"}""", "ate")]
    [InlineData("""{"de":"2026-11-01","ate":"2026-12-02"}""", "ate")]
    [InlineData("""{"de":1,"ate":"2026-11-30"}""", "corpo")]
    [InlineData("""{"de":"2026-11-01",""", "corpo")]
    [InlineData("""null""", "corpo")]
    public async Task Periodo_invalido_responde_400(string corpo, string campo)
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync("/conciliacoes", Json(corpo), Parada);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        var problema = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.Equal("Requisição inválida", problema.GetProperty("title").GetString());
        var erros = problema.GetProperty("errors");
        Assert.True(erros.TryGetProperty(campo, out var mensagens), $"Faltou o campo {campo}: {erros}");
        Assert.NotEmpty(mensagens[0].GetString()!);
        Assert.Equal(0, await _fila.ContarAsync("conciliacoes"));
        Assert.Equal(0, await _fila.ContarAsync("trabalhos"));
    }

    [Fact]
    public async Task Periodo_de_31_dias_e_aceito_e_sem_corpo_responde_400()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var limite = await cliente.PostAsync("/conciliacoes", Json("""{"de":"2026-11-01","ate":"2026-12-01"}"""), Parada);
        var semCorpo = await cliente.PostAsync("/conciliacoes", null, Parada);

        Assert.Equal(HttpStatusCode.Accepted, limite.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, semCorpo.StatusCode);
        var problema = await semCorpo.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.True(problema.GetProperty("errors").TryGetProperty("corpo", out _));
    }

    [Fact]
    public async Task Lista_traz_as_50_mais_recentes()
    {
        await fabrica.LimparAsync(Parada);
        var ids = new List<long>();
        for (var i = 0; i < 55; i++)
        {
            ids.Add(await CriarAsync());
        }

        using var cliente = fabrica.CreateClient();
        var resposta = await cliente.GetAsync("/conciliacoes", Parada);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var lista = await resposta.Content.ReadFromJsonAsync<JsonElement[]>(Parada);
        Assert.NotNull(lista);
        Assert.Equal(50, lista.Length);
        Assert.Equal(ids.OrderByDescending(x => x).Take(50), lista.Select(c => c.GetProperty("id").GetInt64()));
    }

    [Fact]
    public async Task Id_inexistente_responde_404()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/conciliacoes/999999", Parada);

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        var problema = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.Equal("Conciliação não encontrada.", problema.GetProperty("detail").GetString());
        Assert.Equal("Recurso não encontrado", problema.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Consulta_por_id_traz_o_resumo()
    {
        await fabrica.LimparAsync(Parada);
        await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));
        var id = await CriarAsync();
        Assert.Equal(2, await ProcessarTudoAsync());

        var corpo = await ConsultarAsync(id);

        Assert.Equal("concluido", corpo.GetProperty("situacao").GetString());
        var resumo = corpo.GetProperty("resumo");
        Assert.Equal(1, resumo.GetProperty("vendas").GetProperty("quantidade").GetInt32());
        Assert.Equal(150.00m, resumo.GetProperty("vendas").GetProperty("valor").GetDecimal());
        Assert.Equal(0, resumo.GetProperty("transacoes").GetProperty("quantidade").GetInt32());
        var tipos = resumo.GetProperty("divergencias").EnumerateArray().Select(d => d.GetProperty("tipo").GetString()).ToArray();
        // Os nove tipos, pelos nomes da spec, inclusive os que deram zero.
        Assert.Equal(9, tipos.Length);
        Assert.Equal("VendaSemPagamento", tipos[0]);
        Assert.Equal("AConferir", tipos[^1]);
        var semPagamento = resumo.GetProperty("divergencias")[0];
        Assert.Equal(1, semPagamento.GetProperty("quantidade").GetInt32());
        Assert.Equal(JsonValueKind.Number, semPagamento.GetProperty("valor").ValueKind);
        Assert.Equal(150.00m, semPagamento.GetProperty("valor").GetDecimal());
    }

    // --- a fila ---

    [Fact]
    public async Task Conciliacao_espera_a_importacao_criada_antes()
    {
        await fabrica.LimparAsync(Parada);
        var importacao = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));
        var id = await CriarAsync();
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(Parada);
        limite.CancelAfter(TimeSpan.FromSeconds(10));

        await using (await _fila.TravarAsync(importacao))
        {
            // A importação está com outro processador; a conciliação não pode passar na frente dela.
            Assert.False(await _fila.Fila.ProcessarProximoAsync(limite.Token));
            Assert.Equal("pendente", (await ConsultarAsync(id)).GetProperty("situacao").GetString());
        }

        Assert.True(await _fila.Fila.ProcessarProximoAsync(limite.Token));
        Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(importacao)).Trabalho.Situacao);
        Assert.Equal("pendente", (await ConsultarAsync(id)).GetProperty("situacao").GetString());

        Assert.True(await _fila.Fila.ProcessarProximoAsync(limite.Token));
        var corpo = await ConsultarAsync(id);
        Assert.Equal("concluido", corpo.GetProperty("situacao").GetString());
        Assert.Equal(1, corpo.GetProperty("resumo").GetProperty("vendas").GetProperty("quantidade").GetInt32());
        var gravadas = await DivergenciasAsync(id);
        Assert.Equal("V-1", Assert.Single(gravadas).IdVenda);
    }

    [Fact]
    public async Task Importacao_criada_depois_ou_que_falhou_nao_segura_a_conciliacao()
    {
        await fabrica.LimparAsync(Parada);

        // Criada depois: a conciliação (mais antiga) roda primeiro, e a importação continua pendente.
        var conciliacao = await CriarAsync();
        var posterior = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));
        Assert.True(await _fila.ProcessarAsync());
        Assert.Equal("concluido", (await ConsultarAsync(conciliacao)).GetProperty("situacao").GetString());
        Assert.Equal(SituacaoDoTrabalho.Pendente, (await _fila.ImportacaoAsync(posterior)).Trabalho.Situacao);

        // Que falhou: a importação gasta as 3 tentativas, e a conciliação criada depois dela roda.
        await fabrica.LimparAsync(Parada);
        var falha = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-2")));
        var depois = await CriarAsync();
        await using (await FalhaForcada.CriarAsync(fabrica.ConnectionString, falhasAntesDeFuncionar: 1_000_000, Parada))
        {
            for (var tentativa = 0; tentativa < 3; tentativa++)
            {
                Assert.True(await _fila.ProcessarAsync());
            }

            Assert.Equal(SituacaoDoTrabalho.Falhou, (await _fila.ImportacaoAsync(falha)).Trabalho.Situacao);
            Assert.Equal("pendente", (await ConsultarAsync(depois)).GetProperty("situacao").GetString());

            Assert.True(await _fila.ProcessarAsync());
            Assert.Equal("concluido", (await ConsultarAsync(depois)).GetProperty("situacao").GetString());
            Assert.False(await _fila.ProcessarAsync());
        }
    }

    [Fact]
    public async Task Exemplos_dao_exatamente_o_gabarito_de_ponta_a_ponta()
    {
        await fabrica.LimparAsync(Parada);
        await EnviarExemplosAsync();
        var id = await CriarAsync();

        Assert.Equal(3, await ProcessarTudoAsync());

        var esperado = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "exemplos", "gabarito.csv"), new UTF8Encoding(true, true))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1)
            .Select(l => l.Split(';'))
            .Select(c => $"{c[0]};{c[1]};{c[2]}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var gravadas = await DivergenciasAsync(id);
        Assert.Equal(10, esperado.Length);
        Assert.Equal(
            esperado,
            gravadas.Select(d => $"{d.Tipo};{d.IdVenda};{string.Join(' ', d.Nsus)}").Order(StringComparer.Ordinal));

        var corpo = await ConsultarAsync(id);
        Assert.Equal("concluido", corpo.GetProperty("situacao").GetString());
        var resumo = corpo.GetProperty("resumo");
        Assert.Equal(17, resumo.GetProperty("vendas").GetProperty("quantidade").GetInt32());
        Assert.Equal(3985.20m, resumo.GetProperty("vendas").GetProperty("valor").GetDecimal());
        Assert.Equal(18, resumo.GetProperty("transacoes").GetProperty("quantidade").GetInt32());
        Assert.Equal(3902.00m, resumo.GetProperty("transacoes").GetProperty("bruto").GetDecimal());
        Assert.Equal(10, resumo.GetProperty("paresPeloNsu").GetInt32());
        Assert.Equal(3, resumo.GetProperty("paresPelosAtributos").GetInt32());
        Assert.Equal(0, resumo.GetProperty("transacoesSemCondicao").GetInt32());
        Assert.Equal(
            gravadas.GroupBy(d => d.Tipo).ToDictionary(g => g.Key, g => g.Count()),
            resumo.GetProperty("divergencias").EnumerateArray()
                .Where(d => d.GetProperty("quantidade").GetInt32() > 0)
                .ToDictionary(d => d.GetProperty("tipo").GetString()!, d => d.GetProperty("quantidade").GetInt32()));
    }

    [Fact]
    public async Task Divergencia_guarda_a_taxa_esperada_do_contrato_em_vigor()
    {
        await fabrica.LimparAsync(Parada);
        await EnviarExemplosAsync();
        var id = await CriarAsync();
        await ProcessarTudoAsync();

        async Task<(decimal Valor, JsonElement Detalhe)> TaxaGravadaAsync()
        {
            var taxa = Assert.Single(await DivergenciasAsync(id), d => d.Tipo == "TaxaDiferente");
            return (taxa.Valor, JsonDocument.Parse(taxa.Detalhe!).RootElement.Clone());
        }

        var (valorAntes, antes) = await TaxaGravadaAsync();
        Assert.Equal(1.50m, valorAntes);
        Assert.Equal(2.99m, antes.GetProperty("taxaContratada").GetDecimal());
        Assert.Equal(8.97m, antes.GetProperty("parcelas")[0].GetProperty("esperada").GetDecimal());
        Assert.Equal(10.47m, antes.GetProperty("parcelas")[0].GetProperty("cobrada").GetDecimal());

        // O contrato muda depois: o que a conciliação gravou não é recalculado.
        using var cliente = fabrica.CreateClient();
        var put = await cliente.PutAsync(
            "/contrato", Json("""{"condicoes":[{"bandeira":"VISA","faixa":"CreditoAVista","taxa":5,"prazoDias":30}]}"""), Parada);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var (valorDepois, depois) = await TaxaGravadaAsync();
        Assert.Equal(valorAntes, valorDepois);
        Assert.Equal(antes.GetRawText(), depois.GetRawText());
    }

    [Fact]
    public async Task Conciliacao_que_falha_tres_vezes_fica_falhou()
    {
        await fabrica.LimparAsync(Parada);
        await EnviarExemplosAsync();
        Assert.Equal(2, await ProcessarTudoAsync());
        var id = await CriarAsync();

        // O UPDATE final da conciliação (o do resumo) falha, depois de as divergências terem sido adicionadas.
        await using (await GatilhoDeTeste.CriarAsync(
            fabrica.ConnectionString, "conciliacoes", "UPDATE", "RAISE EXCEPTION 'falha forçada pelo teste';", quando: null, Parada))
        {
            for (var tentativa = 1; tentativa <= 3; tentativa++)
            {
                Assert.True(await _fila.ProcessarAsync());
                var meio = await ConsultarAsync(id);
                Assert.Equal(tentativa, meio.GetProperty("tentativas").GetInt32());
                Assert.Equal(tentativa == 3 ? "falhou" : "pendente", meio.GetProperty("situacao").GetString());
            }

            Assert.False(await _fila.ProcessarAsync());
        }

        var corpo = await ConsultarAsync(id);
        Assert.Equal("falhou", corpo.GetProperty("situacao").GetString());
        Assert.Contains("falha forçada pelo teste", corpo.GetProperty("erro").GetString());
        Assert.Equal(JsonValueKind.Null, corpo.GetProperty("resumo").ValueKind);
        Assert.Equal(0, await _fila.ContarAsync("divergencias"));
    }
}
