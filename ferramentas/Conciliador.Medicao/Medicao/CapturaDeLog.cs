using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Conciliador.Medicao.Execucao;

/// <summary>Uma linha de log como ela foi escrita: o texto e os campos estruturados (<c>{LeituraMs}</c> vira o par <c>LeituraMs</c> e o valor).</summary>
public sealed record RegistroDeLog(string Categoria, LogLevel Nivel, string Mensagem, IReadOnlyList<KeyValuePair<string, object?>> Estado)
{
    /// <summary>O campo estruturado como número, ou <c>null</c> se a linha não o tem.</summary>
    public long? Numero(string campo)
    {
        foreach (var (nome, valor) in Estado)
        {
            if (nome == campo && valor is not null)
            {
                return Convert.ToInt64(valor, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }
}

/// <summary>
/// Guarda os logs na memória, com o estado estruturado, para a medição ler os tempos de cada etapa pelos campos
/// e não pelo texto.
/// </summary>
public sealed class CapturaDeLog : ILoggerProvider
{
    private readonly ConcurrentQueue<RegistroDeLog> _registros = new();

    public IReadOnlyList<RegistroDeLog> Registros => [.. _registros];

    public void Limpar() => _registros.Clear();

    public ILogger CreateLogger(string categoryName) => new Registrador(categoryName, _registros);

    public void Dispose()
    {
    }

    private sealed class Registrador(string categoria, ConcurrentQueue<RegistroDeLog> registros) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            IReadOnlyList<KeyValuePair<string, object?>> campos =
                state is IReadOnlyList<KeyValuePair<string, object?>> lista ? [.. lista] : [];
            registros.Enqueue(new RegistroDeLog(categoria, logLevel, formatter(state, exception), campos));
        }
    }
}
