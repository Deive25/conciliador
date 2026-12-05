using System.Net;
using Npgsql;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class SaudeTests(FabricaDaApi fabrica)
{
    [Fact]
    public async Task Saude_com_banco_no_ar_responde_200()
    {
        using var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/saude", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("Healthy", await resposta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Migracao_inicial_aplicada()
    {
        // Força a subida da API (que aplica as migrações) antes de olhar o banco.
        using var cliente = fabrica.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        await using var conexao = new NpgsqlConnection(fabrica.ConnectionString);
        await conexao.OpenAsync(ct);
        await using var comando = new NpgsqlCommand(
            "select count(*) from \"__EFMigrationsHistory\" where migration_id like '%\\_Inicial'", conexao);
        var total = (long)(await comando.ExecuteScalarAsync(ct))!;

        Assert.Equal(1, total);
    }

    [Fact]
    public async Task Saude_sem_banco_responde_503()
    {
        // Porta 1: ninguém escuta. Sem migrações na subida, a API sobe mesmo assim e o /saude acusa o banco.
        var configuracao = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Conciliador"] = "Host=localhost;Port=1;Database=conciliador;Username=conciliador;Timeout=2",
            ["Banco:AplicarMigracoesNaSubida"] = "false",
        };
        await using var fabricaSemBanco = new FabricaSemBanco(configuracao);
        using var cliente = fabricaSemBanco.CreateClient();

        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var resposta = await cliente.GetAsync("/saude", TestContext.Current.CancellationToken);
        relogio.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resposta.StatusCode);
        Assert.Equal("Unhealthy", await resposta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(relogio.Elapsed < TimeSpan.FromSeconds(10), $"Demorou {relogio.Elapsed}.");
    }
}
