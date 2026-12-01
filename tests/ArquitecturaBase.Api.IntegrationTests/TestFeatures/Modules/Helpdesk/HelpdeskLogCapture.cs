using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;

/// <summary>Guarda cada log de los hosts que la suman, con su excepción, para buscar ahí el token de Jira.</summary>
internal sealed class HelpdeskLogCapture : ILoggerProvider
{
    private readonly ConcurrentQueue<string> entries = new();

    public IReadOnlyCollection<string> Entries => entries;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, entries);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var structured = state is IEnumerable<KeyValuePair<string, object?>> values
                ? string.Join(' ', values.Select(value => $"{value.Key}={value.Value}"))
                : "";
            entries.Enqueue($"{category}: {formatter(state, exception)} {structured} {exception}");
        }
    }
}
