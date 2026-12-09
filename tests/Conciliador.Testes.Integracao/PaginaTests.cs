using System.Net;
using System.Text.RegularExpressions;

namespace Conciliador.Testes.Integracao;

/// <summary>A página única (plano do 1.5, decisões 9 a 13): os arquivos estáticos, a CSP e os exemplos para baixar.</summary>
[Collection(ApiCollection.Nome)]
public partial class PaginaTests(FabricaDaApi fabrica)
{
    private const string Csp = "default-src 'self'";

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/index.html", "text/html")]
    [InlineData("/app.js", "text/javascript")]
    [InlineData("/estilo.css", "text/css")]
    public async Task Raiz_serve_a_pagina_com_a_csp(string caminho, string tipoEsperado)
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync(caminho, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        // O .NET serve o JS como text/javascript; application/javascript também serviria ao navegador.
        var tipo = resposta.Content.Headers.ContentType?.MediaType;
        Assert.True(
            tipo == tipoEsperado || (tipoEsperado == "text/javascript" && tipo == "application/javascript"),
            $"Tipo de conteúdo inesperado: {tipo}");
        Assert.Equal(Csp, Assert.Single(resposta.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData("vendas.csv")]
    [InlineData("recebiveis.csv")]
    public async Task Exemplos_para_baixar_iguais_aos_do_repositorio(string nome)
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync($"/exemplos/{nome}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var servido = await resposta.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        var original = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "exemplos", nome), TestContext.Current.CancellationToken);
        Assert.Equal(original, servido);
        Assert.NotEmpty(servido);
    }

    [Theory]
    [InlineData("/scalar")]
    [InlineData("/contrato")]
    [InlineData("/saude")]
    public async Task Scalar_e_as_rotas_de_dados_continuam_sem_a_csp(string caminho)
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync(caminho, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.False(resposta.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task Pagina_sem_estilo_nem_evento_em_linha_e_js_sem_innerHTML()
    {
        using var cliente = fabrica.CreateClient();
        var html = await cliente.GetStringAsync("/", TestContext.Current.CancellationToken);
        var js = await cliente.GetStringAsync("/app.js", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("style=", html, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(EventoEmLinha().Matches(html));
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);

        foreach (var proibido in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write" })
        {
            Assert.DoesNotContain(proibido, js, StringComparison.Ordinal);
        }
    }

    /// <summary>Atributo de evento (<c>onclick=</c>, <c>onerror=</c>...): espaço, "on", letras e "=".</summary>
    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EventoEmLinha();
}
