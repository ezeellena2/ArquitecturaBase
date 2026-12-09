using Hangfire.AspNetCore;
using Hangfire.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Hangfire guarda su <see cref="ILogProvider"/> en un único campo estático de proceso (<see cref="LogProvider.SetCurrentLogProvider"/>).
/// Cada contenedor registra su propia fábrica en una pila compartida. El proveedor global deriva los logs al último host
/// que sigue activo, aunque el contenedor de un host ya detenido siga disponiendo sus servicios.
/// </summary>
internal sealed class ResilientHangfireLogProvider : IDisposable
{
    private static readonly Lock Gate = new();
    private static readonly List<ResilientHangfireLogProvider> ActiveProviders = [];

    private readonly AspNetCoreLogProvider _inner;
    private readonly CancellationToken _applicationStopped;

    public static ILogProvider Shared { get; } = new MultiplexingLogProvider();

    public ResilientHangfireLogProvider(ILoggerFactory loggerFactory, IHostApplicationLifetime lifetime)
    {
        _inner = new AspNetCoreLogProvider(loggerFactory);
        _applicationStopped = lifetime.ApplicationStopped;
        lock (Gate)
        {
            ActiveProviders.Add(this);
            LogProvider.SetCurrentLogProvider(Shared);
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            ActiveProviders.Remove(this);
        }
    }

    private static ResilientHangfireLogProvider[] SnapshotProviders()
    {
        lock (Gate)
        {
            return [.. ActiveProviders];
        }
    }

    private sealed class MultiplexingLogProvider : ILogProvider
    {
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
                if (provider._applicationStopped.IsCancellationRequested)
                {
                    continue;
                }

                try
                {
                    return provider._inner.GetLogger(name).Log(logLevel, messageFunc, exception);
                }
                catch (ObjectDisposedException)
                {
                    provider.Dispose();
                }
            }

            return false;
        }
    }
}
