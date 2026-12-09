using System.Net;
using System.Net.Sockets;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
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

    private static async Task AssertBusyAsync(WhatsAppDispatchCoordinator coordinator, DispatchClock clock, PhoneNumber recipient)
    {
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var retry = clock.ObserveRetry();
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
        private TaskCompletionSource? retry;

        public Task ObserveRetry()
        {
            var observation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref retry, observation);
            return observation.Task;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime > TimeSpan.Zero && dueTime <= TimeSpan.FromMilliseconds(250))
            {
                Volatile.Read(ref retry)?.TrySetResult();
            }
            return timer;
        }
    }
}
