using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Caching;

/// <summary>
/// Owner of the Redis cache key for Configuración › Formularios (EC-3, ADR 0009): <see cref="Persistence.Readers.FormSettingsReader"/>
/// populates it for up to five minutes and this adapter discards it after saving.
/// </summary>
internal sealed partial class FormSettingsCache(RedisCache? cache = null, ILogger<FormSettingsCache>? logger = null) : IFormSettingsCache
{
    // Uses the settings:* cache namespace (like SystemSettingsCache) because forms:* is reserved for FormAdvisoryLockKeys.
    public static readonly RedisCacheKey CacheKey = new("settings:forms:v1");

    public async Task InvalidateAsync(CancellationToken _)
    {
        if (cache is null) return;

        try
        {
            await cache.RemoveAsync(CacheKey, CancellationToken.None);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            if (logger is not null) LogDiscardFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond after the form settings commit. The previous snapshot expires with its TTL.")]
    private static partial void LogDiscardFailed(ILogger logger, Exception exception);
}
