using Conciliador.Processamento;
using Conciliador.Processamento.Dados;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;

namespace Conciliador.Testes.Integracao;

public class ProcessadorTests
{
    [Fact]
    public async Task Processador_espera_as_migracoes_e_fica_pronto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync(ct);

        // Um host só com o processador, num banco novo e sem migrações (o Worker, sem a API).
        var configuracao = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Conciliador"] = container.GetConnectionString(),
            ["Processamento:IntervaloDeEspera"] = "00:00:00.100",
        };
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(configuracao);
        builder.Logging.ClearProviders();
        builder.Logging.AddFakeLogging();
        builder.Services.AddProcessamento(builder.Configuration);
        using var host = builder.Build();
        var logs = host.Services.GetFakeLogCollector();

        await host.StartAsync(ct);
        try
        {
            await EsperarMensagemAsync(logs, "Aguardando as migrações da API…", ct);
            Assert.DoesNotContain(logs.GetSnapshot(), l => l.Message == "Processador pronto.");

            // A "API" aplica as migrações; o processador percebe e fica pronto.
            await using (var escopo = host.Services.CreateAsyncScope())
            {
                await escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>().Database.MigrateAsync(ct);
            }

            await EsperarMensagemAsync(logs, "Processador pronto.", ct);
        }
        finally
        {
            await host.StopAsync(ct);
        }
    }

    [Fact]
    public async Task Processador_espera_o_banco_e_nao_cai()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Conciliador"] = "Host=localhost;Port=1;Database=conciliador;Username=conciliador;Timeout=2",
            ["Processamento:IntervaloDeEspera"] = "00:00:00.100",
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddFakeLogging();
        builder.Services.AddProcessamento(builder.Configuration);
        using var host = builder.Build();
        var logs = host.Services.GetFakeLogCollector();

        await host.StartAsync(ct);
        try
        {
            await EsperarMensagemAsync(logs, "Aguardando o banco…", ct);
            Assert.Contains(
                logs.GetSnapshot(),
                l => l.Level == LogLevel.Warning && l.Message.Contains("Não foi possível usar o banco:"));
            Assert.DoesNotContain(logs.GetSnapshot(), l => l.Message == "Processador pronto.");
        }
        finally
        {
            await host.StopAsync(ct);
        }
    }

    [Fact]
    public async Task Processador_so_roda_na_api_quando_configurado()
    {
        var semChave = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Conciliador"] = "Host=localhost;Port=1;Database=conciliador;Username=conciliador;Timeout=2",
            ["Banco:AplicarMigracoesNaSubida"] = "false",
        };
        var comChave = new Dictionary<string, string?>(semChave) { ["Processamento:NaApi"] = "true" };

        await using (var fabrica = new FabricaSemBanco(semChave))
        {
            Assert.DoesNotContain(
                fabrica.Services.GetServices<IHostedService>(), s => s is ProcessadorDeTrabalhos);
        }

        await using (var fabrica = new FabricaSemBanco(comChave))
        {
            Assert.Contains(
                fabrica.Services.GetServices<IHostedService>(), s => s is ProcessadorDeTrabalhos);
        }
    }

    private static async Task EsperarMensagemAsync(FakeLogCollector logs, string mensagem, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(30));
        while (!logs.GetSnapshot().Any(l => l.Message == mensagem))
        {
            await Task.Delay(50, limite.Token);
        }
    }
}
