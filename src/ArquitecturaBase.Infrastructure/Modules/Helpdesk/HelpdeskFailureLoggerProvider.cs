using System.Diagnostics;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Toma lo que la app anota como Error o Critical (fase 6, JT64) para los pedidos «Sistema»: la categoría, el EventId, el tipo completo
/// de la excepción, la plantilla de la ruta que el log trae como valor estructurado <c>Route</c> (la suma el log del 500), el código de
/// <see cref="Activity.Current"/> con la forma W3C y la hora, y lo deja en <see cref="HelpdeskFailureQueue"/>. Nunca el mensaje ni la
/// excepción, que pueden traer datos de personas. Nunca espera ni lanza. Ignora las categorías del módulo (sus espacios de nombres
/// <c>Modules.Helpdesk</c>), así una falla al guardar un pedido no se realimenta. Lo registra el módulo, sólo prendido.
/// </summary>
internal sealed class HelpdeskFailureLoggerProvider(HelpdeskFailureQueue queue, TimeProvider timeProvider) : ILoggerProvider
{
    private const string ModuleNamespace = ".Modules.Helpdesk";

    public ILogger CreateLogger(string categoryName) =>
        IsModuleCategory(categoryName) ? NullLogger.Instance : new FailureLogger(categoryName, queue, timeProvider);

    public void Dispose()
    {
    }

    private static bool IsModuleCategory(string category) =>
        category.EndsWith(ModuleNamespace, StringComparison.Ordinal) || category.Contains(ModuleNamespace + ".", StringComparison.Ordinal);

    private sealed class FailureLogger(string category, HelpdeskFailureQueue queue, TimeProvider timeProvider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Error or LogLevel.Critical;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            try
            {
                queue.Write(new HelpdeskFailure(
                    category,
                    eventId.Id,
                    eventId.Name,
                    exception?.GetType().FullName,
                    RouteOf(state),
                    Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null,
                    timeProvider.GetUtcNow().UtcDateTime));
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                // Whoever writes the log never pays for this: the failure stays only in the logs.
            }
        }

        private static string? RouteOf<TState>(TState state)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> values) return null;
            foreach (var (key, value) in values)
            {
                if (key == "Route") return value as string;
            }

            return null;
        }
    }
}
