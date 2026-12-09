using Hangfire.AspNetCore;
using Hangfire.Logging;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Hangfire guarda su <see cref="ILogProvider"/> en un único campo estático de proceso (<see cref="LogProvider.SetCurrentLogProvider"/>).
/// Cuando conviven varios hosts en paralelo o un host temporal se cierra en pruebas, pisar ese campo con una instancia atada a un solo
/// contenedor dejaría un <see cref="ILoggerFactory"/> dispuesto y silenciaría a los hosts sobrevivientes. Cada contenedor registra su
/// propia instancia descartable en una pila thread-safe compartida, de modo que el cierre de un host temporal retira sólo su fábrica y
/// Hangfire sigue registrando sobre el último host vivo.
/// </summary>
internal sealed class ResilientHangfireLogProvider : ILogProvider, IDisposable
{
    private static readonly Lock Gate = new();
    private static readonly List<AspNetCoreLogProvider> ActiveProviders = [];
    private static bool _installed;

    private readonly AspNetCoreLogProvider _inner;
    private bool _disposed;

    public ResilientHangfireLogProvider(ILoggerFactory loggerFactory)
    {
        _inner = new AspNetCoreLogProvider(loggerFactory);
        lock (Gate)
        {
            ActiveProviders.Add(_inner);
            if (!_installed)
            {
                LogProvider.SetCurrentLogProvider(MultiplexingLogProvider.Instance);
                _installed = true;
            }
        }
    }

    public ILog GetLogger(string name) => MultiplexingLogProvider.Instance.GetLogger(name);

    public void Dispose()
    {
        lock (Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ActiveProviders.Remove(_inner);
        }
    }

    private static AspNetCoreLogProvider[] SnapshotProviders()
    {
        lock (Gate)
        {
            return [.. ActiveProviders];
        }
    }

    private static void RemoveDisposed(AspNetCoreLogProvider disposedProvider)
    {
        lock (Gate)
        {
            ActiveProviders.Remove(disposedProvider);
        }
    }

    private sealed class MultiplexingLogProvider : ILogProvider
    {
        public static readonly MultiplexingLogProvider Instance = new();

        public ILog GetLogger(string name) => new MultiplexingLog(name);
    }

    private sealed class MultiplexingLog(string name) : ILog
    {
        public bool Log(Hangfire.Logging.LogLevel logLevel, Func<string>? messageFunc, Exception? exception = null)
        {
            var providers = SnapshotProviders();
            for (var index = providers.Length - 1; index >= 0; index--)
            {
                var provider = providers[index];
                try
                {
                    return provider.GetLogger(name).Log(logLevel, messageFunc, exception);
                }
                catch (ObjectDisposedException)
                {
                    RemoveDisposed(provider);
                }
            }

            return false;
        }
    }
}
