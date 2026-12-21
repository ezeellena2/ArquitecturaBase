using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using Microsoft.AspNetCore.TestHost;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

/// <summary>Consumo of the AI (PR12, PR13 and PR15): a month far in the past and models of its own keep it apart from other tests.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AiUsageEndpointsTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime MidMarch2025 = new(2025, 3, 15, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("2025-03", "2025-03-15T12:00:00Z", "OpenRouter", 2)]
    [InlineData("2025-04", "2025-03-15T12:00:00Z", "OpenRouter", 0)]
    [InlineData("2025-03", "2025-03-15T12:00:00", "OpenRouter", 0)]
    [InlineData("2025-03", "2025-03-15T12:00:00Z", "OpenAI", 0)]
    [InlineData("2025-03", "2025-03-15T12:00:00Z", "Unknown", 0)]
    public async Task Cost_reader_checks_the_month_time_and_billing_sources(string month, string time, string provider, int count)
    {
        using var content = JsonContent.Create(new
        {
            month, checkedAtUtc = time,
            reports = new[] { new { provider = "OpenAI", amountUsd = 1m }, new { provider, amountUsd = 0.00081m } },
        });
        var reports = await AiProjectCosts.ReadReportAsync(content, "2025-03", Ct);
        Assert.Equal(count, reports.Count);
        if (count != 0) Assert.Equal(0.00081m, reports[1].AmountUsd);
    }

    [Fact]
    public async Task The_provider_spend_has_its_own_route_and_the_caller_cannot_choose_a_project()
    {
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IAiProjectCosts>(new ProjectCosts())));
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, reader.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var response = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage/costs?month=2025-03&project=other", Ct);
        Assert.Equal("2025-03", response.GetProperty("month").GetString());
        var costs = response.GetProperty("providerCosts");
        Assert.Equal(2, costs.GetArrayLength());
        Assert.Equal(0.0019475m, costs[0].GetProperty("amountUsd").GetDecimal());
        Assert.Equal("OpenRouter", costs[1].GetProperty("provider").GetString());
        Assert.Equal(0m, costs[1].GetProperty("amountUsd").GetDecimal());
        var unavailable = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage/costs?month=2025-04", Ct);
        Assert.Equal(JsonValueKind.Null, unavailable.GetProperty("providerCosts")[0].GetProperty("amountUsd").ValueKind);
        Assert.Equal(0.0182m, unavailable.GetProperty("providerCosts")[1].GetProperty("amountUsd").GetDecimal());
    }

    [Fact]
    public async Task The_month_by_model_does_not_wait_for_the_billing_service()
    {
        // AB-441: the billing service sleeps with no replica and takes about 21 s to wake; the table comes from the base alone.
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IAiProjectCosts>(new SleepingCosts())));
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, reader.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        var response = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage?month=2025-03", timeout.Token);

        Assert.True(response.TryGetProperty("models", out _));
        Assert.False(response.TryGetProperty("providerCosts", out _));
        Assert.False(response.TryGetProperty("openAiProjectCost", out _));
    }

    private sealed class ProjectCosts : IAiProjectCosts
    {
        public Task<IReadOnlyList<AiProjectCostResponse>?> ReadAsync(string month, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiProjectCostResponse>?>([
                new("OpenAI", month == "2025-03" ? 0.0019475m : null, MidMarch2025),
                new("OpenRouter", month == "2025-03" ? 0 : 0.0182m, MidMarch2025),
            ]);
    }

    private sealed class SleepingCosts : IAiProjectCosts
    {
        public async Task<IReadOnlyList<AiProjectCostResponse>?> ReadAsync(string month, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        }
    }

    [Theory]
    [InlineData("GET", "/api/ai/connection/workload")]
    [InlineData("GET", "/api/ai/usage?month=2025-03")]
    [InlineData("GET", "/api/ai/usage/costs?month=2025-03")]
    [InlineData("PUT", "/api/ai/usage/prices")]
    public async Task Every_route_requires_a_session_and_the_module_permissions(string method, string path)
    {
        using var client = factory.CreateClient();
        using var anonymous = await client.SendAsync(Request(method, path), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var tokens = await client.LoginAsync(factory, TestEmails.Unique("ai-usage-no-permission"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var denied = await client.SendAsync(Request(method, path), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Whoever_sees_the_configuration_sees_the_usage_and_only_whoever_manages_it_loads_prices()
    {
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        using var read = await reader.GetAsync("/api/ai/usage?month=2025-03", Ct);
        using var write = await reader.PutAsJsonAsync("/api/ai/usage/prices", Price(Model("denied"), 1m, 1m, null, null), Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    [Theory]
    [InlineData("/api/ai/usage", "03/2025")]
    [InlineData("/api/ai/usage", "9999-12")]
    [InlineData("/api/ai/usage", "")]
    [InlineData("/api/ai/usage/costs", "03/2025")]
    [InlineData("/api/ai/usage/costs", "")]
    public async Task A_month_that_is_not_a_usable_year_dash_month_is_rejected(string path, string month)
    {
        using var client = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var response = await client.GetAsync($"{path}?month={month}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ReadJsonAsync()).GetProperty("errors").TryGetProperty("month", out _));
    }

    [Fact]
    public async Task The_month_adds_the_kept_usage_and_the_live_turns_that_reached_the_provider_with_their_estimated_cost()
    {
        var text = Model("text");
        var audio = Model("audio");
        await SeedAsync(
            Turn(text, MidMarch2025, 1_500_000, 60_000),
            Turn(text, MidMarch2025.AddDays(5), 500_000, 40_000),
            Turn(text, new DateTime(2025, 4, 15, 12, 0, 0, DateTimeKind.Utc), 9_000_000, 9_000),
            Turn(text, MidMarch2025, null, null, reachProvider: false),
            Turn(audio, MidMarch2025, null, null, audioSeconds: 90m));
        await factory.InTransactionAsync(services =>
        {
            var kept = AiUsageMonth.Create(new DateOnly(2025, 3, 1), AiProvider.OpenAI, text);
            kept.Add(3, 1, 1_000_000, null, null);
            services.GetRequiredService<ApplicationDbContext>().Add(kept);
            return Task.CompletedTask;
        });
        using var client = await OperatorAsync(ArtificialIntelligencePermissions.All);
        using var priced = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(text, 1.25m, 10m, null, null), Ct);
        Assert.Equal(HttpStatusCode.OK, priced.StatusCode);

        using var response = await client.GetAsync("/api/ai/usage?month=2025-03", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("2025-03", body.GetProperty("month").GetString());
        var models = body.GetProperty("models").EnumerateArray().ToArray();
        var textRow = models.Single(row => row.GetProperty("model").GetString() == text);
        Assert.Equal("OpenAI", textRow.GetProperty("provider").GetString());
        Assert.Equal(5, textRow.GetProperty("requests").GetInt64());
        Assert.Equal(1, textRow.GetProperty("unknownUsageRequests").GetInt64());
        Assert.Equal(3_000_000, textRow.GetProperty("inputTokens").GetInt64());
        Assert.Equal(100_000, textRow.GetProperty("outputTokens").GetInt64());
        Assert.Equal(JsonValueKind.Null, textRow.GetProperty("audioSeconds").ValueKind);
        Assert.Equal(1, textRow.GetProperty("price").GetProperty("revision").GetInt64());
        // 3 × 1.25 + 0.1 × 10
        Assert.Equal(4.75m, textRow.GetProperty("estimatedCostUsd").GetDecimal());
        var audioRow = models.Single(row => row.GetProperty("model").GetString() == audio);
        Assert.Equal(JsonValueKind.Null, audioRow.GetProperty("inputTokens").ValueKind);
        Assert.Equal(90m, audioRow.GetProperty("audioSeconds").GetDecimal());
        Assert.Equal(JsonValueKind.Null, audioRow.GetProperty("price").ValueKind);
        Assert.Equal(JsonValueKind.Null, audioRow.GetProperty("estimatedCostUsd").ValueKind);
        Assert.True(body.GetProperty("unpricedModels").GetInt32() >= 1);
        Assert.True(body.GetProperty("totalEstimatedCostUsd").GetDecimal() >= 4.75m);
    }

    [Fact]
    public async Task A_selective_month_uses_the_usage_index_for_live_turns()
    {
        var start = new DateTime(2023, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var model = Model("indexed");
        var oldTurns = Enumerable.Range(1, 2_000).Select(offset => Turn(model, start.AddMonths(-2).AddMinutes(offset), 10, 20));
        await SeedAsync([.. oldTurns, Turn(model, start.AddDays(1), 30, 40)]);

        CapturedSqlCommand aggregate;
        using (var sql = factory.CaptureSqlCommands())
        {
            var usage = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IAiUsageReader>()
                .ListMonthAsync(DateOnly.FromDateTime(start), start, start.AddMonths(1), Ct));
            Assert.Equal(1, Assert.Single(usage, item => item.Model == model).Requests);
            aggregate = Assert.Single(sql.Commands, command => command.CommandText.Contains("AiAssistantTurns", StringComparison.Ordinal));
        }
        await factory.ExecuteDbContextAsync(async db =>
        {
            await ExplainPlanAssert.AssertNoSeqScanAsync(db, aggregate, "AiAssistantTurns", Ct);
            return true;
        });
    }

    [Fact]
    public async Task Prices_are_loaded_once_and_then_changed_with_their_revision()
    {
        var model = Model("prices");
        using var client = await OperatorAsync(ArtificialIntelligencePermissions.All);

        using var created = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(model, 1.25m, 10m, null, null), Ct);
        using var createdAgain = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(model, 2m, 10m, null, null), Ct);
        using var updated = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(model, 2m, null, 0.006m, 1), Ct);
        using var stale = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(model, 3m, null, null, 1), Ct);
        using var invalid = await client.PutAsJsonAsync("/api/ai/usage/prices", Price(model, -1m, 1000.5m, null, 2), Ct);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(1, (await created.ReadJsonAsync()).GetProperty("revision").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, createdAgain.StatusCode);
        Assert.Equal("Ai.ModelPrice.RevisionConflict", (await createdAgain.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var saved = await updated.ReadJsonAsync();
        Assert.Equal(2, saved.GetProperty("revision").GetInt64());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("outputUsdPerMillion").ValueKind);
        Assert.Equal(0.006m, saved.GetProperty("audioUsdPerMinute").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await invalid.ReadJsonAsync()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("inputUsdPerMillion", out _));
        Assert.True(errors.TryGetProperty("outputUsdPerMillion", out _));
    }

    [Fact]
    public async Task Workload_estimate_returns_recent_complete_month_consultation_averages_and_cached_catalog_tariffs()
    {
        var fixedNow = new DateTimeOffset(2028, 7, 15, 15, 0, 0, TimeSpan.Zero);
        var june = new DateTime(2028, 6, 10, 14, 0, 0, DateTimeKind.Utc);
        var textModel = Model("workload");
        var audioModel = Model("workload-audio");
        await SeedAsync(
            MultiStepTurn(textModel, june, steps: 2, input: 12_000, output: 1_200, cachedInput: 6_000),
            MultiStepTurn(textModel, june.AddDays(4), steps: 4, input: 18_000, output: 1_800, cachedInput: 6_000),
            Turn(audioModel, june.AddDays(5), null, null, audioSeconds: 60m));
        var tariffClient = new TariffCatalogClient();
        await using var app = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Caching:KeyPrefix", "ai-workload-" + Guid.NewGuid().ToString("N"))
            .ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(new FixedClock(fixedNow));
                services.AddSingleton<ILlmClient>(tariffClient);
            }));
        using var reader = await OperatorAsync([ArtificialIntelligencePermissions.Read]);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, reader.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));

        var first = await client.GetFromJsonAsync<JsonElement>("/api/ai/connection/workload", Ct);
        var second = await client.GetFromJsonAsync<JsonElement>("/api/ai/connection/workload", Ct);

        Assert.Equal(1, tariffClient.Calls);
        Assert.Equal(first.GetRawText(), second.GetRawText());
        var summary = first.GetProperty("workload");
        Assert.True(summary.GetProperty("hasSufficientData").GetBoolean());
        Assert.False(summary.GetProperty("limitedSample").GetBoolean());
        Assert.Equal("2028-06", summary.GetProperty("sampleMonth").GetString());
        Assert.Equal(30, summary.GetProperty("sampleDays").GetInt32());
        Assert.Equal(2, summary.GetProperty("totalConsultations").GetInt64());
        Assert.Equal(2m, summary.GetProperty("projectedMonthlyConsultations").GetDecimal());
        Assert.Equal(15_000m, summary.GetProperty("averageInputTokensPerConsultation").GetDecimal());
        Assert.Equal(1_500m, summary.GetProperty("averageOutputTokensPerConsultation").GetDecimal());
        Assert.Equal(6_000m, summary.GetProperty("averageCachedInputTokensPerConsultation").GetDecimal());
        Assert.Equal(3m, summary.GetProperty("averageProviderCallsPerConsultation").GetDecimal());
        var tariff = Assert.Single(first.GetProperty("tariffs").EnumerateArray());
        Assert.Equal("openai/gpt-4.1-mini", tariff.GetProperty("id").GetString());
        Assert.Equal(0.4m, tariff.GetProperty("pricing").GetProperty("inputUsdPerMillion").GetDecimal());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TariffCatalogClient : ILlmClient
    {
        public int Calls;
        public Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(ArquitecturaBase.Domain.Results.Result.Success(new AiModelCatalog(true,
            [
                new("openai/gpt-4.1-mini", "GPT-4.1 Mini")
                {
                    CanonicalSlug = "openai/gpt-4.1-mini-2025-04-14",
                    Pricing = new(0.4m, 1.6m, 0.1m, null, null),
                },
            ])));
        }
    }

    private static (AiConversation Conversation, AiAssistantTurn Turn) MultiStepTurn(string model, DateTime submittedAtUtc,
        int steps, long input, long output, long? cachedInput)
    {
        var conversation = AiConversation.Create(Guid.NewGuid(), submittedAtUtc);
        var turn = AiAssistantTurn.Create(conversation.OwnerUserId, conversation.Id, Guid.NewGuid(), 1, "protected-question", "es", "UTC",
            AiProvider.OpenAI, model, 1, submittedAtUtc, submittedAtUtc.AddDays(30));
        Assert.True(turn.SealExecutionProfile("{}", isTechnical: false).IsSuccess);
        Assert.True(turn.Claim(Guid.NewGuid(), submittedAtUtc.AddMinutes(2)).IsSuccess);
        for (var step = 0; step < steps; step++)
        {
            Assert.True(turn.BeginProviderStep(turn.Fence, submittedAtUtc.AddSeconds(step + 1), 10).IsSuccess);
            turn.RecordUsage(step == 0 ? input : 0, step == 0 ? output : 0, cachedInputTokens: step == 0 ? cachedInput : null);
        }
        Assert.True(turn.Complete(turn.Fence, "a", "[]", submittedAtUtc.AddSeconds(steps + 1)).IsSuccess);
        return (conversation, turn);
    }

    private static string Model(string kind) => $"fictional-{kind}-{Guid.NewGuid():N}"[..40];

    private static object Price(string model, decimal? input, decimal? output, decimal? audio, long? revision) => new
    {
        provider = "OpenAI", model, inputUsdPerMillion = input, outputUsdPerMillion = output, audioUsdPerMinute = audio, revision,
    };

    private static HttpRequestMessage Request(string method, string path) =>
        new(new HttpMethod(method), path) { Content = method == "GET" ? null : JsonContent.Create(new { }) };

    private static (AiConversation Conversation, AiAssistantTurn Turn) Turn(string model, DateTime submittedAtUtc, long? input, long? output,
        decimal? audioSeconds = null, bool reachProvider = true)
    {
        var conversation = AiConversation.Create(Guid.NewGuid(), submittedAtUtc);
        var turn = AiAssistantTurn.Create(conversation.OwnerUserId, conversation.Id, Guid.NewGuid(), 1, "protected-question", "es", "UTC",
            AiProvider.OpenAI, model, 1, submittedAtUtc, submittedAtUtc.AddDays(30));
        // Closed, so they do not hold the installation's places in the base the collection shares: the usage counts what reached the
        // provider whatever its state.
        if (reachProvider)
        {
            Assert.True(turn.Claim(Guid.NewGuid(), submittedAtUtc.AddMinutes(2)).IsSuccess);
            Assert.True(turn.BeginProviderStep(turn.Fence, submittedAtUtc.AddSeconds(1), 5).IsSuccess);
            turn.RecordUsage(input, output, audioSeconds);
            Assert.True(turn.Fail(turn.Fence, AiAssistantErrors.ProviderRejected.Code, false, submittedAtUtc.AddSeconds(2)).IsSuccess);
        }
        else turn.RequestCancellation(submittedAtUtc.AddSeconds(1));
        return (conversation, turn);
    }

    private Task SeedAsync(params (AiConversation Conversation, AiAssistantTurn Turn)[] rows) =>
        factory.InTransactionAsync(services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            foreach (var (conversation, turn) in rows) db.AddRange(conversation, turn);
            return Task.CompletedTask;
        });

    private async Task<HttpClient> OperatorAsync(IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var roles = services.GetRequiredService<IRoleRepository>();
            var name = "ai-usage-" + Guid.NewGuid().ToString("N");
            await roles.CreateAsync(name, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("ai-usage-operator")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [name], Ct);
            return user.Id;
        });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return client;
    }
}
