using System.Diagnostics;
using System.Globalization;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing;

internal sealed partial class ArcaCatalogFeedCache(RedisCache cache, IServiceScopeFactory scopes, ILogger<ArcaCatalogFeedCache> logger)
    : IArcaCatalogFeedCache
{
    private static readonly TimeSpan Expiration = TimeSpan.FromHours(6);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private long lastWarning;

    public async Task<StructuredFeedReadResponse> ReadAsync(Guid connectionId, string catalogKey, DateOnly date, CancellationToken cancellationToken)
    {
        var key = new RedisCacheKey($"arca:wsfe:params:{connectionId:N}:{catalogKey}:{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}:v1");
        var lookup = new CatalogLookup(connectionId, catalogKey, date);
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<IArcaCatalogFeedSource, CatalogLookup, StructuredFeedReadResponse>(
                key, lookup, static (source, state, token) => state.ReadAsync(source, token),
                Expiration, static response => response.Items is not null, cancellationToken);
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another read of WSFEv1 was in progress, or this one, which the wait cut: it is not read again.
            return lookup.Outcome ?? StructuredFeedReadResponse.Failed(ArcaConnectionErrors.Unavailable.Code);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = Interlocked.Read(ref lastWarning);
            var now = Stopwatch.GetTimestamp();
            if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
                && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
                LogFallback(logger, exception);
            if (lookup.Outcome is { } outcome) return outcome;

            await using var scope = scopes.CreateAsyncScope();
            var source = scope.ServiceProvider.GetRequiredService<IArcaCatalogFeedSource>();
            return await source.ReadAsync(connectionId, catalogKey, date, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond while reading WSFEv1 catalog parameters from ARCA.")]
    private static partial void LogFallback(ILogger logger, Exception exception);

    private sealed class CatalogLookup(Guid connectionId, string catalogKey, DateOnly date)
    {
        public StructuredFeedReadResponse? Outcome { get; private set; }

        public async Task<StructuredFeedReadResponse> ReadAsync(IArcaCatalogFeedSource source, CancellationToken cancellationToken)
        {
            Outcome = await source.ReadAsync(connectionId, catalogKey, date, cancellationToken);
            return Outcome;
        }
    }
}
