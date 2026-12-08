using Conciliador.Processamento.Conciliacoes;
using Conciliador.Processamento.Contratos;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Conciliador.Processamento.Importacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Conciliador.Processamento;

public static class ConfiguracaoDoProcessamento
{
    /// <summary>
    /// Registra o que a API e o Worker têm em comum: o banco, o relógio, o recebimento de arquivos e o processador.
    /// A connection string é obrigatória e não tem valor padrão: sem ela, a subida falha dizendo o que configurar.
    /// </summary>
    /// <param name="comProcessador">
    /// <c>true</c> (o Worker) registra o processador como serviço de segundo plano.
    /// A API passa <c>Processamento:NaApi</c>, que é falso por padrão.
    /// </param>
    public static IServiceCollection AddProcessamento(
        this IServiceCollection servicos,
        IConfiguration configuracao,
        bool comProcessador = true)
    {
        var connectionString = configuracao.GetConnectionString("Conciliador");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Configure a connection string ConnectionStrings__Conciliador.");
        }

        servicos.AddDbContext<ConciliadorDbContext>(opcoes =>
            opcoes.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

        // Um relógio só para o sistema inteiro (e para os testes trocarem por um falso).
        servicos.TryAddSingleton(TimeProvider.System);

        // Lidas só quando alguém pede (e não na subida), para os testes poderem configurar antes de usar.
        servicos.TryAddSingleton(provedor => OpcoesDeImportacao.De(provedor.GetRequiredService<IConfiguration>()));
        servicos.AddScoped<ReceptorDeImportacoes>();
        servicos.AddScoped<ImportadorDeArquivos>();

        // O contrato e as conciliações (1.4).
        servicos.AddScoped<ServicoDoContrato>();
        servicos.AddScoped<CriadorDeConciliacoes>();
        servicos.AddScoped<ExecutorDeConciliacoes>();

        // A fila fica sempre registrada, mesmo sem o processador hospedado: os testes a chamam direto.
        servicos.AddSingleton<FilaDeTrabalhos>();

        if (comProcessador)
        {
            servicos.AddHostedService<ProcessadorDeTrabalhos>();
        }

        return servicos;
    }
}
