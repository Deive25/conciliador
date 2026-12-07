using System.Globalization;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conciliador.Processamento;

/// <summary>
/// Consome a fila de trabalhos. Primeiro espera o banco e as migrações ficarem em dia (quem as aplica é a API,
/// ADR 0002) e avisa que está pronto; depois repete: processa um trabalho, ou espera o intervalo se não havia (ADR 0005).
/// </summary>
public sealed class ProcessadorDeTrabalhos : BackgroundService
{
    private static readonly TimeSpan IntervaloPadrao = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _escopos;
    private readonly FilaDeTrabalhos _fila;
    private readonly TimeProvider _relogio;
    private readonly ILogger<ProcessadorDeTrabalhos> _log;
    private readonly TimeSpan _intervalo;

    public ProcessadorDeTrabalhos(
        IServiceScopeFactory escopos,
        IConfiguration configuracao,
        FilaDeTrabalhos fila,
        TimeProvider relogio,
        ILogger<ProcessadorDeTrabalhos> log)
    {
        _escopos = escopos;
        _fila = fila;
        _relogio = relogio;
        _log = log;
        _intervalo = TimeSpan.TryParse(
            configuracao["Processamento:IntervaloDeEspera"], CultureInfo.InvariantCulture, out var valor) && valor > TimeSpan.Zero
            ? valor
            : IntervaloPadrao;
    }

    protected override async Task ExecuteAsync(CancellationToken parada)
    {
        try
        {
            await EsperarBancoEMigracoesAsync(parada);
            _log.LogInformation("Processador pronto.");

            await ConsumirFilaAsync(parada);
        }
        catch (OperationCanceledException) when (parada.IsCancellationRequested)
        {
            // Parada normal do host.
        }
    }

    /// <summary>
    /// Enquanto houver trabalho, processa um atrás do outro, sem esperar. Sem trabalho, espera o intervalo.
    /// Uma exceção (banco fora do ar no meio, por exemplo) é registrada e o laço tenta de novo depois do intervalo:
    /// o processo nunca cai por causa dela.
    /// </summary>
    private async Task ConsumirFilaAsync(CancellationToken parada)
    {
        string? ultimoMotivo = null;

        while (true)
        {
            try
            {
                var haviaTrabalho = await _fila.ProcessarProximoAsync(parada);
                ultimoMotivo = null;
                if (haviaTrabalho)
                {
                    continue;
                }
            }
            catch (Exception erro) when (!(erro is OperationCanceledException && parada.IsCancellationRequested))
            {
                // Só a mensagem da exceção base (sem stack trace e sem connection string), e uma vez por motivo.
                var motivo = erro.GetBaseException().Message;
                if (motivo != ultimoMotivo)
                {
                    _log.LogWarning("Falha ao processar a fila, nova tentativa em instantes: {Motivo}", motivo);
                    ultimoMotivo = motivo;
                }
            }

            await Task.Delay(_intervalo, _relogio, parada);
        }
    }

    /// <summary>
    /// Tenta de novo a cada intervalo até o banco responder e não haver migração pendente.
    /// Nunca aplica migrações e nunca derruba o processo por causa do banco.
    /// </summary>
    private async Task EsperarBancoEMigracoesAsync(CancellationToken parada)
    {
        string? ultimoAviso = null;
        string? ultimoMotivo = null;

        while (true)
        {
            var (aviso, motivo) = await VerificarAsync(parada);
            if (aviso is null)
            {
                return;
            }

            // Senha errada, banco inexistente ou nome que não resolve: o motivo precisa aparecer no log.
            // Só a mensagem da exceção (sem stack trace); a connection string nunca é registrada.
            // Vem antes do aviso, para quem espera o aviso já encontrar o motivo.
            if (motivo is not null && motivo != ultimoMotivo)
            {
                _log.LogWarning("Não foi possível usar o banco: {Motivo}", motivo);
            }

            ultimoMotivo = motivo;

            // Só registra o aviso quando a situação muda, para não encher o log a cada tentativa.
            if (aviso != ultimoAviso)
            {
                _log.LogInformation("{Aviso}", aviso);
                ultimoAviso = aviso;
            }

            await Task.Delay(_intervalo, _relogio, parada);
        }
    }

    /// <summary>
    /// Devolve o aviso da espera (<c>null</c> se tudo estiver em dia) e, quando foi uma exceção, a mensagem dela.
    /// </summary>
    private async Task<(string? Aviso, string? Motivo)> VerificarAsync(CancellationToken parada)
    {
        try
        {
            await using var escopo = _escopos.CreateAsyncScope();
            var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();

            // Abrir a conexão de verdade (e não CanConnectAsync, que engole o erro e devolve só false)
            // deixa a exceção mostrar por que o banco não serve.
            await banco.Database.OpenConnectionAsync(parada);

            var pendentes = await banco.Database.GetPendingMigrationsAsync(parada);
            return pendentes.Any() ? ("Aguardando as migrações da API…", null) : (null, null);
        }
        catch (Exception erro) when (erro is not OperationCanceledException)
        {
            return ("Aguardando o banco…", erro.GetBaseException().Message);
        }
    }
}
