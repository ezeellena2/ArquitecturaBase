using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;

internal sealed class AiBusinessInformationCache(RedisCache cache, IServiceScopeFactory scopes,
    ILogger<AiBusinessInformationCache> logger) : IAiBusinessInformationCache
{
    private static readonly RedisCacheKey Key = new("ai:business-info:v1");
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(300);
    private readonly AiCacheFallbackLog fallback = new(logger);

    public async Task<AiBusinessInformationResponse> FindAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<IAiBusinessInformationReader, int, AiBusinessInformationResponse>(
                Key, 0, static (reader, _, ct) => reader.FindAsync(ct), Lifetime, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            fallback.ReadFromSource(exception);
        }

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAiBusinessInformationReader>().FindAsync(cancellationToken);
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(Key, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            fallback.InvalidationFailed(exception);
        }
    }
}
