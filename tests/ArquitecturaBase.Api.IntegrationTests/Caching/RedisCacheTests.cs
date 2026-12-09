using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Caching;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis.Profiling;

namespace ArquitecturaBase.Api.IntegrationTests.Caching;

[Collection(ApiTestGroup.Name)]
public sealed class RedisCacheTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static readonly RedisCacheKey Key = new("tests:value:v1");

    [Fact]
    public void Redis_is_registered_as_the_only_application_data_cache()
    {
        var infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");
        var redisCache = infrastructure.GetType("ArquitecturaBase.Infrastructure.Caching.RedisCache");

        Assert.NotNull(redisCache);
        Assert.NotNull(factory.Services.GetService(redisCache));
        Assert.DoesNotContain(infrastructure.GetReferencedAssemblies(),
            reference => reference.Name == "Microsoft.Extensions.Caching.Hybrid");
    }

    [Fact]
    public async Task Two_independent_hosts_share_values_and_invalidation()
    {
        var prefix = NewPrefix();
        var current = "first";
        await using var first = await HostAsync(prefix, _ => Task.FromResult<string?>(current));
        await using var second = await HostAsync(prefix, _ => Task.FromResult<string?>(current));
        Assert.NotSame(first.Connection, second.Connection);

        Assert.Equal("first", await ReadAsync(first));
        current = "second";
        Assert.Equal("first", await ReadAsync(second));
        Assert.Equal(0, second.Probe.Calls);

        await second.Cache.RemoveAsync(Key, Ct);
        Assert.Equal("second", await ReadAsync(first));
        Assert.Equal("second", await ReadAsync(second));
        Assert.Equal(2, first.Probe.Calls);
        Assert.Equal(0, second.Probe.Calls);
    }

    [Fact]
    public async Task A_successful_miss_uses_only_two_redis_commands()
    {
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("value"));
        Assert.Equal("value", await ReadAsync(host));

        var profile = new ProfilingSession();
        host.Connection.RegisterProfiler(() => profile);
        Assert.Equal("value", await ReadAsync(host, key: new RedisCacheKey("tests:second-value:v1")));

        var commands = profile.FinishProfiling().Select(command => command.Command.ToString())
            .Where(command => command is "EVAL" or "EVALSHA" or "GET" or "SET");
        Assert.Collection(commands, AssertScript, AssertScript);
        Assert.Equal(2, host.Probe.Calls);

        static void AssertScript(string command) => Assert.Contains(command, new[] { "EVAL", "EVALSHA" });
    }

    [Fact]
    public async Task Null_values_are_cached_and_prefixes_are_isolated()
    {
        await using var first = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>(null));
        await using var second = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("other"));
        Assert.Null(await ReadAsync(first));
        Assert.Null(await ReadAsync(first));
        Assert.Equal(1, first.Probe.Calls);
        Assert.Equal("other", await ReadAsync(second));
    }

    [Theory]
    [InlineData("tests:unversioned")]
    [InlineData("tests:v1:version_is_not_the_suffix")]
    public async Task Data_keys_require_a_contract_version_suffix(string value)
    {
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("value"));
        var unversioned = new RedisCacheKey(value);

        await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(host, key: unversioned));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Cache.RemoveAsync(unversioned, Ct));
        Assert.Equal(0, host.Probe.Calls);
    }

    [Fact]
    public async Task An_incompatible_payload_is_bypassed_and_stays_readable_from_its_original_revision()
    {
        var prefix = NewPrefix();
        await using var oldRevision = await HostAsync(prefix, _ => Task.FromResult<string?>(null));
        await using var currentRevision = await HostAsync(prefix, _ => Task.FromResult<string?>("current"));

        Assert.Equal(42, await ReadNumberAsync(oldRevision, 42));
        Assert.Equal("current", await ReadAsync(currentRevision));
        Assert.Equal(1, currentRevision.Probe.Calls);
        Assert.Equal(42, await ReadNumberAsync(oldRevision, 7));
    }

    [Theory]
    [InlineData("{\"Value\":\"truncated")]
    [InlineData("{}")]
    public async Task A_truncated_or_incomplete_payload_is_bypassed_without_replacing_it(string payload)
    {
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("current"));
        var database = host.Connection.GetDatabase();
        var key = Key.DataKey(host.Prefix);
        Assert.True(await database.StringSetAsync(key, payload, TimeSpan.FromMinutes(1)));

        Assert.Equal("current", await ReadAsync(host));
        Assert.Equal(1, host.Probe.Calls);
        Assert.Equal(payload, (string?)await database.StringGetAsync(key));
    }

    [Fact]
    public async Task An_existing_payload_above_the_default_64_KiB_limit_is_bypassed_without_replacing_it()
    {
        var prefix = NewPrefix();
        var large = new string('x', 65_537);
        var oldValue = large;
        await using var oldRevision = await CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix,
            _ => Task.FromResult<string?>(oldValue), Ct, maximumPayloadBytes: 262_144);
        await using var currentRevision = await HostAsync(prefix, _ => Task.FromResult<string?>("current"));

        Assert.Equal(large, await ReadAsync(oldRevision));
        oldValue = "changed";
        Assert.Equal("current", await ReadAsync(currentRevision));
        Assert.Equal(1, currentRevision.Probe.Calls);
        Assert.Equal(large, await ReadAsync(oldRevision));
        Assert.Equal(1, oldRevision.Probe.Calls);
    }

    [Fact]
    public async Task The_factory_uses_a_disposed_scope_distinct_from_the_callers_scope()
    {
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("value"));
        await using var caller = host.Services.CreateAsyncScope();
        var callerReader = caller.ServiceProvider.GetRequiredService<ControlledCacheReader>();

        Assert.Equal("value", await ReadAsync(host));

        Assert.False(callerReader.Disposed);
        var factoryReader = Assert.Single(host.Probe.Readers, reader => reader != callerReader);
        Assert.True(factoryReader.Disposed);
    }

    [Fact]
    public async Task The_factory_runs_with_invariant_culture_and_without_the_callers_request_context()
    {
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<AmbientCacheReader>()));
        await using var callerScope = api.Services.CreateAsyncScope();
        var services = callerScope.ServiceProvider;
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var accountId = Guid.CreateVersion7();
        var expiration = DateTimeOffset.FromUnixTimeSeconds(1_900_000_000);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", accountId.ToString("D")), new Claim("exp", expiration.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))],
                "cache-context-test")),
        };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers.UserAgent = "cache-context-test";
        var priorContext = accessor.HttpContext;
        var priorCulture = CultureInfo.CurrentCulture;
        var priorUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            accessor.HttpContext = context;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-AR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var callerReader = services.GetRequiredService<AmbientCacheReader>();
            var outside = new CacheAmbientState("es-AR", "en", accountId, true, expiration, "127.0.0.1", "cache-context-test");
            Assert.Equal(outside, callerReader.Read());

            var key = new RedisCacheKey($"{NewPrefix()}:ambient:v1");
            var inside = await services.GetRequiredService<RedisCache>()
                .GetOrCreateInOwnScopeAsync<AmbientCacheReader, int, CacheAmbientState>(key, 0,
                    static (reader, _, _) => Task.FromResult(reader.Read()), TimeSpan.FromSeconds(60), Ct);

            Assert.Equal(new CacheAmbientState("", "", null, false, null, null, null), inside);
            Assert.Equal(outside, callerReader.Read());
        }
        finally
        {
            accessor.HttpContext = priorContext;
            CultureInfo.CurrentCulture = priorCulture;
            CultureInfo.CurrentUICulture = priorUiCulture;
        }
    }

    [Fact]
    public async Task Values_expire_in_Redis_and_are_read_again()
    {
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>("value"));
        await ReadAsync(host);
        var database = host.Connection.GetDatabase();
        var ttl = await database.KeyTimeToLiveAsync(Key.DataKey(host.Prefix));
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value.TotalSeconds, 1, 60);

        await database.KeyExpireAsync(Key.DataKey(host.Prefix), TimeSpan.Zero);
        await ReadAsync(host);
        Assert.Equal(2, host.Probe.Calls);
    }

    [Fact]
    public async Task Oversized_results_are_returned_without_being_stored()
    {
        var large = new string('x', 200);
        await using var host = await CacheTestHost.CreateAsync(factory.RedisConnectionString, NewPrefix(),
            _ => Task.FromResult<string?>(large), Ct, maximumPayloadBytes: 100);
        Assert.Equal(large, await ReadAsync(host));
        Assert.Equal(large, await ReadAsync(host));
        Assert.Equal(2, host.Probe.Calls);
        Assert.False(await host.Connection.GetDatabase().KeyExistsAsync(Key.DataKey(host.Prefix)));
    }

    [Fact]
    public async Task A_single_read_can_raise_its_limit_up_to_256_KiB()
    {
        const int ceiling = 262_144;
        var large = new string('x', 65_537);
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>(large));

        Assert.Equal(large, await ReadAsync(host, maxBytes: ceiling));
        Assert.Equal(large, await ReadAsync(host, maxBytes: ceiling));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("maxBytes", () => ReadAsync(host, maxBytes: ceiling + 1));
        Assert.Equal(1, host.Probe.Calls);
    }

    [Fact]
    public async Task Results_the_caller_does_not_keep_are_returned_without_being_stored()
    {
        var answer = "failed";
        await using var host = await HostAsync(NewPrefix(), _ => Task.FromResult<string?>(answer));
        Assert.Equal("failed", await ReadKeepingAsync(host));
        Assert.Equal("failed", await ReadKeepingAsync(host));
        Assert.Equal(2, host.Probe.Calls);
        Assert.False(await host.Connection.GetDatabase().KeyExistsAsync(Key.DataKey(host.Prefix)));

        answer = "found";
        Assert.Equal("found", await ReadKeepingAsync(host));
        answer = "changed";
        Assert.Equal("found", await ReadKeepingAsync(host));
        Assert.Equal(3, host.Probe.Calls);
    }

    private static Task<string?> ReadKeepingAsync(CacheTestHost host) =>
        host.Cache.GetOrCreateInOwnScopeAsync<ControlledCacheReader, int, string?>(Key, 0,
            static (reader, _, ct) => reader.ReadAsync(ct), TimeSpan.FromSeconds(60), static value => value != "failed", Ct);

    private static Task<int> ReadNumberAsync(CacheTestHost host, int whenMissing) =>
        host.Cache.GetOrCreateInOwnScopeAsync<ControlledCacheReader, int, int>(Key, whenMissing,
            static (_, number, _) => Task.FromResult(number), TimeSpan.FromSeconds(60), Ct);

    internal Task<CacheTestHost> HostAsync(string prefix, Func<CancellationToken, Task<string?>> read) =>
        CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix, read, Ct);

    internal static string NewPrefix() => "cache-tests:" + Guid.NewGuid().ToString("N", System.Globalization.CultureInfo.InvariantCulture);

    internal static Task<string?> ReadAsync(CacheTestHost host, CancellationToken? cancellationToken = null,
        RedisCacheKey? key = null, int? maxBytes = null) =>
        host.Cache.GetOrCreateInOwnScopeAsync<ControlledCacheReader, int, string?>(key ?? Key, 0,
            static (reader, _, ct) => reader.ReadAsync(ct), TimeSpan.FromSeconds(60), cancellationToken ?? Ct, maxBytes);
}
