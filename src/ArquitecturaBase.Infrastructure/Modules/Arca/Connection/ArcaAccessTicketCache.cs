using System.Diagnostics;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection;

internal sealed partial class ArcaAccessTicketCache(RedisCache cache, IServiceScopeFactory scopes, IOptions<ArcaOptions> options,
    TimeProvider timeProvider, ILogger<ArcaAccessTicketCache> logger) : IArcaAccessTicketCache
{
    private static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private long lastWarning;

    public async Task<ArcaTicketRow?> FindAsync(Guid certificateId, ArcaServiceCode service, CancellationToken cancellationToken)
    {
        var lookup = new TicketLookup(certificateId, service);
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<IArcaConnectionReader, TicketLookup, ArcaTicketRow?>(
                Key(certificateId, service), lookup, static (reader, attempt, ct) => attempt.ReadAsync(reader, ct), Lifetime, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception) && (!lookup.Started || lookup.Completed))
        {
            ReportRedisUnavailable();
            if (lookup.Completed) return lookup.Row;

            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IArcaConnectionReader>().FindTicketAsync(certificateId, service, cancellationToken);
        }
    }

    public async Task InvalidateAsync(Guid certificateId, ArcaServiceCode service)
    {
        try
        {
            await cache.RemoveAsync(Key(certificateId, service), CancellationToken.None);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            ReportRedisUnavailable();
        }
    }

    private TimeSpan? Lifetime(ArcaTicketRow? row)
    {
        if (row is null) return null;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var margin = options.Value.TicketMargin;
        TimeSpan remaining;
        if (row.BlockedUntilUtc is { } blocked && blocked > now)
        {
            remaining = blocked - now;
        }
        else if (row.ProtectedCredentials is not null && row.ExpiresAtUtc is { } expires && expires - now > margin)
        {
            remaining = expires - now - margin;
        }
        else
        {
            return null;
        }
        return remaining < MaximumLifetime ? remaining : MaximumLifetime;
    }

    private static RedisCacheKey Key(Guid certificateId, ArcaServiceCode service) =>
        new($"arca:ticket:{certificateId:N}:{service.Value}:v1");

    private void ReportRedisUnavailable()
    {
        var now = Stopwatch.GetTimestamp();
        var previous = Interlocked.Read(ref lastWarning);
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
            && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
        {
            TicketCacheUnavailable(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond for an ARCA ticket cache operation. PostgreSQL keeps the confirmed ticket.")]
    private static partial void TicketCacheUnavailable(ILogger logger);

    private sealed class TicketLookup(Guid certificateId, ArcaServiceCode service)
    {
        public bool Started { get; private set; }
        public bool Completed { get; private set; }
        public ArcaTicketRow? Row { get; private set; }

        public async Task<ArcaTicketRow?> ReadAsync(IArcaConnectionReader reader, CancellationToken cancellationToken)
        {
            Started = true;
            Row = await reader.FindTicketAsync(certificateId, service, cancellationToken);
            Completed = true;
            return Row;
        }
    }
}
