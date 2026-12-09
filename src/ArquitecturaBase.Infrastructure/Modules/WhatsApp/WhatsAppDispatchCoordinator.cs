using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>All senders share a Redis recipient lease and keep an in-process turn and cooldown for Solo during an outage.</summary>
internal sealed partial class WhatsAppDispatchCoordinator(RedisCache cache, TimeProvider timeProvider,
    IOptions<LoginCodeHashOptions> options, ILogger<WhatsAppDispatchCoordinator> logger)
    : IWhatsAppDispatchCoordinator
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FallbackWarningWindow = TimeSpan.FromMinutes(1);
    private const int MaxTrackedRecipients = 4_096;
    private readonly byte[] dispatchKey = DeriveDispatchKey(options.Value.HashKey);
    private readonly Lock turnsLock = new();
    private readonly Dictionary<RedisCacheKey, LocalTurn> localTurns = [];
    private long lastFallbackWarning = long.MinValue;

    public async Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken)
    {
        var key = RecipientKey(recipient);
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (await TryAcquireAsync(key, cancellationToken) is { } lease)
            {
                return lease;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), timeProvider, cancellationToken);
        }

        throw new TimeoutException("The recipient dispatch lease could not be acquired.");
    }

    public Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
        TryAcquireAsync(RecipientKey(recipient), cancellationToken);

    private async Task<IWhatsAppDispatchLease?> TryAcquireAsync(RedisCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var local = ReserveLocalTurn(key);
        if (local is null) return null;

        Lease? lease = null;
        try
        {
            var owner = Guid.NewGuid().ToString("N");
            var started = timeProvider.GetTimestamp();
            // H8: an API stop must not abandon a Redis SET that may already have granted the turn.
            if (await cache.TryAcquireExclusiveLeaseAsync(key, owner, LeaseDuration, CancellationToken.None))
            {
                lease = new Lease(this, cache, key, local, owner, timeProvider, started);
            }
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            WarnAboutLocalFallback();
            lease = new Lease(this, cache, key, local, null, timeProvider);
        }
        finally
        {
            if (lease is null) ReleaseLocalTurn(key, local, cooldown: false);
        }

        return lease;
    }

    private LocalTurn? ReserveLocalTurn(RedisCacheKey key)
    {
        lock (turnsLock)
        {
            if (localTurns.TryGetValue(key, out var current))
            {
                if (!CooldownExpired(current)) return null;
                localTurns.Remove(key);
            }

            if (localTurns.Count >= MaxTrackedRecipients)
            {
                foreach (var expired in localTurns.Where(entry => CooldownExpired(entry.Value)).Select(entry => entry.Key).ToArray())
                {
                    localTurns.Remove(expired);
                }
                if (localTurns.Count >= MaxTrackedRecipients) return null;
            }

            var turn = new LocalTurn();
            localTurns.Add(key, turn);
            return turn;
        }
    }

    private bool CooldownExpired(LocalTurn turn) => turn.ReleasedAt is { } releasedAt
        && timeProvider.GetElapsedTime(releasedAt) >= WhatsAppDispatchPacing.RecipientWait;

    private void ReleaseLocalTurn(RedisCacheKey key, LocalTurn turn, bool cooldown)
    {
        lock (turnsLock)
        {
            if (!localTurns.TryGetValue(key, out var current) || !ReferenceEquals(current, turn)) return;
            if (cooldown) turn.ReleasedAt = timeProvider.GetTimestamp();
            else localTurns.Remove(key);
        }
    }

    private void WarnAboutLocalFallback()
    {
        var now = timeProvider.GetTimestamp();
        var previous = Interlocked.Read(ref lastFallbackWarning);
        if ((previous == long.MinValue || timeProvider.GetElapsedTime(previous, now) >= FallbackWarningWindow)
            && Interlocked.CompareExchange(ref lastFallbackWarning, now, previous) == previous)
        {
            LogLocalFallback(logger);
        }
    }

    private RedisCacheKey RecipientKey(PhoneNumber recipient)
    {
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(dispatchKey, Encoding.UTF8.GetBytes(recipient.Value)));
        return new RedisCacheKey("whatsapp:dispatch:" + hash);
    }

    private static byte[] DeriveDispatchKey(string hashKey)
    {
        var key = Convert.FromBase64String(hashKey);
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, info: "whatsapp-dispatch-key-v1"u8.ToArray()); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private sealed class LocalTurn
    {
        public long? ReleasedAt { get; set; }
    }

    private sealed class Lease : IWhatsAppDispatchLease
    {
        private static readonly TimeSpan RenewalInterval = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RenewalRetry = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan RenewalMargin = TimeSpan.FromSeconds(12);

        private readonly WhatsAppDispatchCoordinator coordinator;
        private readonly RedisCache cache;
        private readonly RedisCacheKey key;
        private readonly LocalTurn local;
        private readonly string? owner;
        private readonly TimeProvider timeProvider;
        private readonly CancellationTokenSource stop = new();
        private readonly CancellationTokenSource lost = new();
        private readonly Task renewal;
        private bool providerInvoked;

        public Lease(WhatsAppDispatchCoordinator coordinator, RedisCache cache, RedisCacheKey key, LocalTurn local, string? owner,
            TimeProvider timeProvider, long confirmedAt = default)
        {
            this.coordinator = coordinator;
            this.cache = cache;
            this.key = key;
            this.local = local;
            this.owner = owner;
            this.timeProvider = timeProvider;
            renewal = owner is null ? Task.CompletedTask : RenewAsync(owner, confirmedAt);
        }

        public CancellationToken LostOwnership => lost.Token;

        public void MarkProviderInvoked() => providerInvoked = true;

        private async Task RenewAsync(string remoteOwner, long confirmedAt)
        {
            var delay = RenewalInterval;
            try
            {
                while (true)
                {
                    await Task.Delay(delay, timeProvider, stop.Token);
                    var budget = RenewalBudget(confirmedAt);
                    if (budget <= TimeSpan.Zero) break;

                    var started = timeProvider.GetTimestamp();
                    using var deadline = new CancellationTokenSource(budget, timeProvider);
                    using var renewing = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, deadline.Token);
                    try
                    {
                        if (!await cache.RenewExclusiveLeaseAsync(key, remoteOwner, LeaseDuration, renewing.Token)) break;

                        confirmedAt = started;
                        delay = RenewalInterval;
                    }
                    catch (OperationCanceledException) when (deadline.IsCancellationRequested && !stop.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception exception) when (RedisCache.IsUnavailable(exception))
                    {
                        budget = RenewalBudget(confirmedAt);
                        if (budget <= TimeSpan.Zero) break;

                        delay = budget < RenewalRetry ? budget : RenewalRetry;
                    }
                }

                await lost.CancelAsync();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception)
            {
                await lost.CancelAsync();
            }
        }

        private TimeSpan RenewalBudget(long confirmedAt) => LeaseDuration - RenewalMargin - timeProvider.GetElapsedTime(confirmedAt);

        public async ValueTask DisposeAsync()
        {
            try
            {
                await stop.CancelAsync();
                await renewal;
                if (owner is not null)
                {
                    try
                    {
                        var cooldown = providerInvoked ? WhatsAppDispatchPacing.RecipientWait : TimeSpan.Zero;
                        await cache.ReleaseExclusiveLeaseAsync(key, owner, cooldown, CancellationToken.None);
                    }
                    catch (Exception exception) when (RedisCache.IsUnavailable(exception))
                    {
                        // The remote lease keeps its expiry while the local turn is released below.
                        coordinator.WarnAboutLocalFallback();
                    }
                }
            }
            finally
            {
                coordinator.ReleaseLocalTurn(key, local, cooldown: providerInvoked);
                stop.Dispose();
                lost.Dispose();
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond; WhatsApp dispatch is coordinating recipient turns locally.")]
    private static partial void LogLocalFallback(ILogger logger);
}
