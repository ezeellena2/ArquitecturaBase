using ArquitecturaBase.Application.Interfaces.Integrations.Caching;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Caching;

/// <summary>
/// Dueño de la clave de los ajustes en Redis: <see cref="Persistence.Readers.SystemSettingsReader"/> la llena con
/// ella y este tipo la descarta.
/// </summary>
internal sealed partial class SystemSettingsCache(RedisCache cache, ILogger<SystemSettingsCache> logger) : ISystemSettingsCache
{
    public static readonly RedisCacheKey SnapshotKey = new("settings:snapshot:v1");

    public async Task InvalidateAsync(CancellationToken _)
    {
        // A committed change must invalidate even when its request has ended.
        try
        {
            await cache.RemoveAsync(SnapshotKey, CancellationToken.None);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            SnapshotNotDiscarded(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Redis did not respond after the settings commit. The previous snapshot expires with its TTL.")]
    private static partial void SnapshotNotDiscarded(ILogger logger, Exception exception);
}
