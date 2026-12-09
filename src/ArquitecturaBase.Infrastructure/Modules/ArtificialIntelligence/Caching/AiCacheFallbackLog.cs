using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;

internal sealed partial class AiCacheFallbackLog(ILogger logger)
{
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private long lastWarning;

    public void ReadFromSource(Exception exception)
    {
        var previous = Interlocked.Read(ref lastWarning);
        var now = Stopwatch.GetTimestamp();
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
            && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
        {
            RedisReadUnavailable(logger, exception);
        }
    }

    public void InvalidationFailed(Exception exception) => RedisInvalidationFailed(logger, exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond during an AI cache read.")]
    private static partial void RedisReadUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not discard the AI settings cache. The committed update succeeded and the entry will expire.")]
    private static partial void RedisInvalidationFailed(ILogger logger, Exception exception);
}
