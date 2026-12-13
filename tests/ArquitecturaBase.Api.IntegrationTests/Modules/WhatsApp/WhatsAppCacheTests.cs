using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppCacheTests(ApiFactory factory)
{
    private const string WabaId = "200000000000012";
    private const string DisplayNumber = "5493406401234";
    private const string SettingsRoute = "/api/whatsapp/settings";
    private const string AgentRoute = "/api/whatsapp/assistant-agent";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(SettingsRoute, "WhatsAppSettings")]
    [InlineData(AgentRoute, "WhatsAppAssistantAgents")]
    public async Task Hosts_share_the_projection_and_only_a_committed_update_discards_it(string route, string table)
    {
        var connection = await CreateDatabaseAsync();
        using var meta = new FakeMetaHandler();
        await using var first = Host(connection, meta);
        await using var second = Host(connection, meta);
        await first.Services.SeedDatabaseAsync(Ct);
        Assert.NotSame(first.Services.GetRequiredService<IConnectionMultiplexer>(), second.Services.GetRequiredService<IConnectionMultiplexer>());
        var manager = await ManagerAsync(first);

        using (var sql = factory.CaptureSqlCommands())
        {
            using var warm = await SendAsync(first, HttpMethod.Get, route, manager);
            using var hit = await SendAsync(second, HttpMethod.Get, route, manager);
            Assert.Equal(0L, await RevisionAsync(warm));
            Assert.Equal(0L, await RevisionAsync(hit));
            Assert.Single(sql.Commands, command => command.CommandText.Contains($"FROM \"{table}\"", StringComparison.Ordinal));
        }

        using var committed = await SendAsync(first, HttpMethod.Put, route, manager, SettingsBody(route, 0));
        Assert.Equal(1L, await RevisionAsync(committed));
        using var fresh = await SendAsync(second, HttpMethod.Get, route, manager);
        Assert.Equal(1L, await RevisionAsync(fresh));

        using var rejected = await SendAsync(first, HttpMethod.Put, route, manager, SettingsBody(route, 0));
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        using var afterConflict = factory.CaptureSqlCommands();
        using var unchanged = await SendAsync(second, HttpMethod.Get, route, manager);
        Assert.Equal(1L, await RevisionAsync(unchanged));
        afterConflict.AssertDoesNotTouchTable(table);
    }

    [Fact]
    public async Task Hosts_share_successful_usage_but_retry_failures_live()
    {
        var connection = await CreateDatabaseAsync();
        using var firstMeta = new FakeMetaHandler(call => call == 1
            ? FakeMetaHandler.Error(HttpStatusCode.InternalServerError, 2) : Pricing());
        using var secondMeta = new FakeMetaHandler(_ => Pricing());
        await using var first = Host(connection, firstMeta);
        await using var second = Host(connection, secondMeta);
        await first.Services.SeedDatabaseAsync(Ct);
        var manager = await ManagerAsync(first);
        var route = await UsageRouteAsync(first);

        using var failure = await SendAsync(first, HttpMethod.Get, route, manager);
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        var problem = await failure.ReadJsonAsync();
        Assert.Equal(WhatsAppUsageErrors.Unavailable.Code, problem.GetProperty("code").GetString());

        using var successful = await SendAsync(first, HttpMethod.Get, route, manager);
        using var hit = await SendAsync(second, HttpMethod.Get, route, manager);
        Assert.Equal(HttpStatusCode.OK, successful.StatusCode);
        Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
        Assert.Equal("USD", (await hit.ReadJsonAsync()).GetProperty("currency").GetString());
        Assert.Equal(2, firstMeta.Calls);
        Assert.Equal(0, secondMeta.Calls);

        var closedMonth = await UsageRouteAsync(second, monthsBack: 1);
        using var closed = await SendAsync(second, HttpMethod.Get, closedMonth, manager);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(1, secondMeta.Calls);

        var redis = second.Services.GetRequiredService<IConnectionMultiplexer>();
        var prefix = second.Services.GetRequiredService<IOptions<RedisCacheOptions>>().Value.KeyPrefix;
        var database = redis.GetDatabase();
        var server = redis.GetServer(Assert.Single(redis.GetEndPoints()));
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(database.Database, $"{prefix}:v1:{{whatsapp:usage:*}}:data").WithCancellation(Ct))
            keys.Add(key);

        Assert.Equal(2, keys.Count);
        Assert.All(keys, key =>
        {
            Assert.DoesNotContain(DisplayNumber, key.ToString(), StringComparison.Ordinal);
            Assert.Contains(WabaId, key.ToString(), StringComparison.Ordinal);
        });
        var openKey = Assert.Single(keys, key => key.ToString().EndsWith(":open:v1}:data", StringComparison.Ordinal));
        var closedKey = Assert.Single(keys, key => key.ToString().EndsWith(":closed:v1}:data", StringComparison.Ordinal));
        Assert.InRange(Assert.IsType<TimeSpan>(await database.KeyTimeToLiveAsync(openKey)), TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
        Assert.InRange(Assert.IsType<TimeSpan>(await database.KeyTimeToLiveAsync(closedKey)), TimeSpan.FromHours(5), TimeSpan.FromHours(6));
    }

    // M12: a wait that runs out while another host reads the month from Meta is not Redis down: Meta is not called again and the
    // cache does not report Redis.
    [Fact]
    public async Task Usage_whose_wait_runs_out_is_unavailable_without_calling_Meta_again()
    {
        var connection = await CreateDatabaseAsync();
        using var firstMeta = new FakeMetaHandler(_ => Pricing());
        using var secondMeta = new FakeMetaHandler(_ => Pricing());
        await using var first = Host(connection, firstMeta);
        await using var second = Host(connection, secondMeta, waitSeconds: 1);
        await first.Services.SeedDatabaseAsync(Ct);
        var manager = await ManagerAsync(first);
        var route = await UsageRouteAsync(first);
        using var filled = await SendAsync(first, HttpMethod.Get, route, manager);
        Assert.Equal(HttpStatusCode.OK, filled.StatusCode);

        // The month is read again by another host, which holds its fill.
        var redis = second.Services.GetRequiredService<IConnectionMultiplexer>();
        var prefix = second.Services.GetRequiredService<IOptions<RedisCacheOptions>>().Value.KeyPrefix;
        var database = redis.GetDatabase();
        var server = redis.GetServer(Assert.Single(redis.GetEndPoints()));
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(database.Database, $"{prefix}:v1:{{whatsapp:usage:*}}:data").WithCancellation(Ct))
            keys.Add(key);
        var data = Assert.Single(keys).ToString();
        await database.KeyDeleteAsync(data);
        await database.StringSetAsync(data[..^":data".Length] + ":lease", "another-host", TimeSpan.FromMinutes(1));

        using var waited = await SendAsync(second, HttpMethod.Get, route, manager);

        Assert.Equal(0, secondMeta.Calls);
        Assert.Equal(WhatsAppUsageErrors.Unavailable.Code, (await waited.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.DoesNotContain(second.Services.GetFakeLogCollector().GetSnapshot(), log => log.Category == typeof(WhatsAppUsageCache).FullName);
    }

    [Fact]
    public async Task When_redis_stops_both_projections_and_usage_are_read_from_their_sources()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        var connection = await CreateDatabaseAsync();
        using var meta = new FakeMetaHandler(_ => Pricing());
        await using var host = Host(connection, meta, redis.GetConnectionString());
        await host.Services.SeedDatabaseAsync(Ct);
        var manager = await ManagerAsync(host);
        var usage = await UsageRouteAsync(host);
        using (var warm = await SendAsync(host, HttpMethod.Get, usage, manager))
            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        using (var warmSettings = await SendAsync(host, HttpMethod.Get, SettingsRoute, manager))
            Assert.Equal(0L, await RevisionAsync(warmSettings));
        using (var warmAgent = await SendAsync(host, HttpMethod.Get, AgentRoute, manager))
            Assert.Equal(0L, await RevisionAsync(warmAgent));

        await redis.StopAsync(Ct);
        using var settings = await SendAsync(host, HttpMethod.Put, SettingsRoute, manager, SettingsBody(SettingsRoute, 0));
        using var agent = await SendAsync(host, HttpMethod.Put, AgentRoute, manager, SettingsBody(AgentRoute, 0));
        Assert.Equal(1L, await RevisionAsync(settings));
        Assert.Equal(1L, await RevisionAsync(agent));

        using var sql = factory.CaptureSqlCommands();
        using var readSettings = await SendAsync(host, HttpMethod.Get, SettingsRoute, manager);
        using var readAgent = await SendAsync(host, HttpMethod.Get, AgentRoute, manager);
        using var readUsage = await SendAsync(host, HttpMethod.Get, usage, manager);
        Assert.Equal(1L, await RevisionAsync(readSettings));
        Assert.Equal(1L, await RevisionAsync(readAgent));
        Assert.Equal(HttpStatusCode.OK, readUsage.StatusCode);
        Assert.Equal(2, meta.Calls);
        Assert.Single(sql.Commands, command => command.CommandText.Contains("FROM \"WhatsAppSettings\"", StringComparison.Ordinal));
        Assert.Single(sql.Commands, command => command.CommandText.Contains("FROM \"WhatsAppAssistantAgents\"", StringComparison.Ordinal));
    }

    private async Task<string> CreateDatabaseAsync()
    {
        var connection = factory.NewDatabaseConnectionString("whatsapp_cache");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        return connection;
    }

    private WebApplicationFactory<Program> Host(string connection, FakeMetaHandler meta, string? redis = null, int waitSeconds = 30) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("ConnectionStrings:cache", redis ?? factory.RedisConnectionString)
            .UseSetting("Caching:WaitSeconds", waitSeconds.ToString(CultureInfo.InvariantCulture))
            .UseSetting("WhatsApp:WabaId", WabaId)
            .UseSetting("WhatsApp:DisplayPhoneNumber", DisplayNumber)
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient(WhatsAppInfrastructureRegistration.UsageHttpClientName).ConfigurePrimaryHttpMessageHandler(() => meta);
                services.AddLogging(logging => logging.AddFakeLogging());
            }));

    private static object SettingsBody(string route, long revision) => route == SettingsRoute
        ? new { expectedRevision = revision, flowSessionLifetimeHours = 48, allowedCountries = new[] { "AR", "UY" }, messageRetentionDays = 90 }
        : new
        {
            expectedRevision = revision, originalCulture = "es",
            profile = new { name = "Asistente", introduction = "Asistente del negocio.", tone = "Cercano.", does = "Responde consultas.",
                doesNot = "No da precios.", handoffMessage = new { es = "Te paso con el equipo.", en = (string?)null } },
            cases = Array.Empty<object>(),
            fallback = new { kind = "NoReply" },
            limits = new { blockedTopics = Array.Empty<string>(), cannotPromise = "", maxReplyLength = 400, dailyReplyLimit = 10, dailyOfferLimit = 3,
                allowedActions = new[] { "ExactText", "Handoff", "NoReply" }, maxSpreadsheetLoads = 5, maxDocumentPages = 4,
                declinedReofferDays = (int?)7 },
        };

    private static HttpResponseMessage Pricing() => FakeMetaHandler.Json(HttpStatusCode.OK,
        """{"currency":"USD","pricing_analytics":{"data":[{"data_points":[{"pricing_category":"SERVICE","volume":5,"cost":0}]}]}}""");

    private static async Task<long> RevisionAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.ReadJsonAsync()).GetProperty("revision").GetInt64();
    }

    private static async Task<string> UsageRouteAsync(WebApplicationFactory<Program> host, int monthsBack = 0)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var presentation = await scope.ServiceProvider.GetRequiredService<ISystemSettingsReader>().FindPresentationAsync(Ct);
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var month = BusinessMonth.Of(now, BusinessDay.Zone(presentation.DefaultTimeZoneId)).AddMonths(-monthsBack);
        return "/api/whatsapp/usage?month=" + BusinessMonth.Format(month);
    }

    private static async Task<HttpResponseMessage> SendAsync(WebApplicationFactory<Program> host, HttpMethod method, string route, Guid manager,
        object? body = null)
    {
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(method, route);
        request.Headers.Add(TestAuthHandler.UserIdHeader, manager.ToString("D", CultureInfo.InvariantCulture));
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<Guid> ManagerAsync(WebApplicationFactory<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var name = $"whatsapp-cache-{Guid.NewGuid():N}";
        var result = await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            await services.GetRequiredService<IRoleRepository>().CreateAsync(name, null,
                [Permissions.Settings.Manage, WhatsAppPermissions.ConfigureAssistant], token);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(name + "@example.com").Value, null, false, "Administrador", "es", token);
            await users.SetRolesAsync(user.Id, [name], token);
            return Result.Success(user.Id);
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
