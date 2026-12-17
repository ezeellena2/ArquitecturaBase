using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

[Collection(ApiTestGroup.Name)]
public sealed class SqlMcpHomeTests(ApiFactory factory)
{
    private const string Turns = "/api/ai/assistant/turns";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Home_reads_a_verified_source_and_returns_evidence_without_exposing_physical_fields()
    {
        var assistant = ApiTestModules.All.SingleOrDefault(m => m.Routes.Contains($"POST {Turns}", StringComparer.Ordinal));
        Assert.SkipUnless(assistant is not null, "This composition test requires the optional assistant.");
        var database = factory.NewDatabaseConnectionString("count_home");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        using var provider = new CountProvider();
        var counter = new Counter();
        var source = Guid.Empty;
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", database);
            assistant!.EnableBackgroundProcessing(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("AiAssistantOpenAI").ConfigurePrimaryHttpMessageHandler(() => provider);
                services.Replace(ServiceDescriptor.Singleton<ISqlMcpCounter>(counter));
                services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(counter));
                services.AddSingleton<Microsoft.Extensions.Options.IOptionsMonitor<SqlMcpCatalog>>(
                    new SourceOptions(() => source));
            });
        });
        await host.Services.SeedDatabaseAsync(Ct);
        using var client = host.CreateClient();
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
        source = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        var path = "/api/external-databases/" + source;
        using var verified = await client.PostAsync(path + "/test", null, Ct);
        verified.EnsureSuccessStatusCode();
        var requestId = Guid.NewGuid();
        using var submitted = await client.PostAsJsonAsync(Turns, new { requestId, question = "How many people in area 3?",
            expectedConnectionRevision = revision }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var wait = Stopwatch.StartNew();
        JsonElement turn;
        do
        {
            await Task.Delay(150, Ct);
            using var response = await client.GetAsync(Turns + "/" + requestId, Ct);
            turn = await response.ReadJsonAsync();
        } while (turn.GetProperty("state").GetString() is "pending" or "running" && wait.Elapsed.TotalSeconds < 45);
        Assert.Equal("completed", turn.GetProperty("state").GetString());
        Assert.Equal("external.count", Assert.Single(turn.GetProperty("evidences").EnumerateArray()).GetProperty("sourceId").GetString());
        Assert.Equal(1, counter.Calls);
        Assert.True(provider.SawEvidence);
    }

    private sealed class SourceOptions(Func<Guid> id) : Microsoft.Extensions.Options.IOptionsMonitor<SqlMcpCatalog>
    {
        public SqlMcpCatalog CurrentValue => new()
        {
            Enabled = id() != Guid.Empty, ConnectionId = id(), Schema = "dbo", Table = "People", Key = "Id", Label = "People",
            Description = "Count people by area", Filters = new() { ["Area"] = "RegionId" }
        };
        public SqlMcpCatalog Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<SqlMcpCatalog, string?> listener) => null;
    }

    private sealed class Counter : ISqlMcpCounter, IExternalDatabaseTester
    {
        public int Calls { get; private set; }
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
        public Task<long?> CountAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpCountRequest request, CancellationToken cancellationToken)
        {
            Assert.Equal(source.Id, catalog.ConnectionId);
            Assert.Equal("Area", request.Field);
            Assert.Equal(3, request.Value);
            Calls++;
            return Task.FromResult<long?>(2);
        }
    }

    private sealed class CountProvider : HttpMessageHandler
    {
        public bool SawEvidence { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
            var root = json.RootElement;
            var output = root.GetProperty("input").EnumerateArray().SingleOrDefault(item =>
                item.TryGetProperty("type", out var type) && type.GetString() == "function_call_output");
            if (output.ValueKind == JsonValueKind.Undefined)
            {
                Assert.Contains(root.GetProperty("tools").EnumerateArray(), tool => tool.GetProperty("name").GetString() == "sql_count");
                Assert.DoesNotContain("RegionId", root.GetRawText(), StringComparison.Ordinal);
                return Reply("sql_count", """{"field":"Area","value":3}""");
            }
            using var content = JsonDocument.Parse(output.GetProperty("output").GetString()!);
            var payload = content.RootElement.GetProperty("payload");
            Assert.Contains("Area = 3", payload.GetProperty("text").GetString(), StringComparison.Ordinal);
            SawEvidence = true;
            return Reply("assistant_answer", JsonSerializer.Serialize(new
            {
                kind = "answer", text = "There are 2 people.", evidenceIds = new[] { payload.GetProperty("evidenceId").GetGuid() },
                proposalId = (Guid?)null
            }));
        }

        private static HttpResponseMessage Reply(string name, string arguments) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                status = "completed", output = new[] { new { type = "function_call", call_id = name, name, arguments, status = "completed" } },
                usage = new { input_tokens = 10, output_tokens = 2 }
            })
        };
    }
}
