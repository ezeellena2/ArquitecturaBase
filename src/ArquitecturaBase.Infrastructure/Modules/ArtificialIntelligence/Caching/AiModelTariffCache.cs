using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;

internal sealed class AiModelTariffCache(RedisCache cache, IServiceScopeFactory scopes, ILogger<AiModelTariffCache> logger) : IAiModelTariffCache
{
    private static readonly RedisCacheKey TariffsKey = new("ai:tariffs:openrouter:v1");
    private static readonly TimeSpan TariffLifetime = TimeSpan.FromMinutes(15);
    private const int MaxPayloadBytes = 256 * 1024;
    private readonly AiCacheFallbackLog fallback = new(logger);

    public async Task<IReadOnlyList<AiModelTariffResponse>> ListPublicTariffsAsync(CancellationToken cancellationToken)
    {
        var state = new TariffLookup();
        try
        {
            var tariffs = await cache.GetOrCreateInOwnScopeAsync<TariffsReader, TariffLookup, IReadOnlyList<AiModelTariffResponse>?>(
                TariffsKey, state, static (reader, lookup, ct) => reader.ReadAsync(lookup, ct),
                TariffLifetime, static tariffs => tariffs is not null, cancellationToken, maxBytes: MaxPayloadBytes);
            return tariffs ?? [];
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            return state.Response ?? [];
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            fallback.ReadFromSource(exception);
            if (state.Response is { } response) return response;
            if (state.ProviderStarted) return [];
        }

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TariffsReader>().ReadAsync(state, cancellationToken) ?? [];
    }

    internal sealed class TariffsReader(ILlmClient client)
    {
        public async Task<IReadOnlyList<AiModelTariffResponse>?> ReadAsync(TariffLookup lookup, CancellationToken cancellationToken)
        {
            lookup.ProviderStarted = true;
            var catalog = await client.ListModelsAsync(new(AiProvider.OpenRouter, string.Empty), cancellationToken);
            if (catalog.IsFailure) return null;
            IReadOnlyList<AiModelTariffResponse> tariffs =
            [
                .. catalog.Value.Models
                    .Where(model => model.Pricing is not null)
                    .Select(model => new AiModelTariffResponse(model.Id, model.CanonicalSlug, model.Pricing!)),
            ];
            lookup.Response = tariffs;
            return tariffs;
        }
    }

    internal sealed class TariffLookup
    {
        public bool ProviderStarted { get; set; }
        public IReadOnlyList<AiModelTariffResponse>? Response { get; set; }
    }
}
