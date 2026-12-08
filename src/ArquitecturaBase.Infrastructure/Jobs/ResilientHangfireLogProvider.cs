using Hangfire.AspNetCore;
using Hangfire.Logging;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Hangfire guarda su <see cref="ILogProvider"/> en un campo estático global (<see cref="LogProvider.SetCurrentLogProvider"/>).
/// Cuando en pruebas o recargas un host temporal se cierra, su <see cref="ILoggerFactory"/> queda dispuesto y el próximo host que
/// instancie filtros o clientes antes de pisar el proveedor global recibiría <see cref="ObjectDisposedException"/>. Este
/// adaptador delega en <see cref="AspNetCoreLogProvider"/> mientras el host vive y absorbe <see cref="ObjectDisposedException"/>
/// una vez dispuesto.
/// </summary>
internal sealed class ResilientHangfireLogProvider(ILoggerFactory loggerFactory) : ILogProvider
{
    private readonly AspNetCoreLogProvider _inner = new(loggerFactory);

    public ILog GetLogger(string name)
    {
        try
        {
            return new ResilientLog(_inner.GetLogger(name));
        }
        catch (ObjectDisposedException)
        {
            return NoOpLog.Instance;
        }
    }

    private sealed class ResilientLog(ILog inner) : ILog
    {
        public bool Log(Hangfire.Logging.LogLevel logLevel, Func<string>? messageFunc, Exception? exception = null)
        {
            try
            {
                return inner.Log(logLevel, messageFunc, exception);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    private sealed class NoOpLog : ILog
    {
        public static readonly NoOpLog Instance = new();

        public bool Log(Hangfire.Logging.LogLevel logLevel, Func<string>? messageFunc, Exception? exception = null) => false;
    }
}
