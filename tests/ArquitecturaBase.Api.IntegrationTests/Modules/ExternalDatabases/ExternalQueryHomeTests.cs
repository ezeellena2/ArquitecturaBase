using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

[Collection(ApiTestGroup.Name)]
public sealed class ExternalQueryHomeTests(ApiFactory factory)
{
    private const string Wording = "En esa zona hay 42 personas registradas.";
    private const string Clarification = "¿Querés consultar fixture o local2?";
    private const string Offline = "No pude consultar la base en este momento.";
    private const string Empty = "No encontré personas en esa zona.";
    private const string Turns = "/api/ai/assistant/turns";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<WebApplicationFactory<Program>> QueryHostAsync(QueryProvider provider, QueryReader counter)
    {
        var assistant = ApiTestModules.All.SingleOrDefault(m => m.Routes.Contains($"POST {Turns}", StringComparer.Ordinal));
        Assert.SkipUnless(assistant is not null, "This composition test requires the optional assistant.");
        var database = factory.NewDatabaseConnectionString("count_home");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", database);
            assistant!.EnableBackgroundProcessing(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("AiAssistantOpenAI").ConfigurePrimaryHttpMessageHandler(() => provider);
                services.Replace(ServiceDescriptor.Singleton<IExternalQuerySession>(counter));
                services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(counter));
            });
        });
    }

    private async Task<long> ConfigureAsync(HttpClient client, bool secondSource)
    {
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var current = await client.GetAsync("/api/ai/connection", Ct);
        using var configured = await client.PutAsJsonAsync("/api/ai/connection", new
        {
            requestId = Guid.NewGuid(), provider = "OpenAI", model = "fictional-model", credentialChange = "Replace",
            apiKey = "fictional-assistant-key", enabled = true, expectedRevision = (await current.ReadJsonAsync()).GetProperty("revision").GetInt64()
        }, Ct);
        configured.EnsureSuccessStatusCode();
        var revision = (await configured.ReadJsonAsync()).GetProperty("connection").GetProperty("revision").GetInt64();
        var (certificate, key) = TestServerCertificates.Create();
        using var cert = certificate;
        using var signingKey = key;
        using var created = await client.PostAsJsonAsync("/api/external-databases", new
        {
            code = "fixture", name = "Test source", password = "fictional", host = "127.0.0.1", port = 14330,
            databaseName = "fixture", sqlUserName = "reader", tlsMode = "PinnedServerCertificate", isEnabled = true,
            serverCertificate = Convert.ToBase64String(TestServerCertificates.File(cert))
        }, Ct);
        created.EnsureSuccessStatusCode();
        var source = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        var path = "/api/external-databases/" + source;
        using var verified = await client.PostAsync(path + "/test", null, Ct);
        verified.EnsureSuccessStatusCode();
        if (secondSource)
        {
            using var other = await client.PostAsJsonAsync("/api/external-databases", new
            {
                code = "local2", name = "Other source", password = "fictional", host = "127.0.0.1", port = 14331,
                databaseName = "other", sqlUserName = "reader", tlsMode = "PinnedServerCertificate", isEnabled = true,
                serverCertificate = Convert.ToBase64String(TestServerCertificates.File(cert))
            }, Ct);
            other.EnsureSuccessStatusCode();
            var otherId = (await other.ReadJsonAsync()).GetProperty("id").GetGuid();
            using var tested = await client.PostAsync("/api/external-databases/" + otherId + "/test", null, Ct);
            tested.EnsureSuccessStatusCode();
        }
        return revision;
    }

    private static async Task<JsonElement> WaitForTurnAsync(HttpClient client, Guid requestId)
    {
        var wait = Stopwatch.StartNew();
        JsonElement turn;
        do
        {
            await Task.Delay(150, Ct);
            using var response = await client.GetAsync(Turns + "/" + requestId, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            turn = await response.ReadJsonAsync();
        } while (turn.GetProperty("state").GetString() is "pending" or "running" && wait.Elapsed.TotalSeconds < 45);
        return turn;
    }

    [Theory]
    [InlineData(false, Wording)]
    [InlineData(true, Wording)]
    [InlineData(false, Offline)]
    [InlineData(true, Offline)]
    [InlineData(false, Empty)]
    [InlineData(true, Empty)]
    [InlineData(false, Clarification)]
    [InlineData(true, Clarification)]
    public async Task Both_channels_answer_from_the_verified_connection_using_the_providers_own_words(bool personal, string expected)
    {
        using var provider = new QueryProvider(expected);
        var counter = new QueryReader(expected);
        await using var host = await QueryHostAsync(provider, counter);
        await host.Services.SeedDatabaseAsync(Ct);
        using var client = host.CreateClient();
        var revision = await ConfigureAsync(client, personal || expected == Clarification);
        if (personal)
        {
            await CheckPersonalAsync(host.Services, provider, counter, expected);
            Assert.Equal(expected switch { Clarification => 0, Wording => 3, _ => 1 }, counter.Calls);
            if (expected == Clarification)
            {
                Assert.Equal(0, counter.Searches);
                await CheckPersonalAsync(host.Services, provider, counter, Wording, "How many people in area 3 in local2?");
                Assert.Equal(3, counter.Calls);
            }
            return;
        }
        Guid? conversationId = null;
        long? expectedRevision = null;
        var turns = expected is Wording or Clarification ? 2 : 1;
        for (var index = 0; index < turns; index++)
        {
            var requestId = Guid.NewGuid();
            using var submitted = await client.PostAsJsonAsync(Turns, new { requestId, conversationId, expectedRevision,
                question = index == 0 ? "How many people in area 3?" : expected == Clarification ? "local2" : "And now?",
                expectedConnectionRevision = revision }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
            var turn = await WaitForTurnAsync(client, requestId);
            Assert.True(turn.GetProperty("state").GetString() == "completed", $"Observed {counter.Calls} reads. {provider.Trace}");
            Assert.Equal(expected switch { Clarification => index * 3, Wording => (index + 1) * 3, _ => 1 }, counter.Calls);
            if (expected == Clarification && index == 0) Assert.Equal(0, counter.Searches);
            conversationId = turn.GetProperty("conversationId").GetGuid();
            expectedRevision = turn.GetProperty("conversationRevision").GetInt64();
            Assert.Equal(index == 0 ? expected : Wording, turn.GetProperty("answer").GetProperty("text").GetString());
            Assert.DoesNotContain("SELECT", turn.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Turn_and_history_only_reveal_a_certificate_failure_while_the_owner_can_query()
    {
        using var provider = new QueryProvider(Offline);
        var counter = new QueryReader(Offline) { ChangedCertificate = true };
        await using var host = await QueryHostAsync(provider, counter);
        await host.Services.SeedDatabaseAsync(Ct);
        using var client = host.CreateClient();
        var revision = await ConfigureAsync(client, secondSource: false);
        var requestId = Guid.NewGuid();
        using var submitted = await client.PostAsJsonAsync(Turns, new
        {
            requestId, question = "How many people in area 3?", expectedConnectionRevision = revision
        }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var original = await WaitForTurnAsync(client, requestId);
        Assert.Equal("failed", original.GetProperty("state").GetString());
        var conversationId = original.GetProperty("conversationId").GetGuid();
        var code = ExternalDatabaseErrors.ServerCertificateMismatch.Code;
        const string detail = "El servidor SQL presentó otro certificado.";
        Assert.Equal(code, original.GetProperty("failure").GetProperty("code").GetString());
        Assert.Equal(detail, original.GetProperty("failure").GetProperty("detail").GetString());
        var calls = (provider.Calls, counter.Tests, counter.Searches, counter.Descriptions, Queries: counter.Calls);
        Assert.Equal((3, 1, 1, 1, 1), calls);

        await CheckReadsAsync(true);
        await SetQueryPermissionAsync(host.Services, false);
        await CheckReadsAsync(false);
        await SetQueryPermissionAsync(host.Services, true);
        await CheckReadsAsync(true);
        Assert.Equal(calls, (provider.Calls, counter.Tests, counter.Searches, counter.Descriptions, counter.Calls));

        async Task CheckReadsAsync(bool allowed)
        {
            using var response = await client.GetAsync(Turns + "/" + requestId, Ct);
            using var history = await client.GetAsync($"/api/ai/assistant/conversations/{conversationId}/turns", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
            var result = await response.ReadJsonAsync();
            var page = await history.ReadJsonAsync();
            var item = Assert.Single(page.GetProperty("items").EnumerateArray());
            Assert.All(new[] { (result, result), (page, item) }, pair =>
            {
                var (body, turn) = pair;
                Assert.Equal(requestId, turn.GetProperty("requestId").GetGuid());
                Assert.Equal("failed", turn.GetProperty("state").GetString());
                Assert.Equal(allowed ? "allowed" : "blocked", turn.GetProperty("contentAccess").GetString());
                Assert.Equal(original.GetProperty("usage").GetRawText(), turn.GetProperty("usage").GetRawText());
                var failure = turn.GetProperty("failure");
                Assert.Equal("newAttempt", failure.GetProperty("recovery").GetString());
                if (allowed)
                {
                    Assert.Equal(original.GetProperty("question").GetString(), turn.GetProperty("question").GetString());
                    Assert.Equal(code, failure.GetProperty("code").GetString());
                    Assert.Equal(detail, failure.GetProperty("detail").GetString());
                    return;
                }
                Assert.Equal(JsonValueKind.Null, turn.GetProperty("question").ValueKind);
                Assert.DoesNotContain(code, body.GetRawText(), StringComparison.Ordinal);
                Assert.DoesNotContain("otro certificado", body.GetRawText(), StringComparison.Ordinal);
                Assert.Equal("Ai.Assistant.ContentBlocked", failure.GetProperty("code").GetString());
                Assert.NotEqual(detail, failure.GetProperty("detail").GetString());
            });
        }
    }

    private static async Task SetQueryPermissionAsync(IServiceProvider services, bool allowed)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var result = await provider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var role = await provider.GetRequiredService<IRoleReader>().FindByNameAsync(SystemRoles.Admin, ct);
            Assert.NotNull(role);
            var permissions = role.Permissions.ToHashSet(StringComparer.Ordinal);
            Assert.True(allowed ? permissions.Add(ExternalDatabasesPermissions.Query) : permissions.Remove(ExternalDatabasesPermissions.Query));
            await provider.GetRequiredService<IRoleRepository>().UpdateAsync(role.Id, role.Name, role.Description, permissions, ct);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(result.IsSuccess);
    }

    private static async Task CheckPersonalAsync(IServiceProvider services, QueryProvider provider, QueryReader counter, string expected, string? followUp = null)
    {
        await using var scope = services.CreateAsyncScope();
        var employee = await scope.ServiceProvider.GetRequiredService<IUserReader>()
            .FindByEmailAsync(Email.Create(ApiFactory.AdminEmail).Value, Ct);
        Assert.NotNull(employee);
        // This synthetic channel has no agent configuration. The real channel supplies its own offer and execution checks.
        var context = new AssistantChannelContext("fixture-assistant", employee.Id, employee.Id, "es", "UTC",
            new([], []), [AssistantReadProposal.Reference], [new("assistant_proposal", 2)])
            { InteractionMode = AssistantInteractionMode.Assistant };
        // Even a valid search by the same account must stop before reaching the source if the channel omitted the tool.
        if (expected == Wording && followUp is null)
        {
            var executor = services.GetRequiredService<IAssistantCapabilityExecutor>();
            var denied = await executor.ExecuteAsync(new(Guid.NewGuid(), context with { AllowedCapabilities = [] }, AssistantReadProposal.Reference,
                """{"action":"search","source":"fixture","names":["People"],"sql":""}""", []) { ExecutionState = new() }, Ct);
            Assert.Equal(ExternalDatabaseErrors.Unavailable, denied.Error);
            Assert.Equal((0, 0, 0), (counter.Searches, counter.Descriptions, counter.Calls));
        }
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var question = followUp ?? (expected == Clarification ? "How many people in area 3?" : "How many people in area 3 in fixture?");
        var request = new AssistantOperationRequest(Guid.NewGuid(), context, question, now, now.AddMinutes(10));
        var submitted = await scope.ServiceProvider.GetRequiredService<IAssistantOperations>().SubmitAsync(request, Ct);
        Assert.True(submitted.IsSuccess, submitted.IsFailure ? submitted.Error.Code : null);
        var wait = Stopwatch.StartNew();
        AssistantOperationResponse answer;
        do
        {
            await Task.Delay(150, Ct);
            await using var poll = services.CreateAsyncScope();
            var result = await poll.ServiceProvider.GetRequiredService<IAssistantOperations>().GetAsync(context, request.RequestId, Ct);
            Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
            answer = result.Value;
        } while (answer.State is "pending" or "running" && wait.Elapsed.TotalSeconds < 45);
        Assert.True(answer.State == "completed", $"{answer.State} {answer.FailureCode} {provider.Trace}");
        Assert.Equal(expected, answer.PersonalAnswer?.Text);
        var receipt = Assert.IsType<AssistantReadProposal>(answer.Proposal!.Payload);
        var owner = Assert.Single(scope.ServiceProvider.GetServices<IAssistantCapabilitySource>().OfType<IAssistantPersonalReadSource>());
        Assert.True(await owner.CanDeliverAsync(context, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context with { SubjectUserId = Guid.NewGuid() }, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context with { ChannelId = "fixture-manual", InteractionMode = AssistantInteractionMode.Manual }, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context with { AllowedCapabilities = [] }, receipt, Ct));
        if (expected == Clarification)
        {
            Assert.Equal(["fixture", "local2"], receipt.Metadata);
            Assert.False(await owner.CanDeliverAsync(context, receipt with { Metadata = ["fixture", "unknown"] }, Ct));
            var unprivileged = Guid.NewGuid();
            var denied = context with { ActorUserId = unprivileged, SubjectUserId = unprivileged };
            Assert.False(await owner.CanDeliverAsync(denied, receipt, Ct));
            var attempt = await owner.ExecuteAsync(new(Guid.NewGuid(), denied, AssistantReadProposal.Reference,
                """{"action":"clarify","source":"","names":[],"sql":""}""", []) { ExecutionState = new() }, Ct);
            Assert.True(attempt.IsFailure);
        }
        else Assert.False(await owner.CanDeliverAsync(context, receipt with { Revision = receipt.Revision + 1 }, Ct));
    }

    [Theory]
    [InlineData(true, "search", true)]
    [InlineData(false, "search", true)]
    [InlineData(false, "describe", true)]
    [InlineData(false, "query", true)]
    [InlineData(true, "search", false)]
    [InlineData(false, "query", false)]
    public async Task Only_a_changed_pin_reaches_the_executor_as_a_certificate_mismatch(bool expired, string action, bool pinned)
    {
        await using var server = new FakeTdsServer(new());
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var fixture = new QueryReader(Wording);
        // Only the original successful check and preceding metadata are simulated. The failing step uses SqlClient.
        var preparing = true;
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ExternalDatabases:AllowedLocalTunnelPortRange", $"{server.Port}-{server.Port}")
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                services.Replace(ServiceDescriptor.Scoped<IExternalDatabaseTester>(provider =>
                    preparing ? fixture : provider.GetRequiredService<SqlClientExternalDatabaseConnector>()));
                services.Replace(ServiceDescriptor.Scoped<IExternalQuerySession>(provider =>
                    preparing || expired ? fixture : ActivatorUtilities.CreateInstance<SqlClientExternalQuerySession>(provider)));
            }));
        await using var setup = host.Services.CreateAsyncScope();
        var code = "tls-" + Guid.NewGuid().ToString("N");
        var actor = await CreateReaderAsync(code);
        var (certificate, key) = TestServerCertificates.Create();
        using var cert = certificate;
        using var signingKey = key;
        var service = setup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var input = new SaveExternalDatabaseRequest(null, null, code, "Test source", "127.0.0.1", server.Port, "fixture",
            "reader", "fictional", pinned ? ExternalDatabaseTlsMode.PinnedServerCertificate : ExternalDatabaseTlsMode.Mandatory,
            null, 10, true, pinned ? Convert.ToBase64String(TestServerCertificates.File(cert)) : null);
        var id = (await service.SaveAsync(input, Ct)).Value.Id;
        var original = (await service.TestAsync(id, Ct)).Value;
        if (expired) clock.Advance(ExternalDatabaseConnection.ReadOnlyVerificationLifetime);

        var executor = host.Services.GetRequiredService<IAssistantCapabilityExecutor>();
        var state = new AssistantCapabilityExecutionState();
        var turn = Guid.NewGuid();
        var context = new AssistantChannelContext("home", actor, null, "es", "UTC", new([], []), [AssistantReadProposal.Reference], []);
        Task<Result<AssistantCapabilityResponse>> ExecuteAsync(string step, Guid user)
        {
            string[] names = step switch { "search" => ["People"], "describe" => ["dbo.People"], _ => [] };
            var sql = step == "query" ? "SELECT Area FROM dbo.People" : "";
            var json = JsonSerializer.Serialize(new { action = step, source = code, names, sql });
            return executor.ExecuteAsync(new(turn, context with { ActorUserId = user }, AssistantReadProposal.Reference, json, [])
                { ExecutionState = state }, Ct);
        }

        if (action != "search") Assert.Equal("metadata", (await ExecuteAsync("search", actor)).Value.State);
        if (action == "query") Assert.Equal("metadata", (await ExecuteAsync("describe", actor)).Value.State);
        preparing = false;
        Assert.Equal(ExternalDatabaseErrors.Unavailable, (await ExecuteAsync(action, Guid.NewGuid())).Error);
        var result = await ExecuteAsync(action, actor);
        await using var cleanup = host.Services.CreateAsyncScope();
        var latest = cleanup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var current = (await latest.GetAsync(id, Ct)).Value;
        Assert.True((await latest.DeleteAsync(id, current.Revision, Ct)).IsSuccess);
        Assert.Equal(0, server.Logins);
        Assert.Equal(original.Revision + (expired ? 1 : 0), current.Revision);
        if (expired)
        {
            Assert.Equal(0, fixture.Searches);
            Assert.Equal(ExternalDatabaseTestStatus.Failed, current.LastTestStatus);
            Assert.Equal((pinned ? ExternalDatabaseErrors.ServerCertificateMismatch : ExternalDatabaseErrors.Unavailable).Code,
                current.LastTestErrorCode);
        }
        else Assert.Equal(ExternalDatabaseTestStatus.Succeeded, current.LastTestStatus);

        if (pinned) Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch, result.Error);
        else if (expired) Assert.Equal(ExternalDatabaseErrors.Unavailable, result.Error);
        else Assert.Equal("unavailable", result.Value.State);
    }

    private Task<Guid> CreateReaderAsync(string code) =>
        factory.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<IRoleRepository>().CreateAsync(code, null, [ExternalDatabasesPermissions.Query], Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("race")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [code], Ct);
            return user.Id;
        });

    [Theory]
    [InlineData("matching")]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("edited")]
    [InlineData("disabled")]
    [InlineData("both-down")]
    [InlineData("winner-down")]
    [InlineData("pending-down")]
    [InlineData("winner-succeeded")]
    public async Task Overlapping_failed_renewals_report_only_a_confirmed_current_certificate_mismatch(string scenario)
    {
        var mismatch = ExternalDatabaseErrors.ServerCertificateMismatch;
        var unavailable = ExternalDatabaseErrors.Unavailable;
        var pendingError = scenario is "pending-down" or "both-down" ? unavailable : mismatch;
        var winningError = scenario is "winner-down" or "both-down" ? unavailable : mismatch;
        var probe = new PausedVerification(pendingError, scenario == "winner-succeeded" ? Result.Success() : winningError);
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var queries = new QueryReader(Wording);
        await using var host = RenewalHost(clock, probe, queries);
        await using var setup = host.Services.CreateAsyncScope();
        var input = PinnedConnection();
        var actor = await CreateReaderAsync(input.Code);
        var service = setup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var id = (await service.SaveAsync(input, Ct)).Value.Id;
        var original = (await service.TestAsync(id, Ct)).Value;
        clock.Advance(ExternalDatabaseConnection.ReadOnlyVerificationLifetime);

        var executor = host.Services.GetRequiredService<IAssistantCapabilityExecutor>();
        var context = new AssistantChannelContext("home", actor, null, "es", "UTC", new([], []), [AssistantReadProposal.Reference], []);
        var json = JsonSerializer.Serialize(new { action = "search", source = input.Code, names = new[] { "People" }, sql = "" });
        Task<Result<AssistantCapabilityResponse>> SearchAsync() =>
            executor.ExecuteAsync(new(Guid.NewGuid(), context, AssistantReadProposal.Reference, json, []) { ExecutionState = new() }, Ct);

        var pending = SearchAsync();
        var edited = scenario is "edited" or "disabled";
        try
        {
            await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            if (edited)
            {
                var edit = input with { Id = id, ExpectedRevision = original.Revision, Password = null,
                    CommandTimeoutSeconds = scenario == "edited" ? 15 : input.CommandTimeoutSeconds, IsEnabled = scenario != "disabled" };
                Assert.True((await service.SaveAsync(edit, Ct)).IsSuccess);
            }
            if (edited || scenario == "winner-succeeded")
                Assert.True((await service.TestAsync(id, Ct)).IsSuccess);
            else
                Assert.Equal(winningError, (await SearchAsync()).Error);

            if (scenario == "revoked")
                await factory.InTransactionAsync(services => services.GetRequiredService<IUserRepository>().SetRolesAsync(actor, [], Ct));
            if (scenario == "expired") clock.Advance(ExternalDatabaseConnection.ReadOnlyVerificationLifetime);
        }
        finally
        {
            probe.Release.TrySetResult();
        }

        var first = await pending;
        await using var cleanup = host.Services.CreateAsyncScope();
        var latest = cleanup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var current = (await latest.GetAsync(id, Ct)).Value;
        Assert.True((await latest.DeleteAsync(id, current.Revision, Ct)).IsSuccess);
        Assert.Equal(original.Revision + (edited ? 2 : 1), current.Revision);
        Assert.True(current.LastTestedAtUtc > original.LastTestedAtUtc);
        Assert.Equal(scenario == "winner-succeeded" ? ExternalDatabaseTestStatus.Succeeded : ExternalDatabaseTestStatus.Failed, current.LastTestStatus);
        Assert.Equal(scenario == "winner-succeeded" ? null : winningError.Code, current.LastTestErrorCode);
        Assert.Equal(2, probe.Renewals);
        Assert.Equal(0, queries.Searches);
        Assert.Equal(scenario == "matching" ? mismatch : unavailable, first.Error);
    }

    [Theory]
    [InlineData("question")]
    [InlineData("manual")]
    [InlineData("failed")]
    [InlineData("password")]
    [InlineData("port")]
    [InlineData("timeout")]
    public async Task An_expired_read_can_share_a_concurrent_success_only_for_the_original_configuration(string concurrent)
    {
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var probe = new PausedVerification(concurrent == "failed" ? ExternalDatabaseErrors.Unavailable : Result.Success(), Result.Success());
        var queries = new QueryReader(Wording);
        await using var host = RenewalHost(clock, probe, queries);
        await using var setup = host.Services.CreateAsyncScope();
        var input = PinnedConnection();
        var code = input.Code;
        var actor = await CreateReaderAsync(code);
        var service = setup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var id = (await service.SaveAsync(input, Ct)).Value.Id;
        var original = (await service.TestAsync(id, Ct)).Value;
        clock.Advance(ExternalDatabaseConnection.ReadOnlyVerificationLifetime);

        async Task<Result<AssistantCapabilityResponse>> SearchAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            var owner = Assert.Single(scope.ServiceProvider.GetServices<IAssistantCapabilitySource>().OfType<IAssistantPersonalReadSource>());
            var context = new AssistantChannelContext("home", actor, null, "es", "UTC",
                new([], []), [AssistantReadProposal.Reference], []);
            return await owner.ExecuteAsync(new(Guid.NewGuid(), context, AssistantReadProposal.Reference,
                JsonSerializer.Serialize(new { action = "search", source = code, names = new[] { "People" }, sql = "" }), [])
                { ExecutionState = new() }, Ct);
        }

        var pending = SearchAsync();
        var edited = concurrent is "password" or "port" or "timeout";
        try
        {
            await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            if (concurrent == "question")
            {
                var second = await SearchAsync();
                Assert.True(second.IsSuccess);
                Assert.Equal(original.Revision + 1, Assert.IsType<AssistantReadProposal>(second.Value.Payload).Revision);
            }
            else
            {
                if (edited)
                {
                    var edit = input with { Id = id, ExpectedRevision = original.Revision,
                        Port = concurrent == "port" ? 14331 : input.Port,
                        Password = concurrent == "timeout" ? null : "replacement",
                        CommandTimeoutSeconds = concurrent == "timeout" ? 15 : input.CommandTimeoutSeconds };
                    Assert.True((await service.SaveAsync(edit, Ct)).IsSuccess);
                }
                Assert.True((await service.TestAsync(id, Ct)).IsSuccess);
            }
        }
        finally
        {
            probe.Release.TrySetResult();
        }

        var first = await pending;
        await using var cleanup = host.Services.CreateAsyncScope();
        var latest = cleanup.ServiceProvider.GetRequiredService<IExternalDatabaseService>();
        var current = (await latest.GetAsync(id, Ct)).Value;
        Assert.Equal(original.Revision + (edited ? 2 : 1), current.Revision);
        // Selection may have raced the winning test before the other request even started its probe.
        var stale = await latest.TestAsync(id, Ct, original.Revision);
        Assert.True(stale.IsFailure);
        Assert.Equal(ExternalDatabaseErrors.RevisionConflict, stale.Error);
        Assert.True((await latest.DeleteAsync(id, current.Revision, Ct)).IsSuccess);
        if (edited || concurrent == "failed")
        {
            Assert.True(first.IsFailure);
            Assert.Equal(0, queries.Searches);
        }
        else
        {
            Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Code : null);
            Assert.Equal(current.Revision, Assert.IsType<AssistantReadProposal>(first.Value.Payload).Revision);
            Assert.Equal(concurrent == "question" ? 2 : 1, queries.Searches);
        }
    }

    private WebApplicationFactory<Program> RenewalHost(TimeProvider clock, PausedVerification probe, QueryReader queries) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton(clock));
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(probe));
            services.Replace(ServiceDescriptor.Singleton<IExternalQuerySession>(queries));
        }));

    private static SaveExternalDatabaseRequest PinnedConnection()
    {
        var (certificate, key) = TestServerCertificates.Create();
        using var cert = certificate;
        using var signingKey = key;
        return new(null, null, "race-" + Guid.NewGuid().ToString("N"), "Race", "127.0.0.1", 14330, "fixture",
            "reader", "fictional", ExternalDatabaseTlsMode.PinnedServerCertificate, null, 10, true,
            Convert.ToBase64String(TestServerCertificates.File(cert)));
    }

    private sealed class PausedVerification(Result pending, Result winner) : IExternalDatabaseTester
    {
        public int Renewals { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken)
        {
            if (connection.Revision == 1) return Result.Success();
            Renewals++;
            if (!Started.TrySetResult()) return winner;
            await Release.Task.WaitAsync(cancellationToken);
            return pending;
        }
    }

    private sealed class QueryReader(string expected) : IExternalQuerySession, IExternalDatabaseTester
    {
        private ExternalQueryState? captured;
        public bool ChangedCertificate { get; init; }
        public int Tests { get; private set; }
        public int Descriptions { get; private set; }
        public int Calls { get; private set; }
        public int Searches { get; private set; }
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken)
        {
            Tests++;
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<string>>> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> terms, CancellationToken cancellationToken)
        {
            Searches++;
            Assert.Contains("People", terms);
            Assert.Equal(expected == Clarification ? "other" : "fixture", connection.Target.DatabaseName);
            captured = state;
            return Task.FromResult(Result.Success<IReadOnlyList<string>>(["dbo.People"]));
        }

        public Task<Result<IReadOnlyList<string>>> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> names, CancellationToken cancellationToken)
        {
            Descriptions++;
            Assert.Same(captured, state);
            Assert.Equal(expected == Clarification ? "other" : "fixture", connection.Target.DatabaseName);
            Assert.Contains("dbo.People", names);
            state.Described.Add("dbo.People");
            return Task.FromResult(Result.Success<IReadOnlyList<string>>(["dbo.People (Area int)"]));
        }

        public Task<Result<ExternalQueryResult>> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            string sql, CancellationToken cancellationToken)
        {
            Assert.Same(captured, state);
            Assert.Equal(expected == Clarification ? "other" : "fixture", connection.Target.DatabaseName);
            Calls++;
            state.RetryHint = null;
            if (ChangedCertificate) return Task.FromResult(Result.Failure<ExternalQueryResult>(ExternalDatabaseErrors.ServerCertificateMismatch));
            if (expected == Offline) return Task.FromResult(Result.Failure<ExternalQueryResult>(ExternalDatabaseErrors.Unavailable));
            if (expected == Empty) return Task.FromResult(Result.Success(new ExternalQueryResult(["Area"], [], false)));
            if (Calls % 3 == 1)
            {
                state.RetryHint = "Retry after checking the described table, column names and aliases.";
                return Task.FromResult(Result.Failure<ExternalQueryResult>(ExternalDatabaseErrors.Unavailable));
            }
            if (Calls % 3 == 2) return Task.FromResult(Result.Success(new ExternalQueryResult(["Area"], [[3]], true)));
            Assert.Contains("Area = 3", sql, StringComparison.Ordinal);
            return Task.FromResult(Result.Success(new ExternalQueryResult(["People"], [[42]], false)));
        }
    }

    private sealed class QueryProvider(string expected) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string Trace { get; private set; } = "";
        private int step;
        private bool clarified;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
            var root = json.RootElement;
            var names = root.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray();
            Assert.DoesNotContain("People = 42", root.GetRawText(), StringComparison.Ordinal);
            Assert.True(step < 16);
            var input = root.GetProperty("input").GetRawText();
            Assert.DoesNotContain("connectionId", input, StringComparison.Ordinal);
            Assert.DoesNotContain(Wording, input, StringComparison.Ordinal);
            if (expected == Clarification && !clarified)
            {
                if (step++ == 0)
                {
                    Assert.Contains("local2", root.GetRawText(), StringComparison.Ordinal);
                    return Reply("business_query", """{"action":"clarify","source":"","names":[],"sql":""}""");
                }
                Assert.Equal(["business_answer"], names);
                if (step == 2)
                {
                    Assert.Contains("clarification", input, StringComparison.Ordinal);
                    Assert.Contains("local2", input, StringComparison.Ordinal);
                    return Reply("business_answer", JsonSerializer.Serialize(new { text = "Hay 42 ventas. ¿Consulto local2?" }));
                }
                Assert.Contains("retry", input, StringComparison.Ordinal);
                clarified = true;
                var question = Reply("business_answer", JsonSerializer.Serialize(new { text = Clarification }));
                step = 0;
                return question;
            }
            if (clarified && step == 0)
                Assert.Contains("How many people in area 3", root.GetRawText(), StringComparison.Ordinal);
            if (expected is Offline or Empty && step == 3)
            {
                Assert.Contains("business_answer", names);
                if (expected == Offline) Assert.DoesNotContain("business_query", names);
                Assert.Contains(expected == Offline ? "unavailable" : "complete", input, StringComparison.Ordinal);
                return Reply("business_answer", JsonSerializer.Serialize(new { text = expected }));
            }
            if (step % 8 == 7)
            {
                Assert.Contains("business_answer", names);
                Assert.All(names, n => Assert.True(n is "business_answer" or "business_query"));
                Assert.Equal("required", root.GetProperty("tool_choice").GetString());
                Assert.Contains("42", input, StringComparison.Ordinal);
                step++;
                return Reply("business_answer", JsonSerializer.Serialize(new { text = Wording }));
            }
            if (step == 8)
            {
                Assert.Contains("How many people in area 3?", root.GetRawText(), StringComparison.Ordinal);
                Assert.DoesNotContain("People = 42", input, StringComparison.Ordinal);
            }
            Trace += string.Join(",", names) + " / ";
            const string name = "business_query";
            Assert.Contains(name, names);
            if (step % 8 == 3) Assert.Contains("retry", input, StringComparison.OrdinalIgnoreCase);
            if (step % 8 == 5)
            {
                Assert.Contains("partial", input, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("business_answer", names);
                Assert.All(names, n => Assert.True(n is "business_answer" or "business_query"));
            }
            var arguments = (step++ % 8) switch
            {
                0 when clarified => """{"action":"search","source":"local2","names":["People"],"sql":""}""",
                0 => """{"action":"search","source":"fixture","names":["People","areas","sales","inventory","orders","team"],"sql":""}""",
                1 => """{"action":"describe","names":["dbo.People"],"sql":""}""",
                2 when expected is Offline or Empty => """{"action":"query","names":[],"sql":"SELECT Area FROM dbo.People"}""",
                2 => """{"action":"query","names":[],"sql":"SELECT Missing FROM dbo.People"}""",
                4 => """{"action":"query","source":"","names":[],"sql":"SELECT Area FROM dbo.People"}""",
                3 or 5 => """{"action":"describe","names":["dbo.People"],"sql":""}""",
                _ => """{"action":"query","names":["dbo.People"],"sql":"SELECT COUNT(*) AS People FROM dbo.People WHERE Area = 3"}""",
            };
            return Reply(name, arguments);
        }

        private HttpResponseMessage Reply(string name, string arguments) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                status = "completed", output = new[] { new { type = "function_call", call_id = name + step, name, arguments, status = "completed" } },
                usage = new { input_tokens = 10, output_tokens = 2 }
            })
        };
    }
}
