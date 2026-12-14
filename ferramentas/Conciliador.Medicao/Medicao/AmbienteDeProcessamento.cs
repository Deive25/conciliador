using Conciliador.Processamento;
using Conciliador.Processamento.Contratos;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Conciliador.Medicao.Execucao;

/// <summary>
/// O processamento do Worker dentro do processo (plano do 1.6, decisão 2): a mesma injeção de dependências
/// (<c>AddProcessamento</c>, sem o processador hospedado), o banco migrado e o contrato de exemplo gravado.
/// A fila é chamada um trabalho por vez. A pasta de entrada é só desta instância e some no fim.
/// </summary>
public sealed class AmbienteDeProcessamento : IAsyncDisposable
{
    private AmbienteDeProcessamento(ServiceProvider servicos, CapturaDeLog log, string pastaDeEntrada)
    {
        Servicos = servicos;
        Log = log;
        PastaDeEntrada = pastaDeEntrada;
    }

    public ServiceProvider Servicos { get; }

    public CapturaDeLog Log { get; }

    public string PastaDeEntrada { get; }

    public static async Task<AmbienteDeProcessamento> CriarAsync(string connectionString, CancellationToken parada)
    {
        var pasta = Path.Combine(Path.GetTempPath(), "conciliador-medicao", Guid.NewGuid().ToString("N"));
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Conciliador"] = connectionString,
                ["Importacao:PastaDeEntrada"] = pasta,
            })
            .Build();

        var captura = new CapturaDeLog();
        var servicos = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuracao)
            .AddLogging(logging =>
            {
                // Só o que é nosso: o EF e o Npgsql registram cada comando em Information e encheriam a captura.
                logging.SetMinimumLevel(LogLevel.Information);
                logging.AddFilter("Microsoft", LogLevel.Warning);
                logging.AddFilter("Npgsql", LogLevel.Warning);
                logging.AddProvider(captura);
            })
            .AddProcessamento(configuracao, comProcessador: false)
            .BuildServiceProvider();

        try
        {
            await using var escopo = servicos.CreateAsyncScope();
            await escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>().Database.MigrateAsync(parada);
            await escopo.ServiceProvider.GetRequiredService<ServicoDoContrato>().CriarExemploSeVazioAsync(parada);
        }
        catch
        {
            await servicos.DisposeAsync();
            throw;
        }

        return new AmbienteDeProcessamento(servicos, captura, pasta);
    }

    public async ValueTask DisposeAsync()
    {
        await Servicos.DisposeAsync();
        if (Directory.Exists(PastaDeEntrada))
        {
            Directory.Delete(PastaDeEntrada, recursive: true);
        }
    }
}
