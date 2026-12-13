using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ArquitecturaBase.Infrastructure.Caching;

/// <summary>
/// The sole data-cache adapter. Factories run in an independent scope; a Redis lease coordinates fills across hosts.
/// Invalidation and lease expiry prevent an obsolete owner from publishing or releasing another owner's lease.
/// </summary>
internal sealed partial class RedisCache(
    IConnectionMultiplexer connection,
    IServiceScopeFactory scopes,
    IOptions<RedisCacheOptions> options,
    ILogger<RedisCache> logger,
    [FromKeyedServices(typeof(RedisCache))] TimeProvider timeProvider)
{
    internal const string MeterName = "ArquitecturaBase.Caching";

    /// <summary>
    /// Redis did not answer: no connection, a command that timed out (<see cref="RedisTimeoutException"/> is a
    /// <see cref="TimeoutException"/>), a server error, or the fill wait running out. Only callers that can go on without
    /// the cache catch it (N9): the settings read the database and the seed keeps starting. A cancellation the caller's
    /// token did not cause (the client cancels the pending commands when it drops a hung socket) is Redis not answering
    /// too: every public operation turns it into a <see cref="TimeoutException"/>, except one a fill's own source throws,
    /// which comes out as it is. A command the client fails with its pipe's exception when it drops that socket is too:
    /// <c>CommandAsync</c> turns it into a <see cref="RedisConnectionException"/>. The fill wait running out is a
    /// <see cref="FillWaitTimeoutException"/>, with Redis answering: a reader of an external provider catches it first and
    /// does not call the provider again (M12).
    /// </summary>
    internal static bool IsUnavailable(Exception exception) => exception is RedisException or TimeoutException;

    public async Task<bool> TryAcquireExclusiveLeaseAsync(RedisCacheKey key, string owner, TimeSpan duration, CancellationToken cancellationToken)
    {
        key.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        try
        {
            return await CommandAsync(connection.GetDatabase().StringSetAsync(
                key.LeaseKey(options.Value.KeyPrefix), owner, duration, When.NotExists), cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotAnswered(exception);
        }
    }

    public async Task<bool> RenewExclusiveLeaseAsync(RedisCacheKey key, string owner, TimeSpan duration, CancellationToken cancellationToken)
    {
        key.Validate();
        try
        {
            return (long)await CommandAsync(connection.GetDatabase().ScriptEvaluateAsync(RedisCacheScripts.RenewExclusiveLease,
                [key.LeaseKey(options.Value.KeyPrefix)], [owner, (long)duration.TotalMilliseconds]), cancellationToken) == 1;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotAnswered(exception);
        }
    }

    public async Task ReleaseExclusiveLeaseAsync(RedisCacheKey key, string owner, TimeSpan cooldown, CancellationToken cancellationToken)
    {
        key.Validate();
        try
        {
            await CommandAsync(connection.GetDatabase().ScriptEvaluateAsync(RedisCacheScripts.ReleaseExclusiveLease,
                [key.LeaseKey(options.Value.KeyPrefix)], [owner, (long)cooldown.TotalMilliseconds]), cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotAnswered(exception);
        }
    }

    private static readonly Meter CacheMeter = new(MeterName);
    private static readonly Counter<long> Hits = CacheMeter.CreateCounter<long>("cache.hits");
    private static readonly Counter<long> Misses = CacheMeter.CreateCounter<long>("cache.misses");
    private static readonly Histogram<double> FactoryDuration = CacheMeter.CreateHistogram<double>("cache.factory.duration", "s");
    private static readonly Histogram<double> WaitDuration = CacheMeter.CreateHistogram<double>("cache.lease.wait.duration", "s");
    private static readonly Histogram<long> PayloadSize = CacheMeter.CreateHistogram<long>("cache.payload.size", "By");
    private static readonly TimeSpan InvalidPayloadWarningWindow = TimeSpan.FromMinutes(1);
    private long lastInvalidPayloadWarning;

    public Task<TValue> GetOrCreateInOwnScopeAsync<TReader, TState, TValue>(
        RedisCacheKey key,
        TState state,
        Func<TReader, TState, CancellationToken, Task<TValue>> read,
        TimeSpan expiration,
        CancellationToken cancellationToken,
        int? maxBytes = null)
        where TReader : notnull =>
        GetOrCreateInOwnScopeAsync(key, state, read, expiration, static _ => true, cancellationToken, maxBytes);

    /// <summary>
    /// The same read, but only a value <paramref name="keep"/> accepts is stored: one it rejects (a failure of an external
    /// provider) is returned without storing it, like an oversized one, and the next miss reads again.
    /// </summary>
    public Task<TValue> GetOrCreateInOwnScopeAsync<TReader, TState, TValue>(
        RedisCacheKey key,
        TState state,
        Func<TReader, TState, CancellationToken, Task<TValue>> read,
        TimeSpan expiration,
        Func<TValue, bool> keep,
        CancellationToken cancellationToken,
        int? maxBytes = null)
        where TReader : notnull
    {
        ArgumentNullException.ThrowIfNull(keep);
        if (expiration <= TimeSpan.Zero || expiration.TotalMilliseconds > long.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(expiration));
        }

        return GetOrCreateInOwnScopeAsync(key, state, read, value => keep(value) ? expiration : null, cancellationToken, maxBytes);
    }

    /// <summary>Computes the lifetime after the factory reads the value. Null or a nonpositive lifetime skips publication.</summary>
    public async Task<TValue> GetOrCreateInOwnScopeAsync<TReader, TState, TValue>(
        RedisCacheKey key,
        TState state,
        Func<TReader, TState, CancellationToken, Task<TValue>> read,
        Func<TValue, TimeSpan?> lifetime,
        CancellationToken cancellationToken,
        int? maxBytes = null)
        where TReader : notnull
    {
        key.ValidateDataKey();
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(lifetime);
        if (maxBytes is <= 0 or > RedisCacheOptions.MaximumPayloadBytesLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        }

        var settings = options.Value;
        var maximumPayloadBytes = maxBytes ?? settings.MaximumPayloadBytes;
        var database = connection.GetDatabase();
        RedisKey dataKey = key.DataKey(settings.KeyPrefix);
        RedisKey leaseKey = key.LeaseKey(settings.KeyPrefix);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.WaitSeconds), timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var token = linked.Token;
        var started = Stopwatch.GetTimestamp();
        var missed = false;
        var waitingForFill = false;
        var filling = false;
        var retryMilliseconds = settings.RetryMilliseconds;
        var owner = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var leaseMilliseconds = (long)TimeSpan.FromSeconds(settings.LeaseSeconds).TotalMilliseconds;

        try
        {
            while (true)
            {
                var reply = (RedisResult[])(await CommandAsync(database.ScriptEvaluateAsync(RedisCacheScripts.GetOrAcquireLease,
                    [dataKey, leaseKey], [owner, leaseMilliseconds]), token))!;
                var attempt = (LeaseAttempt)(int)reply[0];
                waitingForFill = attempt == LeaseAttempt.Busy;
                if (attempt == LeaseAttempt.Hit)
                {
                    if (missed)
                    {
                        WaitDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
                    }
                    return await ReadCachedOrBypassAsync((RedisValue)reply[1]);
                }

                if (!missed)
                {
                    Misses.Add(1);
                    missed = true;
                }

                if (attempt == LeaseAttempt.Acquired)
                {
                    var published = false;
                    try
                    {
                        WaitDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
                        var value = await FillAsync();
                        if (lifetime(value) is not { } expiration || expiration <= TimeSpan.Zero)
                        {
                            return value;
                        }

                        var payload = JsonSerializer.SerializeToUtf8Bytes(new CacheValue<TValue>(value));
                        PayloadSize.Record(payload.Length);

                        // Large results are returned without storing them; the lease is still released. The value is read: publishing
                        // it is bounded by the caller and by Redis's own timeout, not by the wait (M12).
                        if (payload.Length <= maximumPayloadBytes)
                        {
                            published = (long)await CommandAsync(database.ScriptEvaluateAsync(RedisCacheScripts.Publish,
                                [dataKey, leaseKey], [owner, payload, (long)Math.Ceiling(expiration.TotalMilliseconds)]), cancellationToken) == 1;
                        }

                        return value;
                    }
                    finally
                    {
                        // M12: a fill the wait cut keeps its lease until it expires: nobody repeats right away a read that took that long.
                        if (!published && !(filling && timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested))
                        {
                            await ReleaseFillLeaseAsync(database, leaseKey, owner);
                        }
                    }
                }

                var jitter = retryMilliseconds / 5;
                var delay = TimeSpan.FromMilliseconds(retryMilliseconds + Random.Shared.Next(-jitter, jitter + 1));
                await Task.Delay(delay, timeProvider, token);
                retryMilliseconds = Math.Min(retryMilliseconds * 2, settings.RetryMilliseconds * 4);
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // M12: the wait ran out with a fill in progress, another caller's or this one's, which it cut after the source may
            // have been called. Redis answered: it is not an outage.
            if (timeout.IsCancellationRequested && (waitingForFill || filling)) throw new FillWaitTimeoutException(exception);
            // The source cancelled its own read: its failure, not Redis's.
            if (filling) throw;
            throw NotAnswered(exception);
        }

        // M12: the owner renews its lease while its factory runs, so a source slower than the lease is not read again by another
        // caller. If the owner dies, its lease expires a lease after its last renewal and another caller takes it over.
        async Task<TValue> FillAsync()
        {
            using var renewal = CancellationTokenSource.CreateLinkedTokenSource(token);
            var renewing = RenewFillLeaseAsync(database, leaseKey, owner, leaseMilliseconds, renewal.Token);
            try
            {
                filling = true;
                var value = await ReadInOwnScopeAsync(state, read, token);
                filling = false;
                return value;
            }
            finally
            {
                await renewal.CancelAsync();
                await renewing;
            }
        }

        async Task<TValue> ReadCachedOrBypassAsync(RedisValue cached)
        {
            var stored = Deserialize<TValue>(cached, maximumPayloadBytes);
            if (stored is not null)
            {
                Hits.Add(1);
                return stored.Value;
            }

            if (!missed)
            {
                Misses.Add(1);
            }
            WarnAboutInvalidPayload();
            // An older revision may still be able to read this entry.
            filling = true;
            return await ReadInOwnScopeAsync(state, read, token);
        }
    }

    // A lease that is no longer this owner's (an invalidation removed it) is not renewed: that fill can no longer publish. A renewal
    // that fails leaves the lease to expire on its own.
    private async Task RenewFillLeaseAsync(IDatabase database, RedisKey leaseKey, string owner, long leaseMilliseconds,
        CancellationToken cancellationToken)
    {
        var period = TimeSpan.FromMilliseconds(Math.Max(1, leaseMilliseconds / 3));
        try
        {
            // A fast fill ends before the first renewal: it costs no Redis command.
            do
            {
                await Task.Delay(period, timeProvider, cancellationToken);
            }
            while ((long)await CommandAsync(database.ScriptEvaluateAsync(RedisCacheScripts.RenewExclusiveLease,
                [leaseKey], [owner, leaseMilliseconds]), cancellationToken) == 1);
        }
        catch (Exception exception) when (exception is OperationCanceledException or RedisException or TimeoutException)
        {
        }
    }

    private async Task ReleaseFillLeaseAsync(IDatabase database, RedisKey leaseKey, string owner)
    {
        // Cleanup is independent of request cancellation and bounded by Redis's command timeout.
        try
        {
            await CommandAsync(database.ScriptEvaluateAsync(RedisCacheScripts.Release, [leaseKey], [owner]), CancellationToken.None);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or OperationCanceledException)
        {
            LeaseReleaseFailed(logger);
        }
    }

    public async Task RemoveAsync(RedisCacheKey key, CancellationToken cancellationToken)
    {
        key.ValidateDataKey();
        var settings = options.Value;
        try
        {
            await CommandAsync(connection.GetDatabase().ScriptEvaluateAsync(RedisCacheScripts.Invalidate,
                [key.DataKey(settings.KeyPrefix), key.LeaseKey(settings.KeyPrefix)]), cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotAnswered(exception);
        }
    }

    /// <summary>
    /// A command of the client, bounded by <paramref name="cancellationToken"/>. When the client drops a hung socket ("Dead
    /// socket detected"), the command it was waiting for can fail with the exception of its pipe ("Reading is not allowed
    /// after reader was completed", an <see cref="InvalidOperationException"/>) instead of a
    /// <see cref="RedisConnectionException"/>. Redis did not answer it either, so it becomes one.
    /// </summary>
    private static async Task<T> CommandAsync<T>(Task<T> command, CancellationToken cancellationToken)
    {
        try
        {
            return await command.WaitAsync(cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            throw new RedisConnectionException(
                ConnectionFailureType.SocketClosed, "The Redis connection was dropped while the command was waiting.", exception);
        }
    }

    private static TimeoutException NotAnswered(OperationCanceledException exception) =>
        new("Timed out waiting for the Redis cache operation.", exception);

    /// <summary>
    /// The wait budget ran out with a fill in progress: another caller's, or this caller's own factory, which the budget cut
    /// after it may have called its source. Redis answered, so it is not an outage (M12): a reader of an external provider
    /// catches it before <see cref="IsUnavailable"/> and returns what its factory read, or unavailable, without calling the
    /// provider again; a reader of the database may read the database.
    /// </summary>
    internal sealed class FillWaitTimeoutException(OperationCanceledException innerException)
        : TimeoutException("Timed out waiting for a Redis cache fill.", innerException)
    {
    }

    private async Task<TValue> ReadInOwnScopeAsync<TReader, TState, TValue>(TState state,
        Func<TReader, TState, CancellationToken, Task<TValue>> read, CancellationToken token)
        where TReader : notnull
    {
        using var factoryContext = CacheFactoryScope.Enter();
        await using var scope = scopes.CreateAsyncScope();
        var started = Stopwatch.GetTimestamp();
        try
        {
            var value = await read(scope.ServiceProvider.GetRequiredService<TReader>(), state, token);
            token.ThrowIfCancellationRequested();
            return value;
        }
        finally
        {
            FactoryDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }

    private static CacheValue<TValue>? Deserialize<TValue>(RedisValue cached, int maximumPayloadBytes)
    {
        byte[] payload = (byte[])cached!;
        if (payload.Length > maximumPayloadBytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CacheValue<TValue>>(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void WarnAboutInvalidPayload()
    {
        var now = Stopwatch.GetTimestamp();
        var previous = Interlocked.Read(ref lastInvalidPayloadWarning);
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= InvalidPayloadWarningWindow)
            && Interlocked.CompareExchange(ref lastInvalidPayloadWarning, now, previous) == previous)
        {
            InvalidPayloadBypassed(logger);
        }
    }

    // Wrapping the value distinguishes a cached null from a cache miss.
    private sealed record CacheValue<TValue>([property: JsonRequired] TValue Value);

    private enum LeaseAttempt
    {
        Busy = 0,
        Hit = 1,
        Acquired = 2,
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cache lease could not be released; it will expire automatically.")]
    private static partial void LeaseReleaseFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "An incompatible cache value was bypassed and read from its source.")]
    private static partial void InvalidPayloadBypassed(ILogger logger);
}
