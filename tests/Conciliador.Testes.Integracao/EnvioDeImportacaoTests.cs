using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class EnvioDeImportacaoTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    /// <summary>Conteúdo único por chamada: o hash nunca repete entre testes.</summary>
    private static byte[] ConteudoUnico() =>
        Encoding.UTF8.GetBytes($"id_venda;valor\n{Guid.NewGuid()};10,00\n");

    private static MultipartFormDataContent Formulario(byte[] conteudo, string nome = "vendas.csv", string campo = "arquivo")
    {
        var formulario = new MultipartFormDataContent();
        formulario.Add(new ByteArrayContent(conteudo), campo, nome);
        return formulario;
    }

    private static string Sha256(byte[] conteudo) => Convert.ToHexStringLower(SHA256.HashData(conteudo));

    private static async Task<JsonElement> CorpoAsync(HttpResponseMessage resposta)
    {
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync(Parada));
        return documento.RootElement.Clone();
    }

    [Fact]
    public async Task Envio_novo_responde_202_com_Location_e_grava_o_arquivo()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var conteudo = ConteudoUnico();

        var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo), Parada);

        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        var corpo = await CorpoAsync(resposta);
        var id = corpo.GetProperty("id").GetInt64();
        Assert.Equal($"/importacoes/{id}", resposta.Headers.Location?.OriginalString);
        Assert.Equal("vendas", corpo.GetProperty("tipo").GetString());
        Assert.Equal("vendas.csv", corpo.GetProperty("nomeOriginal").GetString());
        Assert.Equal("pendente", corpo.GetProperty("situacao").GetString());
        Assert.Equal(conteudo.Length, corpo.GetProperty("tamanhoBytes").GetInt64());
        Assert.Equal(Sha256(conteudo), corpo.GetProperty("sha256").GetString());

        var arquivo = Assert.Single(fabrica.ArquivosNaPasta());
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(arquivo, Parada));
    }

    [Fact]
    public async Task Mesmo_arquivo_responde_200_com_a_mesma_importacao()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var conteudo = ConteudoUnico();

        var primeira = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo, "janeiro.csv"), Parada);
        var segunda = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo, "outro-nome.csv"), Parada);

        Assert.Equal(HttpStatusCode.Accepted, primeira.StatusCode);
        Assert.Equal(HttpStatusCode.OK, segunda.StatusCode);
        var corpoDaPrimeira = await CorpoAsync(primeira);
        var corpoDaSegunda = await CorpoAsync(segunda);
        Assert.Equal(corpoDaPrimeira.GetProperty("id").GetInt64(), corpoDaSegunda.GetProperty("id").GetInt64());
        // A importação devolvida é a original, com o nome da primeira vez.
        Assert.Equal("janeiro.csv", corpoDaSegunda.GetProperty("nomeOriginal").GetString());
        Assert.Single(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Envios_simultaneos_do_mesmo_arquivo_criam_uma_importacao()
    {
        await fabrica.LimparAsync(Parada);
        var conteudo = ConteudoUnico();

        var envios = Enumerable.Range(0, 5).Select(async _ =>
        {
            using var cliente = fabrica.CreateClient();
            var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo), Parada);
            return (resposta.StatusCode, Id: (await CorpoAsync(resposta)).GetProperty("id").GetInt64());
        });
        var resultados = await Task.WhenAll(envios);

        Assert.Single(resultados, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.Equal(4, resultados.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Single(resultados.Select(r => r.Id).Distinct());

        await using var escopo = fabrica.Services.CreateAsyncScope();
        var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
        Assert.Equal(1, await banco.Importacoes.CountAsync(Parada));
        Assert.Equal(1, await banco.Trabalhos.CountAsync(Parada));
        Assert.Single(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Mesmo_arquivo_como_outro_tipo_cria_outra_importacao()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var conteudo = ConteudoUnico();

        var vendas = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo), Parada);
        var recebiveis = await cliente.PostAsync("/importacoes?tipo=recebiveis", Formulario(conteudo), Parada);

        Assert.Equal(HttpStatusCode.Accepted, vendas.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, recebiveis.StatusCode);
        Assert.NotEqual(
            (await CorpoAsync(vendas)).GetProperty("id").GetInt64(),
            (await CorpoAsync(recebiveis)).GetProperty("id").GetInt64());
        Assert.Equal(2, fabrica.ArquivosNaPasta().Length);
    }

    [Fact]
    public async Task Importacao_que_falhou_nao_bloqueia_o_reenvio()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var conteudo = ConteudoUnico();

        var primeira = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo), Parada);
        var idDaPrimeira = (await CorpoAsync(primeira)).GetProperty("id").GetInt64();
        await using (var escopo = fabrica.Services.CreateAsyncScope())
        {
            var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
            await banco.Database.ExecuteSqlAsync($"UPDATE importacoes SET falhou = true WHERE id = {idDaPrimeira}", Parada);
        }

        var segunda = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(conteudo), Parada);

        Assert.Equal(HttpStatusCode.Accepted, segunda.StatusCode);
        Assert.NotEqual(idDaPrimeira, (await CorpoAsync(segunda)).GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Arquivo_vazio_responde_400()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario([]), Parada);

        await ConferirErroDeCampoAsync(resposta, "arquivo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?tipo=Vendas")]
    [InlineData("?tipo=pix")]
    public async Task Tipo_invalido_responde_400(string consulta)
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync("/importacoes" + consulta, Formulario(ConteudoUnico()), Parada);

        await ConferirErroDeCampoAsync(resposta, "tipo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Envio_sem_o_campo_arquivo_responde_400()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync(
            "/importacoes?tipo=vendas", Formulario(ConteudoUnico(), campo: "outro"), Parada);

        await ConferirErroDeCampoAsync(resposta, "arquivo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Corpo_que_nao_e_multipart_responde_400()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync(
            "/importacoes?tipo=vendas", new ByteArrayContent(ConteudoUnico()) { Headers = { { "Content-Type", "text/csv" } } }, Parada);
        var semCorpo = await cliente.PostAsync("/importacoes?tipo=vendas", content: null, Parada);

        await ConferirErroDeCampoAsync(resposta, "arquivo");
        await ConferirErroDeCampoAsync(semCorpo, "arquivo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    private static ByteArrayContent MultipartBruto(string corpo) =>
        new(Encoding.UTF8.GetBytes(corpo)) { Headers = { { "Content-Type", "multipart/form-data; boundary=XX" } } };

    [Fact]
    public async Task Multipart_cortado_no_meio_responde_400_e_nao_deixa_arquivo()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var corpo = "--XX\r\nContent-Disposition: form-data; name=\"arquivo\"; filename=\"a.csv\"\r\n\r\nid_venda;x\r\n1;2\r\n";

        var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", MultipartBruto(corpo), Parada);

        await ConferirErroDeCampoAsync(resposta, "arquivo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Multipart_so_com_a_abertura_responde_400()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", MultipartBruto("--XX\r\n"), Parada);

        await ConferirErroDeCampoAsync(resposta, "arquivo");
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Falha_ao_gravar_na_pasta_continua_500()
    {
        await fabrica.LimparAsync(Parada);
        // A "pasta" de entrada é um arquivo comum: criar a pasta ou o arquivo dentro dela falha no servidor.
        var umArquivo = Path.Combine(Path.GetTempPath(), $"nao-e-pasta-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(umArquivo, "x", Parada);
        try
        {
            await using var outra = fabrica.WithWebHostBuilder(b => b.UseSetting("Importacao:PastaDeEntrada", umArquivo));
            using var cliente = outra.CreateClient();

            var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(ConteudoUnico()), Parada);

            Assert.Equal(HttpStatusCode.InternalServerError, resposta.StatusCode);
        }
        finally
        {
            File.Delete(umArquivo);
        }
    }

    [Fact]
    public async Task Arquivo_acima_do_limite_responde_413_e_nao_deixa_arquivo()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var grande = new byte[FabricaDaApi.LimiteDoArquivo + 1];
        Array.Fill(grande, (byte)'a');

        var resposta = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(grande), Parada);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        var corpo = await CorpoAsync(resposta);
        Assert.Equal("Arquivo grande demais", corpo.GetProperty("title").GetString());
        Assert.Contains("limite de 64 KB", corpo.GetProperty("detail").GetString());
        Assert.Empty(fabrica.ArquivosNaPasta());

        // No limite exato, o arquivo passa.
        var noLimite = new byte[FabricaDaApi.LimiteDoArquivo];
        Array.Fill(noLimite, (byte)'b');
        var aceito = await cliente.PostAsync("/importacoes?tipo=vendas", Formulario(noLimite), Parada);
        Assert.Equal(HttpStatusCode.Accepted, aceito.StatusCode);
    }

    [Fact]
    public async Task Nome_do_arquivo_com_pastas_e_limpo_e_nunca_vira_caminho()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsync(
            "/importacoes?tipo=vendas", Formulario(ConteudoUnico(), @"..\..\fora\vendas de janeiro.csv"), Parada);

        Assert.Equal(HttpStatusCode.Accepted, resposta.StatusCode);
        Assert.Equal("vendas de janeiro.csv", (await CorpoAsync(resposta)).GetProperty("nomeOriginal").GetString());
        var arquivo = Assert.Single(fabrica.ArquivosNaPasta());
        Assert.Equal(Path.GetFullPath(fabrica.PastaDeEntrada), Path.GetDirectoryName(Path.GetFullPath(arquivo)));
    }

    private static async Task ConferirErroDeCampoAsync(HttpResponseMessage resposta, string campo)
    {
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        var corpo = await CorpoAsync(resposta);
        Assert.Equal("Requisição inválida", corpo.GetProperty("title").GetString());
        var mensagens = corpo.GetProperty("errors").GetProperty(campo);
        Assert.False(string.IsNullOrWhiteSpace(mensagens[0].GetString()));
    }
}
