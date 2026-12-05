using System.Net;
using System.Text.Json;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class DocumentacaoTests(FabricaDaApi fabrica)
{
    [Fact]
    public async Task OpenApi_publicado()
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(documento.RootElement.TryGetProperty("openapi", out _));
    }

    [Fact]
    public async Task Scalar_publicado()
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/scalar", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("text/html", resposta.Content.Headers.ContentType?.MediaType);
    }
}
