using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Caching;

internal sealed partial class HelpdeskSettingsCache(RedisCache cache, ILogger<HelpdeskSettingsCache> logger)
    : IHelpdeskSettingsCache
{
    internal static readonly RedisCacheKey Key = new("settings:helpdesk:v1");

    public async Task InvalidateAsync()
    {
        try
        {
            await cache.RemoveAsync(Key, CancellationToken.None);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogDiscardFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond after the helpdesk settings commit. The previous snapshot expires with its TTL.")]
    private static partial void LogDiscardFailed(ILogger logger, Exception exception);
}
