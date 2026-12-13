using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

[Collection(ApiTestGroup.Name)]
public sealed class AiSettingsCacheTests(ApiFactory factory)
{
    private const string ConnectionPath = "/api/ai/connection";
    private const string BusinessPath = "/api/ai/business-information";
    private const string ModelsPath = ConnectionPath + "/models";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Both_settings_projections_are_shared_for_five_minutes_and_committed_edits_invalidate_across_hosts()
    {
        var prefix = NewPrefix();
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary",
            configureHost: host => host.UseSetting("Caching:KeyPrefix", prefix));
        await using var other = scenario.CreateAdditionalHost();
        Assert.NotSame(await scenario.ScopeAsync(services => Task.FromResult(services.GetRequiredService<IConnectionMultiplexer>())),
            other.Services.GetRequiredService<IConnectionMultiplexer>());
        using var client = other.CreateClient();
        CopyIdentity(scenario.Client, client);

        using (var reads = factory.CaptureSqlCommands())
        {
            await scenario.ScopeAsync(async services =>
            {
                Assert.Equal(scenario.ConnectionRevision, (await services.GetRequiredService<IAiConnectionService>().GetAsync(Ct)).Value.Revision);
                Assert.Equal(scenario.BusinessRevision, (await services.GetRequiredService<IAiBusinessInformationService>().GetAsync(Ct)).Value.Revision);
                return true;
            });
            await using var scope = other.Services.CreateAsyncScope();
            Assert.Equal(scenario.ConnectionRevision, (await scope.ServiceProvider.GetRequiredService<IAiConnectionService>().GetAsync(Ct)).Value.Revision);
            Assert.Equal(scenario.BusinessRevision, (await scope.ServiceProvider.GetRequiredService<IAiBusinessInformationService>().GetAsync(Ct)).Value.Revision);

            var connectionRead = Assert.Single(reads.Commands, x => x.CommandText.Contains("FROM \"AiConnections\"", StringComparison.Ordinal));
            Assert.DoesNotContain("ProtectedApiKey\",", connectionRead.CommandText, StringComparison.Ordinal);
            Assert.Single(reads.Commands, x => x.CommandText.Contains("FROM \"AiBusinessInformation\"", StringComparison.Ordinal));
        }
        var protectedKey = await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<AiConnection>().AsNoTracking()
            .Select(row => row.ProtectedApiKey).SingleAsync(Ct));
        var database = other.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var connectionKey = new RedisCacheKey("ai:connection:meta:v2").DataKey(prefix);
        var businessKey = new RedisCacheKey("ai:business-info:v1").DataKey(prefix);
        var payload = (string?)await database.StringGetAsync(connectionKey);
        Assert.False(string.IsNullOrEmpty(payload));
        Assert.DoesNotContain("ProtectedApiKey", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(protectedKey!, payload, StringComparison.Ordinal);
        Assert.DoesNotContain("fictional-assistant-key", payload, StringComparison.Ordinal);
        await AssertLifetimeAsync(database, connectionKey, TimeSpan.FromMinutes(5));
        await AssertLifetimeAsync(database, businessKey, TimeSpan.FromMinutes(5));

        await SaveConnectionAsync(scenario.Client, scenario.ConnectionRevision - 1, "stale-model", HttpStatusCode.Conflict);
        await SaveBusinessAsync(scenario.Client, scenario.BusinessRevision - 1, HttpStatusCode.Conflict);
        Assert.True(await database.KeyExistsAsync(connectionKey));
        Assert.True(await database.KeyExistsAsync(businessKey));

        await SaveConnectionAsync(scenario.Client, scenario.ConnectionRevision, "changed-model");
        await SaveBusinessAsync(scenario.Client, scenario.BusinessRevision);
        Assert.False(await database.KeyExistsAsync(connectionKey));
        Assert.False(await database.KeyExistsAsync(businessKey));
        Assert.Equal("changed-model", (await ReadAsync(client, ConnectionPath)).GetProperty("model").GetString());
        Assert.Equal("Updated business", (await ReadAsync(client, BusinessPath)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Only_successful_saved_catalogs_are_shared_and_each_request_still_validates_the_saved_credential()
    {
        var prefix = NewPrefix();
        var firstLlm = new CountingLlmClient { ListingError = LlmErrors.Unavailable };
        var otherLlm = new CountingLlmClient();
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary",
            services => ReplaceLlm(services, firstLlm), host => host.UseSetting("Caching:KeyPrefix", prefix));
        await using var other = scenario.CreateAdditionalHost(services => ReplaceLlm(services, otherLlm));
        using var client = other.CreateClient();
        CopyIdentity(scenario.Client, client);
        var revision = scenario.ConnectionRevision;
        var connection = other.Services.GetRequiredService<IConnectionMultiplexer>();
        var database = connection.GetDatabase();

        using var candidate = await client.PostAsJsonAsync(ModelsPath,
            new { provider = "OpenAI", credentialChange = "Replace", expectedRevision = revision, apiKey = "fictional-candidate" }, Ct);
        Assert.Equal(HttpStatusCode.OK, candidate.StatusCode);
        Assert.Equal(1, otherLlm.Listings);
        Assert.Empty(await ModelKeysAsync(connection, prefix));

        var keep = new { provider = "OpenAI", credentialChange = "Keep", expectedRevision = revision };
        using var failed = await scenario.Client.PostAsJsonAsync(ModelsPath, keep, Ct);
        Assert.Equal(LlmErrors.Unavailable.Code, (await failed.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Empty(await ModelKeysAsync(connection, prefix));
        firstLlm.ListingError = null;
        using var filled = await scenario.Client.PostAsJsonAsync(ModelsPath, keep, Ct);
        using var hit = await client.PostAsJsonAsync(ModelsPath, keep, Ct);
        Assert.Equal(HttpStatusCode.OK, filled.StatusCode);
        Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
        Assert.Equal((await filled.ReadJsonAsync()).GetRawText(), (await hit.ReadJsonAsync()).GetRawText());
        Assert.Equal((2, 1), (firstLlm.Listings, otherLlm.Listings));
        var key = Assert.Single(await ModelKeysAsync(connection, prefix));
        await AssertLifetimeAsync(database, key, TimeSpan.FromMinutes(15));
        var payload = (string?)await database.StringGetAsync(key);
        Assert.DoesNotContain("fictional-assistant-key", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("fictional-candidate", payload, StringComparison.Ordinal);

        await SaveConnectionAsync(scenario.Client, revision, "changed-model");
        using var stale = await client.PostAsJsonAsync(ModelsPath, keep, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var changedRevision = await client.PostAsJsonAsync(ModelsPath, keep with { expectedRevision = revision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.OK, changedRevision.StatusCode);
        Assert.Equal(2, otherLlm.Listings);

        await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database
            .ExecuteSqlAsync($"""UPDATE "AiConnections" SET "ProtectedApiKey" = {"invalid-envelope"}""", Ct));
        using var unreadable = await client.PostAsJsonAsync(ModelsPath, keep with { expectedRevision = revision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, unreadable.StatusCode);
        Assert.Equal(AiConnectionErrors.CredentialUnavailable.Code, (await unreadable.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal(2, otherLlm.Listings);
    }

    // M12: a wait that runs out while another host reads the saved catalog is not Redis down: the provider is not called again
    // and the cache does not report Redis.
    [Fact]
    public async Task A_saved_catalog_whose_wait_runs_out_is_unavailable_without_calling_the_provider_or_reporting_Redis()
    {
        var prefix = NewPrefix();
        var llm = new CountingLlmClient();
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary",
            services =>
            {
                ReplaceLlm(services, llm);
                services.AddLogging(logging => logging.AddFakeLogging());
            },
            host => host.UseSetting("Caching:KeyPrefix", prefix).UseSetting("Caching:WaitSeconds", "1"));
        var lease = new RedisCacheKey($"ai:models:saved:OpenAI:{scenario.ConnectionRevision}:v2").LeaseKey(prefix);
        await scenario.ScopeAsync(services => services.GetRequiredService<IConnectionMultiplexer>().GetDatabase()
            .StringSetAsync(lease, "another-host", TimeSpan.FromMinutes(1)));

        using var read = await scenario.Client.PostAsJsonAsync(ModelsPath,
            new { provider = "OpenAI", credentialChange = "Keep", expectedRevision = scenario.ConnectionRevision }, Ct);

        Assert.Equal(0, llm.Listings);
        Assert.Equal(LlmErrors.Unavailable.Code, (await read.ReadJsonAsync()).GetProperty("code").GetString());
        var logs = await scenario.ScopeAsync(services => Task.FromResult(services.GetFakeLogCollector().GetSnapshot()));
        Assert.DoesNotContain(logs, log => log.Category == typeof(AiConnectionCache).FullName);
    }

    [Fact]
    public async Task Settings_edits_commit_and_all_three_reads_go_to_their_source_while_redis_is_down()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        var llm = new CountingLlmClient();
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary",
            services => ReplaceLlm(services, llm), host => host.UseSetting("ConnectionStrings:cache", redis.GetConnectionString()));
        await redis.StopAsync(Ct);

        await SaveConnectionAsync(scenario.Client, scenario.ConnectionRevision, "updated-during-outage");
        await SaveBusinessAsync(scenario.Client, scenario.BusinessRevision);
        Assert.Equal("updated-during-outage", (await ReadAsync(scenario.Client, ConnectionPath)).GetProperty("model").GetString());
        Assert.Equal("Updated business", (await ReadAsync(scenario.Client, BusinessPath)).GetProperty("name").GetString());
        using var live = await scenario.Client.PostAsJsonAsync(ModelsPath,
            new { provider = "OpenAI", credentialChange = "Keep", expectedRevision = scenario.ConnectionRevision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(1, llm.Listings);
    }

    private static string NewPrefix() => $"ai-cache-tests:{Guid.CreateVersion7():N}";

    private static void CopyIdentity(HttpClient from, HttpClient to) =>
        to.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, from.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));

    private static void ReplaceLlm(IServiceCollection services, CountingLlmClient client) =>
        services.Replace(ServiceDescriptor.Singleton<ILlmClient>(client));

    private static async Task<List<RedisKey>> ModelKeysAsync(IConnectionMultiplexer connection, string prefix)
    {
        var server = connection.GetServer(connection.GetEndPoints().Single());
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(connection.GetDatabase().Database, $"{prefix}:*ai:models:*").WithCancellation(Ct))
        {
            keys.Add(key);
        }
        return keys;
    }

    private static async Task AssertLifetimeAsync(IDatabase database, RedisKey key, TimeSpan expected)
    {
        var ttl = await database.KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, expected.Add(TimeSpan.FromSeconds(-30)), expected);
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    private static async Task SaveConnectionAsync(HttpClient client, long revision, string model, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.PutAsJsonAsync(ConnectionPath, new
        {
            provider = "OpenAI", model, credentialChange = "Keep", enabled = true, expectedRevision = revision, requestId = Guid.NewGuid(),
        }, Ct);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task SaveBusinessAsync(HttpClient client, long revision, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.PutAsJsonAsync(BusinessPath, new
        {
            name = "Updated business", description = "Updated confirmed facts", hours = "", location = "", services = "", policies = "", faq = "",
            expectedRevision = revision, requestId = Guid.NewGuid(),
        }, Ct);
        Assert.Equal(expected, response.StatusCode);
    }
}
