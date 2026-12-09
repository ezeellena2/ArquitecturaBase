using System.Net;
using System.Net.Sockets;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppDispatchCoordinatorTests(ApiFactory factory)
{
    private static readonly PhoneNumber Ana = PhoneNumber.Create("+5493515550101").Value;
    private static readonly PhoneNumber Beto = PhoneNumber.Create("+5493515550202").Value;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_redis_turn_blocks_local_fallback_for_its_recipient_during_an_outage()
    {
        await using var redis = RedisWithStablePort();
        await redis.StartAsync(Ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"dispatch-tests:{Guid.CreateVersion7():N}"));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        await using var remoteTurn = await coordinator.AcquireAsync(Ana, Ct);

        await redis.StopAsync(Ct);
        try
        {
            await using var otherRecipientTurn = await coordinator.AcquireAsync(Beto, Ct);
            await AssertBusyAsync(coordinator, clock, Ana);
            Assert.False(remoteTurn.LostOwnership.IsCancellationRequested);
        }
        finally
        {
            await redis.StartAsync(Ct);
            await WaitForRedisAsync(connection);
        }
    }

    [Fact]
    public async Task Recovery_keeps_an_active_local_turn_until_its_holder_releases_it()
    {
        await using var redis = RedisWithStablePort();
        await redis.StartAsync(Ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"dispatch-tests:{Guid.CreateVersion7():N}"));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        await connection.GetDatabase().PingAsync();
        await redis.StopAsync(Ct);

        await using (var localTurn = await coordinator.AcquireAsync(Ana, Ct))
        {
            localTurn.MarkProviderInvoked();
            await redis.StartAsync(Ct);
            await WaitForRedisAsync(connection);
            await AssertBusyAsync(coordinator, clock, Ana);
            Assert.False(localTurn.LostOwnership.IsCancellationRequested);
        }

        await AssertBusyAsync(coordinator, clock, Ana);
        clock.Advance(TimeSpan.FromSeconds(6));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await using var recovered = await coordinator.AcquireAsync(Ana, timeout.Token);
        Assert.False(recovered.LostOwnership.IsCancellationRequested);
    }

    [Fact]
    public async Task Releasing_a_redis_turn_during_an_outage_finishes_and_preserves_the_local_cooldown()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        var logCategory = typeof(WhatsAppDispatchCoordinator).FullName;
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"dispatch-tests:{Guid.CreateVersion7():N}")
            .UseSetting("Logging:LogLevel:" + logCategory, "Warning")
            .ConfigureTestServices(services => services.AddLogging(logging => logging.AddFakeLogging())));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);

        await using (var remoteTurn = await coordinator.AcquireAsync(Ana, Ct))
        {
            remoteTurn.MarkProviderInvoked();
            await redis.StopAsync(Ct);
        }

        var logs = host.Services.GetFakeLogCollector();
        var warning = Assert.Single(logs.GetSnapshot(), log => log.Category == logCategory && log.Level == LogLevel.Warning);
        Assert.DoesNotContain(Ana.Value, warning.Message, StringComparison.Ordinal);

        await AssertBusyAsync(coordinator, clock, Ana);
        clock.Advance(TimeSpan.FromSeconds(6));
        await using var localTurn = await coordinator.AcquireAsync(Ana, Ct);
        Assert.False(localTurn.LostOwnership.IsCancellationRequested);
        Assert.Single(logs.GetSnapshot(), log => log.Category == logCategory && log.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_transient_redis_failure_during_renewal_does_not_abort_an_in_flight_send()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        var prefix = $"dispatch-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", prefix));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        await using var turn = await coordinator.AcquireAsync(Ana, Ct);
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observation = turn.LostOwnership.Register(() => lost.TrySetResult());
        turn.MarkProviderInvoked();
        var simulatedSend = Task.Delay(TimeSpan.FromSeconds(16), clock, turn.LostOwnership);

        clock.Advance(TimeSpan.FromSeconds(8));
        var retry = clock.ObserveDelay(TimeSpan.FromSeconds(3));
        await redis.PauseAsync(Ct);
        try
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Same(retry, await Task.WhenAny(retry, lost.Task).WaitAsync(TimeSpan.FromSeconds(8), Ct));
            Assert.False(turn.LostOwnership.IsCancellationRequested);
        }
        finally
        {
            await redis.UnpauseAsync(Ct);
        }

        await WaitForRedisAsync(connection);
        var normalRenewal = clock.ObserveDelay(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(5));
        await normalRenewal.WaitAsync(TimeSpan.FromSeconds(8), Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        await simulatedSend.WaitAsync(TimeSpan.FromSeconds(2), Ct);
        Assert.False(turn.LostOwnership.IsCancellationRequested);
    }

    [Fact]
    public async Task A_renewal_outage_cancels_ownership_only_after_entering_the_last_twelve_seconds()
    {
        await using var redis = RedisWithStablePort();
        await redis.StartAsync(Ct);
        var prefix = $"dispatch-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", prefix));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        await using var turn = await coordinator.AcquireAsync(Ana, Ct);
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observation = turn.LostOwnership.Register(() => lost.TrySetResult());

        await redis.StopAsync(Ct);
        try
        {
            var retry = clock.ObserveDelay(TimeSpan.FromSeconds(3));
            clock.Advance(TimeSpan.FromSeconds(10));
            Assert.Same(retry, await Task.WhenAny(retry, lost.Task).WaitAsync(TimeSpan.FromSeconds(8), Ct));

            var margin = clock.ObserveDelay(TimeSpan.FromSeconds(1));
            clock.Advance(TimeSpan.FromSeconds(37));
            Assert.Same(margin, await Task.WhenAny(margin, lost.Task).WaitAsync(TimeSpan.FromSeconds(8), Ct));
            Assert.False(turn.LostOwnership.IsCancellationRequested);

            clock.Advance(TimeSpan.FromSeconds(1));
            await lost.Task.WaitAsync(TimeSpan.FromSeconds(8), Ct);
        }
        finally
        {
            await redis.StartAsync(Ct);
            await WaitForRedisAsync(connection);
        }
    }

    [Fact]
    public async Task A_turn_missing_from_healthy_redis_cancels_ownership_at_the_next_renewal()
    {
        var prefix = $"dispatch-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var clock = new DispatchClock();
        var coordinator = ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(host.Services, clock);
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        await using var turn = await coordinator.AcquireAsync(Ana, Ct);
        var key = await ReadTurnKeyAsync(connection, prefix);
        Assert.True(await connection.GetDatabase().KeyDeleteAsync(key));
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observation = turn.LostOwnership.Register(() => lost.TrySetResult());

        clock.Advance(TimeSpan.FromSeconds(10));

        await lost.Task.WaitAsync(TimeSpan.FromSeconds(8), Ct);
    }

    [Fact]
    public async Task Releasing_a_turn_before_invoking_the_provider_leaves_no_cooldown_in_redis()
    {
        var prefix = $"dispatch-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var coordinator = host.Services.GetRequiredService<IWhatsAppDispatchCoordinator>();
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();

        RedisKey key;
        await using (await coordinator.AcquireAsync(Ana, Ct))
        {
            key = await ReadTurnKeyAsync(connection, prefix);
        }

        Assert.False(await connection.GetDatabase().KeyExistsAsync(key));

        await using (var invoked = await coordinator.AcquireAsync(Ana, Ct))
        {
            invoked.MarkProviderInvoked();
        }
        Assert.Equal("cooldown", (string?)await connection.GetDatabase().StringGetAsync(key));
    }

    private static async Task<RedisKey> ReadTurnKeyAsync(IConnectionMultiplexer connection, string prefix)
    {
        var server = connection.GetServer(connection.GetEndPoints().Single());
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(connection.GetDatabase().Database, $"{prefix}:v1:{{whatsapp:dispatch:*}}:lease")
            .WithCancellation(Ct))
        {
            keys.Add(key);
        }
        return Assert.Single(keys);
    }

    private static async Task AssertBusyAsync(WhatsAppDispatchCoordinator coordinator, DispatchClock clock, PhoneNumber recipient)
    {
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var retry = clock.ObserveDelay(TimeSpan.FromMilliseconds(250));
        var attempted = coordinator.AcquireAsync(recipient, cancelled.Token);
        try
        {
            if (await Task.WhenAny(attempted, retry).WaitAsync(TimeSpan.FromSeconds(8), Ct) == attempted)
            {
                await using var unexpected = await attempted;
                Assert.Fail("A second turn was granted while that recipient still had a turn.");
            }
        }
        finally
        {
            await cancelled.CancelAsync();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempted);
    }

    private static RedisContainer RedisWithStablePort()
    {
        using var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        return new RedisBuilder("redis:8.6").WithPortBinding(port, 6379).Build();
    }

    private static async Task WaitForRedisAsync(IConnectionMultiplexer connection)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            try
            {
                await connection.GetDatabase().PingAsync().WaitAsync(timeout.Token);
                return;
            }
            catch (Exception exception) when (RedisCache.IsUnavailable(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            }
        }
    }

    private sealed class DispatchClock : FakeTimeProvider
    {
        private TimerObservation? current;

        public Task ObserveDelay(TimeSpan delay)
        {
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref current, new TimerObservation(delay, signal));
            return signal.Task;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            var observation = Volatile.Read(ref current);
            if (observation is not null && observation.Delay == dueTime)
            {
                observation.Signal.TrySetResult();
            }
            return timer;
        }

        private sealed record TimerObservation(TimeSpan Delay, TaskCompletionSource Signal);
    }
}
