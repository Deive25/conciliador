using Conciliador.Processamento.Contratos;
using Conciliador.Processamento.Dados;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Conciliador.Testes.Integracao;

/// <summary>
/// Sobe a API de verdade contra um PostgreSQL 17 real (Testcontainers).
/// Uma instância é compartilhada por todos os testes da coleção <see cref="ApiCollection"/>.
/// </summary>
public sealed class FabricaDaApi : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _banco = new PostgreSqlBuilder("postgres:17-alpine").Build();

    /// <summary>Limite pequeno de propósito, para o teste do 413 não precisar de um arquivo de 200 MB.</summary>
    public const long LimiteDoArquivo = 65536;

    /// <summary>Pasta de entrada só desta execução, apagada no fim.</summary>
    public string PastaDeEntrada { get; } =
        Path.Combine(Path.GetTempPath(), "conciliador-testes", Guid.NewGuid().ToString("N"));

    public string ConnectionString => _banco.GetConnectionString();

    public async ValueTask InitializeAsync() => await _banco.StartAsync();

    /// <summary>
    /// Esvazia as tabelas (e restaura o contrato de exemplo) e a pasta de entrada. Os testes que contam linhas ou arquivos chamam isto antes,
    /// porque a coleção divide um banco e uma pasta só (e os testes da coleção rodam um de cada vez).
    /// </summary>
    public async Task LimparAsync(CancellationToken parada)
    {
        await using (var escopo = Services.CreateAsyncScope())
        {
            var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
            await banco.Database.ExecuteSqlRawAsync("TRUNCATE trabalhos, importacoes, vendas, parcelas, condicoes_contrato, conciliacoes, divergencias CASCADE", parada);
            // A coleção divide o banco: todo teste começa com o contrato de exemplo, como numa API recém-subida.
            await escopo.ServiceProvider.GetRequiredService<ServicoDoContrato>().CriarExemploSeVazioAsync(parada);
        }

        if (Directory.Exists(PastaDeEntrada))
        {
            foreach (var arquivo in Directory.GetFiles(PastaDeEntrada))
            {
                File.Delete(arquivo);
            }
        }
    }

    /// <summary>Os arquivos que estão hoje na pasta de entrada.</summary>
    public string[] ArquivosNaPasta() =>
        Directory.Exists(PastaDeEntrada) ? Directory.GetFiles(PastaDeEntrada) : [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Conciliador", ConnectionString);
        builder.UseSetting("Importacao:PastaDeEntrada", PastaDeEntrada);
        builder.UseSetting("Importacao:TamanhoMaximoEmBytes", LimiteDoArquivo.ToString());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _banco.DisposeAsync();
        if (Directory.Exists(PastaDeEntrada))
        {
            Directory.Delete(PastaDeEntrada, recursive: true);
        }
    }
}

/// <summary>
/// Fábrica sem container: serve aos testes de subida e de banco fora do ar,
/// que passam a configuração que quiserem (ou nenhuma).
/// </summary>
public sealed class FabricaSemBanco(IReadOnlyDictionary<string, string?> configuracao) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (chave, valor) in configuracao)
        {
            if (valor is not null)
            {
                builder.UseSetting(chave, valor);
            }
        }
    }
}
