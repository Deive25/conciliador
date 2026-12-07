using Conciliador.Processamento;
using Conciliador.Processamento.Dados;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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

    [Fact]
    public async Task Processador_na_api_importa_os_exemplos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync(ct);
        var pasta = Path.Combine(Path.GetTempPath(), "conciliador-testes", Guid.NewGuid().ToString("N"));

        // A API com o processador dentro (o deploy gratuito), num banco e numa pasta só deste teste.
        await using var fabrica = new FabricaComProcessador(container.GetConnectionString(), pasta);
        try
        {
            using var cliente = fabrica.CreateClient();
            var vendas = await EnviarExemploAsync(cliente, "vendas", ct);
            var recebiveis = await EnviarExemploAsync(cliente, "recebiveis", ct);

            var importacaoDeVendas = await EsperarConclusaoAsync(cliente, vendas, ct);
            var importacaoDeRecebiveis = await EsperarConclusaoAsync(cliente, recebiveis, ct);

            Assert.Equal("concluido", importacaoDeVendas.GetProperty("situacao").GetString());
            Assert.Equal(19, importacaoDeVendas.GetProperty("contagens").GetProperty("lidas").GetInt32());
            Assert.Equal(19, importacaoDeVendas.GetProperty("contagens").GetProperty("novas").GetInt32());
            Assert.Equal("concluido", importacaoDeRecebiveis.GetProperty("situacao").GetString());
            Assert.Equal(27, importacaoDeRecebiveis.GetProperty("contagens").GetProperty("lidas").GetInt32());
            Assert.Equal(0, importacaoDeRecebiveis.GetProperty("totalErros").GetInt32());

            // Os arquivos saem da pasta depois do COMMIT (um instante depois de a situação mudar).
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(10));
            while (Directory.GetFiles(pasta).Length > 0)
            {
                await Task.Delay(50, limite.Token);
            }
        }
        finally
        {
            if (Directory.Exists(pasta))
            {
                Directory.Delete(pasta, recursive: true);
            }
        }
    }

    private static async Task<long> EnviarExemploAsync(HttpClient cliente, string tipo, CancellationToken ct)
    {
        await using var arquivo = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "exemplos", $"{tipo}.csv"));
        using var formulario = new MultipartFormDataContent { { new StreamContent(arquivo), "arquivo", $"{tipo}.csv" } };
        var resposta = await cliente.PostAsync($"/importacoes?tipo={tipo}", formulario, ct);
        Assert.Equal(System.Net.HttpStatusCode.Accepted, resposta.StatusCode);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync(ct));
        return documento.RootElement.GetProperty("id").GetInt64();
    }

    /// <summary>Consulta a importação até o trabalho sair de "pendente", com limite de tempo.</summary>
    private static async Task<JsonElement> EsperarConclusaoAsync(HttpClient cliente, long id, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            using var documento = JsonDocument.Parse(await cliente.GetStringAsync($"/importacoes/{id}", limite.Token));
            if (documento.RootElement.GetProperty("situacao").GetString() != "pendente")
            {
                return documento.RootElement.Clone();
            }

            await Task.Delay(100, limite.Token);
        }
    }

    private sealed class FabricaComProcessador(string connectionString, string pasta) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Conciliador", connectionString);
            builder.UseSetting("Importacao:PastaDeEntrada", pasta);
            builder.UseSetting("Processamento:NaApi", "true");
            builder.UseSetting("Processamento:IntervaloDeEspera", "00:00:00.100");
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
