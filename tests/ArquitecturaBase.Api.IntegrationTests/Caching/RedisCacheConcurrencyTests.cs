using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Caching;

namespace ArquitecturaBase.Api.IntegrationTests.Caching;

[Collection(ApiTestGroup.Name)]
public sealed class RedisCacheConcurrencyTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_misses_across_hosts_execute_one_factory()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefix = RedisCacheTests.NewPrefix();
        async Task<string?> Read(CancellationToken ct)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
            return "shared";
        }
        await using var first = await HostAsync(prefix, Read);
        await using var second = await HostAsync(prefix, Read);
        var requests = Enumerable.Range(0, 32).Select(index => RedisCacheTests.ReadAsync(index % 2 == 0 ? first : second)).ToArray();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.All(await Task.WhenAll(requests), result => Assert.Equal("shared", result));
        Assert.Equal(1, first.Probe.Calls + second.Probe.Calls);
    }

    [Fact]
    public async Task An_invalidated_factory_cannot_republish_an_old_value()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefix = RedisCacheTests.NewPrefix();
        await using var first = await HostAsync(prefix, async ct =>
        {
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return "old";
        });
        await using var second = await HostAsync(prefix, _ => Task.FromResult<string?>("new"));
        var oldRequest = RedisCacheTests.ReadAsync(first);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await second.Cache.RemoveAsync(RedisCacheTests.Key, Ct);
            Assert.Equal("new", await RedisCacheTests.ReadAsync(second));
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.Equal("old", await oldRequest);
        Assert.Equal("new", await RedisCacheTests.ReadAsync(first));
    }

    [Fact]
    public async Task An_expired_owner_cannot_publish_or_release_its_successors_lease()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefix = RedisCacheTests.NewPrefix();
        await using var first = await HostAsync(prefix, async ct =>
        {
            firstStarted.SetResult();
            await firstRelease.Task.WaitAsync(ct);
            return "old";
        });
        await using var second = await HostAsync(prefix, async ct =>
        {
            secondStarted.SetResult();
            await secondRelease.Task.WaitAsync(ct);
            return "new";
        });
        var oldRequest = RedisCacheTests.ReadAsync(first);
        Task<string?>? newRequest = null;
        try
        {
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            var database = first.Connection.GetDatabase();
            await database.KeyExpireAsync(RedisCacheTests.Key.LeaseKey(prefix), TimeSpan.Zero);
            newRequest = RedisCacheTests.ReadAsync(second);
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            var newOwner = await database.StringGetAsync(RedisCacheTests.Key.LeaseKey(prefix));
            firstRelease.TrySetResult();
            Assert.Equal("old", await oldRequest);
            Assert.Equal(newOwner, await database.StringGetAsync(RedisCacheTests.Key.LeaseKey(prefix)));
            Assert.False(await database.KeyExistsAsync(RedisCacheTests.Key.DataKey(prefix)));
        }
        finally
        {
            firstRelease.TrySetResult();
            secondRelease.TrySetResult();
        }
        Assert.NotNull(newRequest);
        Assert.Equal("new", await newRequest);
        Assert.Equal("new", await RedisCacheTests.ReadAsync(first));
    }

    [Fact]
    public async Task Cancelling_a_fill_disposes_its_scope_and_releases_its_lease()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefix = RedisCacheTests.NewPrefix();
        await using var first = await HostAsync(prefix, async ct =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return "unreachable";
        });
        await using var second = await HostAsync(prefix, _ => Task.FromResult<string?>("new"));
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var request = RedisCacheTests.ReadAsync(first, cancelled.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True(Assert.Single(first.Probe.Readers).Disposed);
        Assert.False(await first.Connection.GetDatabase().KeyExistsAsync(RedisCacheTests.Key.LeaseKey(prefix)));
        Assert.Equal("new", await RedisCacheTests.ReadAsync(second));
    }

    [Fact]
    public async Task Waiting_for_a_dead_owner_has_a_finite_timeout()
    {
        var prefix = RedisCacheTests.NewPrefix();
        await using var host = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix,
            _ => Task.FromResult<string?>("unreachable"), Ct, waitSeconds: 1);
        await host.Connection.GetDatabase().StringSetAsync(RedisCacheTests.Key.LeaseKey(prefix), "dead-owner", TimeSpan.FromSeconds(60));
        await Assert.ThrowsAsync<RedisCache.FillWaitTimeoutException>(() => RedisCacheTests.ReadAsync(host));
        Assert.Equal(0, host.Probe.Calls);
    }

    // M12: the wait cut this caller's own fill after the source may have been called. Redis answered: it is a fill wait timeout,
    // not Redis down, and the lease stays until it expires, so nobody repeats right away a read that took that long.
    [Fact]
    public async Task A_fill_its_wait_cuts_is_a_fill_wait_timeout_and_keeps_its_lease_until_it_expires()
    {
        var prefix = RedisCacheTests.NewPrefix();
        await using var host = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix, async ct =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return "unreachable";
        }, Ct, waitSeconds: 1);

        await Assert.ThrowsAsync<RedisCache.FillWaitTimeoutException>(() => RedisCacheTests.ReadAsync(host));
        Assert.Equal(1, host.Probe.Calls);
        Assert.True(await host.Connection.GetDatabase().KeyExistsAsync(RedisCacheTests.Key.LeaseKey(prefix)));
    }

    // M12: a source that gives up its own read fails on its own; the cache does not turn it into Redis not answering.
    [Fact]
    public async Task A_source_that_cancels_its_own_read_is_not_reported_as_Redis_not_answering()
    {
        var prefix = RedisCacheTests.NewPrefix();
        await using var host = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix,
            _ => Task.FromException<string?>(new OperationCanceledException("The source gave up its own read.")), Ct);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => RedisCacheTests.ReadAsync(host));

        Assert.IsType<OperationCanceledException>(failure);
        Assert.False(RedisCache.IsUnavailable(failure));
    }

    // M12: the owner renews its lease while its factory runs. A fill slower than the lease keeps it, and the other host reads its
    // value instead of reading the source again.
    [Fact]
    public async Task A_fill_slower_than_its_lease_keeps_it_and_the_other_host_reads_its_value()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefix = RedisCacheTests.NewPrefix();
        await using var slow = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix, async ct =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(2.5), ct);
            return "slow";
        }, Ct, waitSeconds: 10, leaseSeconds: 1);
        await using var other = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix,
            _ => Task.FromResult<string?>("again"), Ct, waitSeconds: 10, leaseSeconds: 1);

        var first = RedisCacheTests.ReadAsync(slow);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var second = RedisCacheTests.ReadAsync(other);

        Assert.Equal("slow", await first);
        Assert.Equal("slow", await second);
        Assert.Equal((1, 0), (slow.Probe.Calls, other.Probe.Calls));
    }

    // A dead owner renews nothing: its lease expires and the next caller takes it over.
    [Fact]
    public async Task A_dead_owners_lease_is_taken_over_when_it_expires()
    {
        var prefix = RedisCacheTests.NewPrefix();
        await using var host = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix,
            _ => Task.FromResult<string?>("filled"), Ct, waitSeconds: 2, leaseSeconds: 1);
        await host.Connection.GetDatabase().StringSetAsync(RedisCacheTests.Key.LeaseKey(prefix), "dead-owner",
            TimeSpan.FromMilliseconds(400));

        Assert.Equal("filled", await RedisCacheTests.ReadAsync(host));
        Assert.Equal(1, host.Probe.Calls);
    }

    private Task<CacheTestHost> HostAsync(string prefix, Func<CancellationToken, Task<string?>> read) =>
        CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix, read, Ct);
}
