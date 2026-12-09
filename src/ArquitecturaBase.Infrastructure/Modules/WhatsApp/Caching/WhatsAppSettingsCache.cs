using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;

internal sealed class WhatsAppSettingsCache(RedisCache cache, ILogger<WhatsAppSettingsCache> logger) : IWhatsAppSettingsCache
{
    internal static readonly RedisCacheKey Key = new("whatsapp:settings:v1");

    public async Task InvalidateAsync(CancellationToken _)
    {
        try
        {
            await cache.RemoveAsync(Key, CancellationToken.None);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            WhatsAppCacheLog.InvalidationFailed(logger, Key.Value, exception.GetType().Name);
        }
    }
}
