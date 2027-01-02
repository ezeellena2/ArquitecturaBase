using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>What a module read from another database is kept for a few minutes, with real Redis and two hosts.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class ExternalDataCacheTests(ApiFactory factory)
{
    private const string Name = "docks:2026:v1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_was_read_serves_every_host_until_someone_asks_to_read_again()
    {
        var source = new Docks();
        var prefix = $"external-data-tests:{Guid.CreateVersion7():N}";
        var database = await NewDatabaseAsync();
        await using var first = Host(source, database, prefix);
        await using var second = Host(source, database, prefix);
        await ConnectAsync(first);

        var read = (await ReadAsync(first)).Value;
        source.Name = "Muelle Sur";
        var kept = (await ReadAsync(second)).Value;

        Assert.Equal(("Muelle Norte", 1.5m, new DateOnly(2026, 6, 1)), (kept.Content[0].Name, kept.Content[0].Tons, kept.Content[0].Since));
        Assert.Equal((read.ReadAtUtc, 1), (kept.ReadAtUtc, source.Reads));
        // Another question is another read.
        Assert.Equal("Muelle Sur", (await ReadAsync(first, "docks:2027:v1")).Value.Content[0].Name);

        Assert.Equal("Muelle Sur", (await ReadAsync(first, refresh: true)).Value.Content[0].Name);
        Assert.Equal("Muelle Sur", (await ReadAsync(second)).Value.Content[0].Name);
        Assert.Equal(3, source.Reads);

        var redis = first.Services.GetRequiredService<IConnectionMultiplexer>();
        var keys = new List<RedisKey>();
        await foreach (var key in redis.GetServer(redis.GetEndPoints()[0]).KeysAsync(pattern: prefix + ":*external-data:*")) keys.Add(key);
        Assert.Equal(2, keys.Count);
        foreach (var key in keys)
        {
            Assert.DoesNotContain("Muelle", (string?)await redis.GetDatabase().StringGetAsync(key), StringComparison.Ordinal);
            Assert.InRange((await redis.GetDatabase().KeyTimeToLiveAsync(key))!.Value, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
        }
    }

    [Fact]
    public async Task A_failure_is_not_kept()
    {
        var source = new Docks { Failing = true };
        await using var host = Host(source, await NewDatabaseAsync());
        await ConnectAsync(host);

        Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync(host)).Error);
        source.Failing = false;

        Assert.True((await ReadAsync(host)).IsSuccess);
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task What_was_kept_is_not_used_once_the_connection_is_paused()
    {
        var source = new Docks();
        await using var host = Host(source, await NewDatabaseAsync());
        var pause = await ConnectAsync(host);
        Assert.True((await ReadAsync(host)).IsSuccess);

        await pause();
        source.Failing = true;

        Assert.True((await ReadAsync(host)).IsFailure);
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task Without_Redis_it_reads_the_other_database_once_per_request()
    {
        var source = new Docks();
        var database = await NewDatabaseAsync();
        await using (var host = Host(source, database)) await ConnectAsync(host);
        await using var without = Host(source, database).WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", "127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200"));

        Assert.True((await ReadAsync(without)).IsSuccess);
        Assert.True((await ReadAsync(without, refresh: true)).IsSuccess);
        Assert.Equal(2, source.Reads);
    }

    private static async Task<Result<ExternalDataSnapshot<IReadOnlyList<Dock>>>> ReadAsync(WebApplicationFactory<Program> host, string name = Name, bool refresh = false)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IExternalDataCache>()
            .ReadAsync<Docks, int, IReadOnlyList<Dock>>("erp", name, 2026, static (docks, _, _) => docks.ListAsync(), refresh, Ct);
    }

    private async Task<string> NewDatabaseAsync()
    {
        var database = factory.NewDatabaseConnectionString("external_cache");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        return database;
    }

    private WebApplicationFactory<Program> Host(Docks source, string database, string? prefix = null) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("ConnectionStrings:appdb", database)
        .UseSetting("Caching:KeyPrefix", prefix ?? $"external-data-tests:{Guid.CreateVersion7():N}")
        .ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(new ReadOnlyAccount()));
            services.AddSingleton(source);
        }));

    /// <summary>Leaves the connection ready, as an administrator does, and gives how to pause it.</summary>
    private async Task<Func<Task>> ConnectAsync(WebApplicationFactory<Program> host)
    {
        await host.Services.SeedDatabaseAsync(Ct);
        var admin = await AdminUsersApi.SignInAsync(factory, host.CreateClient());
        Dictionary<string, object?> connection = new()
        {
            ["code"] = "erp", ["name"] = "ERP", ["password"] = "fictional", ["host"] = "127.0.0.1", ["port"] = 14330, ["databaseName"] = "erp",
            ["sqlUserName"] = "reader", ["tlsMode"] = "Mandatory", ["isEnabled"] = true,
        };
        using var created = await admin.SendAsync(HttpMethod.Post, "/api/external-databases", connection);
        created.EnsureSuccessStatusCode();
        var id = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        using var tested = await admin.SendAsync(HttpMethod.Post, $"/api/external-databases/{id}/test");
        tested.EnsureSuccessStatusCode();
        var revision = (await tested.ReadJsonAsync()).GetProperty("revision").GetInt64();
        return async () =>
        {
            (connection["isEnabled"], connection["password"], connection["expectedRevision"]) = (false, null, revision);
            using var paused = await admin.SendAsync(HttpMethod.Put, $"/api/external-databases/{id}", connection);
            paused.EnsureSuccessStatusCode();
        };
    }

    private sealed record Dock(string Name, decimal Tons, DateOnly? Since);

    private sealed class Docks
    {
        public string Name { get; set; } = "Muelle Norte";
        public bool Failing { get; set; }
        public int Reads { get; private set; }

        public Task<Result<IReadOnlyList<Dock>>> ListAsync()
        {
            Reads++;
            return Task.FromResult<Result<IReadOnlyList<Dock>>>(Failing ? ExternalDataErrors.Unavailable : new List<Dock> { new(Name, 1.5m, new(2026, 6, 1)) });
        }
    }

    private sealed class ReadOnlyAccount : IExternalDatabaseTester
    {
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }
}
