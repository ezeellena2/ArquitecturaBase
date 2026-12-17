using System.Globalization;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;

internal sealed class AiConnectionCache(RedisCache cache, IServiceScopeFactory scopes, AiAssistantLimits limits,
    ILogger<AiConnectionCache> logger) : IAiConnectionCache
{
    private static readonly RedisCacheKey MetadataKey = new("ai:connection:meta:v3");
    private static readonly TimeSpan MetadataLifetime = TimeSpan.FromSeconds(300);
    private static readonly TimeSpan ModelLifetime = TimeSpan.FromMinutes(15);
    private readonly AiCacheFallbackLog fallback = new(logger);

    public async Task<AiConnectionResponse> FindMetadataAsync(CancellationToken cancellationToken)
    {
        var metadata = await ReadMetadataAsync(cancellationToken);
        return AiConnectionResponse.Of(metadata.Provider, metadata.Model, metadata.HasCredential, metadata.Enabled,
            metadata.Revision, metadata.ConversationRetentionDays, limits, metadata.Endpoint, metadata.HomeDailyQuota);
    }

    private async Task<AiConnectionMetadataRow> ReadMetadataAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<IAiConnectionMetadataReader, int, AiConnectionMetadataRow>(
                MetadataKey, 0, static (reader, _, ct) => reader.FindMetadataAsync(ct), MetadataLifetime, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            fallback.ReadFromSource(exception);
        }

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAiConnectionMetadataReader>().FindMetadataAsync(cancellationToken);
    }

    public async Task<Result<AiModelCatalog>> ListSavedModelsAsync(AiProvider provider, long revision,
        CancellationToken cancellationToken)
    {
        var key = new RedisCacheKey(string.Create(CultureInfo.InvariantCulture, $"ai:models:saved:{provider}:{revision}:v2"));
        var lookup = new SavedModelsLookup(provider, revision);
        try
        {
            var models = await cache.GetOrCreateInOwnScopeAsync<SavedModelsReader, SavedModelsLookup, AiModelCatalog?>(
                key, lookup, static (reader, state, ct) => reader.ReadForCacheAsync(state, ct),
                ModelLifetime, static models => models is not null, cancellationToken);
            if (models is not null) return Result.Success(models);
            if (lookup.Response is { } response) return response;
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another read from the provider was in progress, or this one, which the wait cut: it is not called again.
            return lookup.Response ?? Result.Failure<AiModelCatalog>(LlmErrors.Unavailable);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            fallback.ReadFromSource(exception);
            // A failed Redis publish may happen after the provider already answered.
            if (lookup.Response is { } response) return response;
            if (lookup.ProviderStarted) return LlmErrors.Unavailable;
        }

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SavedModelsReader>().ReadAsync(lookup, cancellationToken);
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(MetadataKey, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            fallback.InvalidationFailed(exception);
        }
    }

    internal sealed class SavedModelsReader(IAiConnectionReader reader, IAiSecretProtector secrets, ILlmClient client)
    {
        public async Task<AiModelCatalog?> ReadForCacheAsync(SavedModelsLookup lookup, CancellationToken cancellationToken)
        {
            var result = await ReadAsync(lookup, cancellationToken);
            lookup.Response = result;
            return result.IsSuccess ? result.Value : null;
        }

        public async Task<Result<AiModelCatalog>> ReadAsync(SavedModelsLookup lookup, CancellationToken cancellationToken)
        {
            // An edit may commit between the request's validation and this independent scope.
            var saved = await reader.FindAsync(cancellationToken);
            if (saved.Revision != lookup.Revision) return AiConnectionErrors.RevisionConflict;
            if (!AiProviders.IsSupported(saved.Provider) || saved.ProtectedApiKey is null) return AiConnectionErrors.CredentialRequired;
            if (saved.Provider != lookup.Provider) return AiConnectionErrors.ProviderChanged;
            if (secrets.Unprotect(saved.Scope, saved.ProtectedApiKey) is not { } apiKey) return AiConnectionErrors.CredentialUnavailable;

            lookup.ProviderStarted = true;
            return await client.ListModelsAsync(new(lookup.Provider, apiKey) { Endpoint = saved.Endpoint }, cancellationToken);
        }
    }

    internal sealed class SavedModelsLookup(AiProvider provider, long revision)
    {
        public AiProvider Provider { get; } = provider;
        public long Revision { get; } = revision;
        public bool ProviderStarted { get; set; }
        public Result<AiModelCatalog>? Response { get; set; }
    }
}
