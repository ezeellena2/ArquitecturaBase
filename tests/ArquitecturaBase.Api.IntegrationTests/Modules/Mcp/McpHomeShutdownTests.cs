using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using McpQualification;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

[Collection(ApiTestGroup.Name)]
public sealed class McpHomeShutdownTests(ApiFactory factory)
{
    private const string Connections = "/api/mcp/connections";
    private const string Assistant = "/api/ai/assistant";
    private const string Description = "Read the approved synthetic report";
    private const string AssistantUse = "ai.assistant.use";
    private const string InternalSource = "users.summary";
    private const string InternalTool = "users_summary";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Restarting_without_Mcp_retires_the_approved_Home_tool_and_keeps_internal_reads_available()
    {
        var assistant = ApiTestModules.All.SingleOrDefault(module => module.Routes.Contains($"POST {Assistant}/turns", StringComparer.Ordinal));
        Assert.SkipUnless(assistant is not null, "The optional assistant must be installed for this composition test.");
        var database = factory.NewDatabaseConnectionString("mcp_home_shutdown");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        using var server = new McpMockServer();
        Guid readerId;
        Guid approvedToolId;
        string alias;
        long revision;
        JsonElement internalTurnBeforeShutdown;
        using var provider = new HomeProvider();

        await using (var enabled = StartHost(database, server, provider, assistant!, mcpEnabled: true))
        {
            await enabled.Services.SeedDatabaseAsync(Ct);
            using var admin = enabled.CreateClient();
            var tokens = await admin.LoginAsync(factory, ApiFactory.AdminEmail);
            admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            revision = await ConfigureAssistantAsync(admin);
            approvedToolId = await ApproveToolAsync(admin);
            readerId = await CreateOperatorAsync(enabled.Services, "Report reader", [McpPermissions.Read]);
            var otherId = await CreateOperatorAsync(enabled.Services, "Internal reader", []);
            using var reader = AsOperator(enabled, readerId);
            using var other = AsOperator(enabled, otherId);
            Assert.Contains(McpPermissions.Read, await PermissionsAsync(reader));

            AssertEvidence(await RunTurnAsync(reader, revision, "Read the synthetic report"), "mcp.tool");
            alias = Assert.Single(Tools(provider.Requests[0]), tool => tool.GetProperty("description").GetString() == Description)
                .GetProperty("name").GetString()!;
            Assert.Single(server.Methods, method => method == "tools/call");

            provider.ClearRequests();
            provider.ToolToCall = InternalTool;
            AssertEvidence(await RunTurnAsync(other, revision, "Count users"), InternalSource);
            Assert.DoesNotContain(Tools(provider.Requests[0]), tool => tool.GetProperty("name").GetString() == alias);

            provider.ClearRequests();
            internalTurnBeforeShutdown = await RunTurnAsync(reader, revision, "Count users");
            AssertEvidence(internalTurnBeforeShutdown, InternalSource);
            Assert.Contains(Tools(provider.Requests[0]), tool => tool.GetProperty("name").GetString() == alias);
        }

        var methodsBeforeShutdown = server.Methods.ToArray();
        using var afterRestart = new HomeProvider { ToolToCall = alias };
        await using var disabled = StartHost(database, server, afterRestart, assistant!, mcpEnabled: false);
        using var sameReader = AsOperator(disabled, readerId);
        using var missing = await sameReader.GetAsync(Connections, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);
        var permissions = await PermissionsAsync(sameReader);
        Assert.DoesNotContain(McpPermissions.Read, permissions);
        Assert.Contains(AssistantUse, permissions);

        await using (var scope = disabled.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tool = await db.Set<McpConnectionTool>().SingleAsync(row => row.Id == approvedToolId, Ct);
            Assert.Equal(McpToolState.Enabled, tool.State);
            Assert.Equal(McpPermissions.Read, tool.RequiredPermissionCode);
        }

        using var bootstrap = await sameReader.GetAsync(Assistant + "/bootstrap", Ct);
        Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
        Assert.Equal(revision, (await bootstrap.ReadJsonAsync()).GetProperty("connectionRevision").GetInt64());

        var rejected = await RunTurnAsync(sameReader, revision, "Read the synthetic report");
        var tools = Tools(Assert.Single(afterRestart.Requests));
        Assert.DoesNotContain(tools, tool => tool.GetProperty("name").GetString() == alias || tool.GetProperty("description").GetString() == Description);
        Assert.Contains(tools, tool => tool.GetProperty("name").GetString() == InternalTool);
        Assert.Equal("failed", rejected.GetProperty("state").GetString());
        Assert.Equal("Ai.Assistant.ToolRejected", rejected.GetProperty("failure").GetProperty("code").GetString());

        afterRestart.ToolToCall = InternalTool;
        var continued = await RunTurnAsync(sameReader, revision, "Count users again",
            internalTurnBeforeShutdown.GetProperty("conversationId").GetGuid(), internalTurnBeforeShutdown.GetProperty("conversationRevision").GetInt64());
        AssertEvidence(continued, InternalSource);
        Assert.Equal(2, continued.GetProperty("ordinal").GetInt32());
        Assert.Equal(methodsBeforeShutdown, server.Methods);
    }

    private WebApplicationFactory<Program> StartHost(string database, McpMockServer server, HomeProvider provider,
        IApiTestModule assistant, bool mcpEnabled) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting($"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", database)
            .UseSetting("Modules:Mcp:Enabled", mcpEnabled ? "true" : "false");
        assistant.EnableBackgroundProcessing(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient("AiAssistantOpenAI").ConfigurePrimaryHttpMessageHandler(() => provider);
            services.AddHttpClient(McpInfrastructureRegistration.ClientName).ConfigurePrimaryHttpMessageHandler(() => server);
        });
    });

    private static async Task<long> ConfigureAssistantAsync(HttpClient admin)
    {
        using var current = await admin.GetAsync("/api/ai/connection", Ct);
        current.EnsureSuccessStatusCode();
        using var configured = await admin.PutAsJsonAsync("/api/ai/connection", new
        {
            requestId = Guid.NewGuid(), provider = "OpenAI", model = "fictional-model", credentialChange = "Replace",
            apiKey = "fictional-assistant-key", enabled = true, expectedRevision = (await current.ReadJsonAsync()).GetProperty("revision").GetInt64(),
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        return (await configured.ReadJsonAsync()).GetProperty("connection").GetProperty("revision").GetInt64();
    }

    private static async Task<Guid> ApproveToolAsync(HttpClient admin)
    {
        using var created = await admin.PostAsJsonAsync(Connections, new
        {
            name = "Synthetic reports", url = "https://mcp.example.net/api", authMode = "None", isEnabled = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = Connections + "/" + (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        using var discovered = await admin.PostAsync(path + "/discover", null, Ct);
        Assert.Equal(HttpStatusCode.OK, discovered.StatusCode);
        var tool = Assert.Single((await discovered.ReadJsonAsync()).GetProperty("tools").EnumerateArray(),
            candidate => candidate.GetProperty("name").GetString() == McpMockServer.ToolName);
        var toolId = tool.GetProperty("id").GetGuid();
        using var approved = await admin.PutAsJsonAsync(path + "/tools/" + toolId, new
        {
            isEnabled = true, requiredPermissionCode = McpPermissions.Read, adminDescription = Description,
            expectedRevision = tool.GetProperty("revision").GetInt64(), schemaSha256 = tool.GetProperty("schemaSha256").GetString(),
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        return toolId;
    }

    private static async Task<Guid> CreateOperatorAsync(IServiceProvider host, string role, IReadOnlyCollection<string> extraPermissions)
    {
        await using var scope = host.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var result = await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null,
                [Permissions.Users.Read, AssistantUse, .. extraPermissions], ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("mcp-home")).Value, null, false, null, "en", ct);
            await users.SetRolesAsync(user.Id, [role], ct);
            return Result.Success(user.Id);
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private static HttpClient AsOperator(WebApplicationFactory<Program> host, Guid userId)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    private static async Task<string?[]> PermissionsAsync(HttpClient client)
    {
        using var profile = await client.GetAsync("/api/me", Ct);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        return (await profile.ReadJsonAsync()).GetProperty("permissions").EnumerateArray().Select(permission => permission.GetString()).ToArray();
    }

    private static async Task<JsonElement> RunTurnAsync(HttpClient client, long revision, string question,
        Guid? conversationId = null, long? expectedRevision = null)
    {
        var requestId = Guid.NewGuid();
        using var submitted = await client.PostAsJsonAsync(Assistant + "/turns", new
        {
            requestId, question, conversationId, expectedRevision, expectedConnectionRevision = revision,
        }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);

        var wait = Stopwatch.StartNew();
        do
        {
            using var turn = await client.GetAsync(Assistant + "/turns/" + requestId, Ct);
            Assert.Equal(HttpStatusCode.OK, turn.StatusCode);
            var body = await turn.ReadJsonAsync();
            if (body.GetProperty("state").GetString() is not ("pending" or "running")) return body;
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }
        while (wait.Elapsed < TimeSpan.FromSeconds(30));

        throw new TimeoutException("The Home turn did not finish.");
    }

    private static void AssertEvidence(JsonElement turn, string source)
    {
        Assert.Equal("completed", turn.GetProperty("state").GetString());
        Assert.Equal(source, Assert.Single(turn.GetProperty("evidences").EnumerateArray()).GetProperty("sourceId").GetString());
    }

    private static JsonElement.ArrayEnumerator Tools(JsonElement request) => request.GetProperty("tools").EnumerateArray();

    private sealed class HomeProvider : HttpMessageHandler
    {
        private readonly ConcurrentQueue<JsonElement> requests = new();
        public IReadOnlyList<JsonElement> Requests => [.. requests];
        public string? ToolToCall { get; set; }

        public void ClearRequests() => requests.Clear();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("https://api.openai.com/v1/responses", message.RequestUri?.AbsoluteUri);
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
            var request = json.RootElement.Clone();
            requests.Enqueue(request);
            var outputs = request.GetProperty("input").EnumerateArray()
                .Where(item => item.TryGetProperty("type", out var type) && type.GetString() == "function_call_output").ToArray();
            if (outputs.Length == 0)
            {
                var tool = ToolToCall ?? Assert.Single(Tools(request), tool => tool.GetProperty("description").GetString() == Description)
                    .GetProperty("name").GetString()!;
                var arguments = tool == InternalTool ? "{}" : """{"period":"week"}""";
                return Reply("read", tool, arguments);
            }

            using var content = JsonDocument.Parse(Assert.Single(outputs).GetProperty("output").GetString()!);
            var evidenceId = ToolToCall == InternalTool
                ? content.RootElement.GetProperty("evidence").GetProperty("id").GetGuid()
                : content.RootElement.GetProperty("payload").GetProperty("evidenceId").GetGuid();
            return Reply("answer", "assistant_answer", JsonSerializer.Serialize(new
            {
                kind = "answer", text = "The requested result is in the evidence.", evidenceIds = new[] { evidenceId }, proposalId = (Guid?)null,
            }));
        }

        private static HttpResponseMessage Reply(string callId, string name, string arguments) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                status = "completed", output = new[] { new { type = "function_call", call_id = callId, name, arguments, status = "completed" } },
                usage = new { input_tokens = 10, output_tokens = 2 },
            }),
        };
    }
}
