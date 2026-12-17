using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

public sealed class AiConnectionEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Read_permission_is_independent_and_receipts_belong_to_the_operator()
    {
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        using var read = await reader.GetAsync("/api/ai/connection", Ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var write = await reader.PutAsJsonAsync("/api/ai/connection", new { }, Ct);
        using var test = await reader.PostAsJsonAsync("/api/ai/connection/checks", new { requestId = Guid.NewGuid(), expectedRevision = 0 }, Ct);
        using var models = await reader.PostAsJsonAsync("/api/ai/connection/models", new { }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, test.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, models.StatusCode);
        using var manager = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var admin = await AdminAsync();
        var revision = (await ReadAsync(admin)).GetProperty("revision").GetInt64();
        var id = Guid.NewGuid();
        using var saved = await admin.PutAsJsonAsync("/api/ai/connection", Payload(revision, id, "fictional-private-key"), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var anotherOperator = await manager.GetAsync($"/api/ai/connection/changes/{id}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, anotherOperator.StatusCode);
        // «Administrar conexión» incluye «Ver conexión» (2026-11-19).
        using var manageOnly = await OperatorAsync([ArtificialIntelligencePermissions.Manage]);
        using var includedRead = await manageOnly.GetAsync("/api/ai/connection", Ct);
        Assert.Equal(HttpStatusCode.OK, includedRead.StatusCode);
    }

    [Fact]
    public async Task The_test_rate_limit_is_partitioned_by_authenticated_operator()
    {
        using var firstOperator = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var secondOperator = await OperatorAsync(ArtificialIntelligencePermissions.All);
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ArtificialIntelligence:RateLimiting:TestPermitLimit", "1"));
        using var first = host.CreateClient();
        using var second = host.CreateClient();
        first.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, firstOperator.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        second.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, secondOperator.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var revision = (await ReadAsync(first)).GetProperty("revision").GetInt64();
        // A stale revision answers without calling anyone: what is counted is the request, per operator.
        var body = new { requestId = Guid.NewGuid(), expectedRevision = revision + 1 };
        using var allowed = await first.PostAsJsonAsync("/api/ai/connection/checks", body, Ct);
        using var limited = await first.PostAsJsonAsync("/api/ai/connection/checks", body, Ct);
        using var otherAllowed = await second.PostAsJsonAsync("/api/ai/connection/checks", body, Ct);
        Assert.Equal(HttpStatusCode.Conflict, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, otherAllowed.StatusCode);
        Assert.True((await limited.ReadJsonAsync()).TryGetProperty("retryAfter", out _));
    }

    private async Task<HttpClient> OperatorAsync(IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var roles = services.GetRequiredService<IRoleRepository>();
            var name = "ai-" + Guid.NewGuid().ToString("N");
            await roles.CreateAsync(name, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("ai-operator")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [name], Ct);
            return user.Id;
        });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return client;
    }

    [Theory]
    [InlineData("GET", "/api/ai/connection")]
    [InlineData("PUT", "/api/ai/connection")]
    [InlineData("POST", "/api/ai/connection/checks")]
    [InlineData("GET", "/api/ai/connection/checks/00000000-0000-0000-0000-000000000003")]
    [InlineData("POST", "/api/ai/connection/models")]
    [InlineData("GET", "/api/ai/connection/changes/00000000-0000-0000-0000-000000000002")]
    public async Task Every_route_requires_a_session_and_module_permissions(string method, string path)
    {
        using var client = factory.CreateClient();
        using var anonymous = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
            { Content = method == "GET" ? null : JsonContent.Create(new { }) }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var tokens = await client.LoginAsync(factory, TestEmails.Unique("ai-no-permission"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var denied = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
            { Content = method == "GET" ? null : JsonContent.Create(new { }) }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Listing_models_accepts_a_draft_without_a_model_and_never_saves_or_returns_the_key()
    {
        using var client = await AdminAsync();
        var before = await ReadAsync(client);
        var revision = before.GetProperty("revision").GetInt64();
        var payload = new { provider = "Anthropic", credentialChange = "Replace", apiKey = "fictional-catalog-key", expectedRevision = revision };
        using var response = await client.PostAsJsonAsync("/api/ai/connection/models", payload, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("Anthropic", body.GetProperty("provider").GetString());
        Assert.Equal(revision, body.GetProperty("revision").GetInt64());
        Assert.Equal("fictional-model", Assert.Single(body.GetProperty("models").EnumerateArray()).GetProperty("id").GetString());
        Assert.DoesNotContain("fictional-catalog-key", body.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(before.GetRawText(), (await ReadAsync(client)).GetRawText());
        using var stale = await client.PostAsJsonAsync("/api/ai/connection/models", payload with { expectedRevision = revision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Ai.Connection.RevisionConflict", (await stale.ReadJsonAsync()).GetProperty("code").GetString());
        using var invalid = await client.PostAsJsonAsync("/api/ai/connection/models", payload with { apiKey = "fictional\r\nkey" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True((await invalid.ReadJsonAsync()).GetProperty("errors").TryGetProperty("apiKey", out _));
    }

    [Fact]
    public async Task Concurrent_hosts_serialize_saves_and_receipts_recover_an_identical_request()
    {
        using var client = await AdminAsync();
        await using var secondHost = factory.WithWebHostBuilder(_ => { });
        using var second = secondHost.CreateClient();
        second.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var before = await ReadAsync(client);
        var revision = before.GetProperty("revision").GetInt64();
        var id = Guid.NewGuid();
        var payload = Payload(revision, id, "fictional-key-a");
        var responses = await Task.WhenAll(client.PutAsJsonAsync("/api/ai/connection", payload, Ct), second.PutAsJsonAsync("/api/ai/connection", payload, Ct));
        using var first = responses[0];
        using var retry = responses[1];
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await first.ReadJsonAsync()).GetRawText(), (await retry.ReadJsonAsync()).GetRawText());
        Assert.Equal(revision + 1, (await ReadAsync(second)).GetProperty("revision").GetInt64());
        using var reused = await second.PutAsJsonAsync("/api/ai/connection", Payload(revision, id, "fictional-key-b"), Ct);
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        using var receipt = await client.GetAsync($"/api/ai/connection/changes/{id}", Ct);
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        var text = await receipt.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("fictional-key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("fingerprint", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("protectedApiKey", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Different_concurrent_edits_have_one_winner_and_one_revision_conflict()
    {
        using var client = await AdminAsync();
        await using var otherHost = factory.WithWebHostBuilder(_ => { });
        using var other = otherHost.CreateClient();
        other.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var revision = (await ReadAsync(client)).GetProperty("revision").GetInt64();
        var results = await Task.WhenAll(client.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "fictional-a"), Ct),
            other.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "fictional-b"), Ct));
        using var first = results[0];
        using var second = results[1];
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], results.Select(x => x.StatusCode).Order());
        Assert.Equal(revision + 1, (await ReadAsync(other)).GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task Failed_commit_rolls_back_the_connection_and_its_receipt_together()
    {
        using var client = await AdminAsync();
        var before = await ReadAsync(client);
        var id = Guid.NewGuid();
        var probe = new CommitFailureProbe();
        await using var failingHost = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => FailingCommitUnitOfWork.Replace(services, probe)));
        using var failing = failingHost.CreateClient();
        failing.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        using var response = await failing.PutAsJsonAsync("/api/ai/connection", Payload(before.GetProperty("revision").GetInt64(), id, "fictional-rollback"), Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(probe.RolledBackBeforeLeaving);
        Assert.Equal(before.GetRawText(), (await ReadAsync(client)).GetRawText());
        using var receipt = await client.GetAsync($"/api/ai/connection/changes/{id}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, receipt.StatusCode);
    }

    [Fact]
    public async Task Credentials_are_encrypted_and_testing_does_not_change_the_connection()
    {
        using var client = await AdminAsync();
        var revision = (await ReadAsync(client)).GetProperty("revision").GetInt64();
        using var saved = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "fictional-private-key"), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var stored = await factory.ExecuteDbContextAsync(db => db.Set<AiConnection>().SingleAsync(Ct));
        Assert.DoesNotContain("fictional-private-key", stored.ProtectedApiKey!, StringComparison.Ordinal);
        Assert.NotEqual(Guid.Empty, stored.CreatedBy);
        using var invalid = await client.PostAsJsonAsync("/api/ai/connection/models", new { provider = "Anthropic", credentialChange = "Keep", expectedRevision = revision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("Ai.Connection.ProviderChanged", (await invalid.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task Invalid_credentials_use_localized_field_errors_without_echoing_the_secret(string culture)
    {
        using var client = await AdminAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
        var revision = (await ReadAsync(client)).GetProperty("revision").GetInt64();
        using var response = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "secret\r\nheader"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync();
        Assert.True(problem.GetProperty("errors").TryGetProperty("apiKey", out _));
        Assert.True(problem.TryGetProperty("traceId", out _));
        Assert.DoesNotContain("secret", problem.GetRawText(), StringComparison.Ordinal);
    }

    // RC1-A: the days to keep Home conversations go with the connection, from 1 to the installation's ceiling; a save without them keeps
    // the saved ones.
    [Fact]
    public async Task The_home_conversation_days_are_saved_with_the_connection_up_to_the_ceiling()
    {
        using var client = await AdminAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var before = await ReadAsync(client);
        Assert.Equal(30, before.GetProperty("conversationRetentionCeilingDays").GetInt32());
        var revision = before.GetProperty("revision").GetInt64();

        using var tooMany = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "fictional-key", 31), Ct);
        using var saved = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision, Guid.NewGuid(), "fictional-key", 7), Ct);
        var afterSave = (await saved.ReadJsonAsync()).GetProperty("connection");
        using var kept = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision + 1, Guid.NewGuid(), "fictional-key"), Ct);
        var afterKeep = await ReadAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("Elegí un número entre 1 y 30.",
            (await tooMany.ReadJsonAsync()).GetProperty("errors").GetProperty("conversationRetentionDays")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal((7, 30), (afterSave.GetProperty("conversationRetentionDays").GetInt32(), afterSave.GetProperty("conversationRetentionCeilingDays").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(7, afterKeep.GetProperty("conversationRetentionDays").GetInt32());
    }

    // ADR 0046: a compatible service keeps its normalized URL, and its key goes only there; a private or plain-HTTP URL is rejected.
    [Fact]
    public async Task A_compatible_service_keeps_its_destination_and_rejects_private_urls()
    {
        using var client = await AdminAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var revision = (await ReadAsync(client)).GetProperty("revision").GetInt64();

        using var privateUrl = await client.PutAsJsonAsync("/api/ai/connection", Compatible(revision, "https://192.168.0.10/v1"), Ct);
        using var plain = await client.PutAsJsonAsync("/api/ai/connection", Compatible(revision, "http://llm.example.com/v1"), Ct);
        using var fixedWithUrl = await client.PutAsJsonAsync("/api/ai/connection", new
            { provider = "Gemini", model = "gemini-2.5-flash", credentialChange = "Replace", apiKey = "fictional-key", enabled = true, expectedRevision = revision,
                requestId = Guid.NewGuid(), endpoint = "https://generativelanguage.googleapis.com" }, Ct);
        using var saved = await client.PutAsJsonAsync("/api/ai/connection", Compatible(revision, "https://LLM.example.com/v1/"), Ct);
        using var moved = await client.PutAsJsonAsync("/api/ai/connection", new
            { provider = "OpenAICompatible", model = "local-model", credentialChange = "Keep", enabled = true, expectedRevision = revision + 1,
                requestId = Guid.NewGuid(), endpoint = "https://other.example.com/v1" }, Ct);
        var shown = await ReadAsync(client);

        foreach (var rejected in new[] { privateUrl, plain, fixedWithUrl })
        {
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.True((await rejected.ReadJsonAsync()).GetProperty("errors").TryGetProperty("endpoint", out _));
        }
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
        Assert.Equal("Ai.Connection.EndpointChanged", (await moved.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal(("OpenAICompatible", "https://llm.example.com/v1"), (shown.GetProperty("provider").GetString(), shown.GetProperty("endpoint").GetString()));
        Assert.Equal(["OpenAI", "Anthropic", "Gemini", "DeepSeek", "AlibabaModelStudio", "OpenAICompatible", "OpenRouter"],
            shown.GetProperty("providers").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["ap-southeast-1", "cn-beijing", "cn-hongkong"], shown.GetProperty("modelStudioRegions").EnumerateArray().Select(x => x.GetString()));
    }

    // ADR 0046: the voluntary check of the saved connection, with fictional data: recorded with its revision, never repeated for the same
    // request, shown with the connection only while the revision lasts and private to its operator.
    [Fact]
    public async Task A_check_of_the_saved_connection_is_recorded_once_and_shown_while_its_revision_lasts()
    {
        using var admin = await AdminAsync();
        var revision = (await ReadAsync(admin)).GetProperty("revision").GetInt64();
        using var saved = await admin.PutAsJsonAsync("/api/ai/connection", Compatible(revision, "https://llm.example.com/v1"), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var provider = new ScriptedConversationClient();
        provider.Answers.Enqueue(new LlmConversationResponse("tools", [new("call-1", "probe_lookup", "{\"code\":\"ABC-123\"}")], "{}", new(10, 2)));
        provider.Answers.Enqueue(new LlmConversationResponse("tools", [new("call-2", "probe_answer", "{\"value\":42}")], "{}", new(12, 3)));
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Transient<ILlmConversationClient>(_ => provider))));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, admin.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var request = new { requestId = Guid.NewGuid(), expectedRevision = revision + 1 };

        using var checkedOnce = await client.PostAsJsonAsync("/api/ai/connection/checks", request, Ct);
        using var retried = await client.PostAsJsonAsync("/api/ai/connection/checks", request, Ct);
        using var recovered = await client.GetAsync($"/api/ai/connection/checks/{request.requestId}", Ct);
        var shown = await ReadAsync(client);
        using var manager = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var foreign = await manager.GetAsync($"/api/ai/connection/checks/{request.requestId}", Ct);

        Assert.Equal(HttpStatusCode.OK, checkedOnce.StatusCode);
        var body = await checkedOnce.ReadJsonAsync();
        Assert.Equal(("Passed", "Passed", "Passed", "Passed"), (body.GetProperty("state").GetString(), body.GetProperty("connection").GetString(),
            body.GetProperty("toolCall").GetString(), body.GetProperty("toolResult").GetString()));
        Assert.Equal(body.GetRawText(), (await retried.ReadJsonAsync()).GetRawText());
        Assert.Equal(body.GetRawText(), (await recovered.ReadJsonAsync()).GetRawText());
        Assert.Equal(2, provider.Requests.Count);
        Assert.All(provider.Requests, sent => Assert.Equal(("https://llm.example.com/v1", "local-model"), (sent.Endpoint, sent.Model)));
        Assert.Equal("Passed", shown.GetProperty("lastCheck").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        using var changed = await client.PutAsJsonAsync("/api/ai/connection", Compatible(revision + 1, "https://llm.example.com/v1", "Keep"), Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.False((await ReadAsync(client)).TryGetProperty("lastCheck", out var last) && last.ValueKind != JsonValueKind.Null);
    }

    private static object Compatible(long revision, string endpoint, string change = "Replace") => new
    {
        provider = "OpenAICompatible", model = "local-model", credentialChange = change, apiKey = change == "Replace" ? "fictional-key" : null,
        enabled = true, expectedRevision = revision, requestId = Guid.NewGuid(), endpoint,
    };

    private sealed class ScriptedConversationClient : ILlmConversationClient
    {
        public Queue<LlmConversationResponse> Answers { get; } = new();
        public List<LlmConversationRequest> Requests { get; } = [];
        public Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Result.Success(Answers.Dequeue()));
        }
    }

    [Fact]
    public async Task OpenApi_exposes_the_home_quota_and_keeps_the_installation_limit_read_only()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var input = schemas.GetProperty("UpdateAiConnectionHttpRequest").GetProperty("properties");
        Assert.True(input.TryGetProperty("homeDailyQuota", out _));
        Assert.False(input.TryGetProperty("installationDailyQuota", out _));
        var output = schemas.GetProperty("AiConnectionResponse").GetProperty("properties");
        foreach (var field in new[] { "homeDailyQuota", "defaultHomeDailyQuota", "usesDefaultHomeDailyQuota", "installationDailyQuota" })
            Assert.True(output.TryGetProperty(field, out _), field);
    }

    [Fact]
    public async Task Home_quota_is_validated_versioned_and_included_in_the_original_receipt()
    {
        using var client = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        var before = await ReadAsync(reader);
        var revision = before.GetProperty("revision").GetInt64();
        var maximum = before.GetProperty("installationDailyQuota").GetInt32();
        var id = Guid.NewGuid();
        var body = new
        {
            provider = "OpenAI", model = "fictional-model", credentialChange = "Replace", apiKey = "fixture-key",
            enabled = true, expectedRevision = revision, requestId = id, homeDailyQuota = 1,
        };
        using var denied = await reader.PutAsJsonAsync("/api/ai/connection", body, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        foreach (var invalid in new[] { 0, -1, maximum + 1 })
        {
            using var bad = await client.PutAsJsonAsync("/api/ai/connection", body with { homeDailyQuota = invalid }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.True((await bad.ReadJsonAsync()).GetProperty("errors").TryGetProperty("homeDailyQuota", out _));
        }
        using var fraction = await client.PutAsJsonAsync("/api/ai/connection", new { homeDailyQuota = 1.5 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, fraction.StatusCode);
        using var saved = await client.PutAsJsonAsync("/api/ai/connection", body, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var reused = await client.PutAsJsonAsync("/api/ai/connection", body with { homeDailyQuota = 2 }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        using var stale = await client.PutAsJsonAsync("/api/ai/connection", body with { requestId = Guid.NewGuid() }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var kept = await client.PutAsJsonAsync("/api/ai/connection", Payload(revision + 1, Guid.NewGuid(), "fixture-key"), Ct);
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(1, (await ReadAsync(reader)).GetProperty("homeDailyQuota").GetInt32());
        using var changed = await client.PutAsJsonAsync("/api/ai/connection",
            body with { requestId = Guid.NewGuid(), expectedRevision = revision + 2, homeDailyQuota = maximum }, Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var receipt = await client.GetAsync($"/api/ai/connection/changes/{id}", Ct);
        using var replay = await client.PutAsJsonAsync("/api/ai/connection", body, Ct);
        Assert.Equal(1, (await receipt.ReadJsonAsync()).GetProperty("connection").GetProperty("homeDailyQuota").GetInt32());
        Assert.Equal(1, (await replay.ReadJsonAsync()).GetProperty("connection").GetProperty("homeDailyQuota").GetInt32());
        Assert.Equal(maximum, (await ReadAsync(reader)).GetProperty("homeDailyQuota").GetInt32());
    }

    private async Task<HttpClient> AdminAsync()
    {
        var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var me = await client.GetAsync("/api/me", Ct);
        var userId = (await me.ReadJsonAsync()).GetProperty("id").GetString();
        client.DefaultRequestHeaders.Authorization = null;
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId);
        return client;
    }
    private static async Task<JsonElement> ReadAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/ai/connection", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }
    private static object Payload(long revision, Guid id, string key) => new
        { provider = "OpenAI", model = "fictional-model", credentialChange = "Replace", apiKey = key, enabled = true, expectedRevision = revision, requestId = id };
    private static object Payload(long revision, Guid id, string key, int conversationRetentionDays) => new
    {
        provider = "OpenAI", model = "fictional-model", credentialChange = "Replace", apiKey = key, enabled = true, expectedRevision = revision,
        requestId = id, conversationRetentionDays,
    };
}
