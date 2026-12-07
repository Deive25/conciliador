using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Conciliador.Processamento.Dados;
using Microsoft.Extensions.DependencyInjection;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class ConsultaDeImportacoesTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lista_traz_as_50_mais_recentes_da_mais_nova_para_a_mais_antiga()
    {
        await fabrica.LimparAsync(Parada);
        await using (var escopo = fabrica.Services.CreateAsyncScope())
        {
            var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
            var agora = DateTimeOffset.UtcNow;
            for (var i = 0; i < 55; i++)
            {
                banco.Importacoes.Add(new Importacao
                {
                    Trabalho = new Trabalho { Tipo = TipoDeTrabalho.Importacao, CriadoEm = agora, AtualizadoEm = agora },
                    Tipo = TipoDeImportacao.Vendas,
                    NomeOriginal = $"arquivo-{i}.csv",
                    Arquivo = $"{i}.csv",
                    TamanhoBytes = 10,
                    Sha256 = i.ToString("x").PadLeft(64, '0'),
                    RecebidaEm = agora,
                });
                await banco.SaveChangesAsync(Parada); // um por vez: o id segue a ordem do laço
            }
        }
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/importacoes", Parada);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var lista = await resposta.Content.ReadFromJsonAsync<JsonElement[]>(Parada);
        Assert.NotNull(lista);
        Assert.Equal(50, lista.Length);
        Assert.Equal("arquivo-54.csv", lista[0].GetProperty("nomeOriginal").GetString());
        Assert.Equal("arquivo-5.csv", lista[^1].GetProperty("nomeOriginal").GetString());
        var ids = lista.Select(i => i.GetProperty("id").GetInt64()).ToArray();
        Assert.Equal(ids.OrderByDescending(id => id), ids);
    }

    [Fact]
    public async Task Consulta_por_id_traz_a_importacao_pendente()
    {
        await fabrica.LimparAsync(Parada);
        using var cliente = fabrica.CreateClient();
        var conteudo = Encoding.UTF8.GetBytes($"id_venda\n{Guid.NewGuid()}\n");
        var formulario = new MultipartFormDataContent { { new ByteArrayContent(conteudo), "arquivo", "vendas.csv" } };
        var envio = await cliente.PostAsync("/importacoes?tipo=recebiveis", formulario, Parada);

        var resposta = await cliente.GetAsync(envio.Headers.Location, Parada);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.Equal("recebiveis", corpo.GetProperty("tipo").GetString());
        Assert.Equal("pendente", corpo.GetProperty("situacao").GetString());
        Assert.Equal(0, corpo.GetProperty("tentativas").GetInt32());
        Assert.Equal(JsonValueKind.Null, corpo.GetProperty("contagens").ValueKind);
        Assert.Equal(0, corpo.GetProperty("totalErros").GetInt32());
        Assert.Equal(0, corpo.GetProperty("erros").GetArrayLength());
    }

    [Fact]
    public async Task Id_inexistente_responde_404()
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/importacoes/999999999", Parada);

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        Assert.Equal("Importação não encontrada.", corpo.GetProperty("detail").GetString());
        Assert.Equal(404, corpo.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task OpenApi_descreve_o_envio_multipart()
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/openapi/v1.json", Parada);

        var documento = await resposta.Content.ReadFromJsonAsync<JsonElement>(Parada);
        var envio = documento.GetProperty("paths").GetProperty("/importacoes").GetProperty("post");
        var schema = envio.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        var arquivo = schema.GetProperty("properties").GetProperty("arquivo");
        Assert.Equal("string", arquivo.GetProperty("type").GetString());
        Assert.Equal("binary", arquivo.GetProperty("format").GetString());
        Assert.Contains("arquivo", schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains(envio.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "tipo");
    }
}
