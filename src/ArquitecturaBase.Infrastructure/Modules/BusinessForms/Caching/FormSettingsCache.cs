using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Infrastructure.Caching;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Caching;

/// <summary>
/// Owner of the Redis cache key for Configuración › Formularios (EC-3, ADR 0009): <see cref="Persistence.Readers.FormSettingsReader"/>
/// populates it for up to 60 seconds and this adapter discards it after saving.
/// </summary>
internal sealed class FormSettingsCache(RedisCache? cache = null) : IFormSettingsCache
{
    // Uses the settings:* cache namespace (like SystemSettingsCache) because forms:* is reserved for FormAdvisoryLockKeys.
    public static readonly RedisCacheKey CacheKey = new("settings:forms:v1");

    public Task InvalidateAsync(CancellationToken cancellationToken) =>
        cache is null ? Task.CompletedTask : cache.RemoveAsync(CacheKey, cancellationToken);
}
