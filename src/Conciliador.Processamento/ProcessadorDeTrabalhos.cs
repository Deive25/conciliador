using System.Globalization;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conciliador.Processamento;

/// <summary>
/// Consome a fila de trabalhos. No 1.1 só espera o banco e as migrações ficarem em dia (quem as aplica é a API,
/// ADR 0002) e avisa que está pronto. A consulta à fila entra no 1.3.
/// </summary>
public sealed class ProcessadorDeTrabalhos : BackgroundService
{
    private static readonly TimeSpan IntervaloPadrao = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _escopos;
    private readonly TimeProvider _relogio;
    private readonly ILogger<ProcessadorDeTrabalhos> _log;
    private readonly TimeSpan _intervalo;

    public ProcessadorDeTrabalhos(
        IServiceScopeFactory escopos,
        IConfiguration configuracao,
        TimeProvider relogio,
        ILogger<ProcessadorDeTrabalhos> log)
    {
        _escopos = escopos;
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

            // A consulta à fila entra no 1.3. Até lá, fica ocioso até o cancelamento.
            await Task.Delay(Timeout.InfiniteTimeSpan, _relogio, parada);
        }
        catch (OperationCanceledException) when (parada.IsCancellationRequested)
        {
            // Parada normal do host.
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
