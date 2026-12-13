using System.Diagnostics;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing;

internal sealed partial class ArcaPointsOfSaleCache(RedisCache cache, IServiceScopeFactory scopes, ILogger<ArcaPointsOfSaleCache> logger)
    : IArcaPointsOfSaleCache
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private long lastWarning;

    public async Task<ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>> ReadAsync(ArcaServiceSession session, CancellationToken cancellationToken)
    {
        var key = new RedisCacheKey($"arca:wsfe:pos:{session.Certificate.ConnectionId:N}:v1");
        var lookup = new PointsLookup(session);
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<IArcaInvoicingClient, PointsLookup, ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>>(
                key, lookup, static (client, state, token) => state.ReadAsync(client, token),
                Expiration, static reply => reply is { Status: ArcaServiceCheckStatus.Ready, Value: not null }, cancellationToken);
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another read of WSFEv1 was in progress, or this one, which the wait cut: it is not read again.
            return lookup.Outcome ?? ArcaServiceReply.Failed<IReadOnlyList<ArcaPointOfSale>>(ArcaServiceCheckStatus.Unavailable);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = Interlocked.Read(ref lastWarning);
            var now = Stopwatch.GetTimestamp();
            if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
                && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
            {
                LogFallback(logger, exception);
            }

            if (lookup.Outcome is { } outcome) return outcome;

            await using var scope = scopes.CreateAsyncScope();
            return await lookup.ReadAsync(scope.ServiceProvider.GetRequiredService<IArcaInvoicingClient>(), cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond while reading WSFEv1 points of sale.")]
    private static partial void LogFallback(ILogger logger, Exception exception);

    private sealed class PointsLookup(ArcaServiceSession session)
    {
        public ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>? Outcome { get; private set; }

        public async Task<ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>> ReadAsync(IArcaInvoicingClient client, CancellationToken cancellationToken)
        {
            Outcome = await client.ListPointsOfSaleAsync(session.Certificate, session.Ticket, cancellationToken);
            return Outcome;
        }
    }
}
