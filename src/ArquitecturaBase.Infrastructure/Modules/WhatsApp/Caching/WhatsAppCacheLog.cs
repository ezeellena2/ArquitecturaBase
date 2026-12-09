using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;

internal static partial class WhatsAppCacheLog
{
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);

    internal static void Fallback(ILogger logger, ref long lastWarning, string projection, Exception exception)
    {
        var now = Stopwatch.GetTimestamp();
        var previous = Interlocked.Read(ref lastWarning);
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
            && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
        {
            ReadFallback(logger, projection, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond. The WhatsApp {Projection} came from its source ({ExceptionType}).")]
    private static partial void ReadFallback(ILogger logger, string projection, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond after a WhatsApp commit. Snapshot {Snapshot} expires with its TTL ({ExceptionType}).")]
    internal static partial void InvalidationFailed(ILogger logger, string snapshot, string exceptionType);
}
