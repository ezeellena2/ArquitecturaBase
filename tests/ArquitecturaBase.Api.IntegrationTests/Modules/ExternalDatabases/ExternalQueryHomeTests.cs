using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.ValueObjects;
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
public sealed class ExternalQueryHomeTests(ApiFactory factory)
{
    private const string Wording = "En esa zona hay 42 personas registradas.";
    private const string Turns = "/api/ai/assistant/turns";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Both_channels_answer_from_the_verified_connection_using_the_providers_own_words(bool personal)
    {
        var assistant = ApiTestModules.All.SingleOrDefault(m => m.Routes.Contains($"POST {Turns}", StringComparer.Ordinal));
        Assert.SkipUnless(assistant is not null, "This composition test requires the optional assistant.");
        var database = factory.NewDatabaseConnectionString("count_home");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        using var provider = new QueryProvider();
        var counter = new QueryReader();
        var source = Guid.Empty;
        await using var host = factory.WithWebHostBuilder(builder =>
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
        if (personal)
        {
            using var other = await client.PostAsJsonAsync("/api/external-databases", new
            {
                code = "other", name = "Other source", password = "fictional", host = "127.0.0.1", port = 14331,
                databaseName = "other", sqlUserName = "reader", tlsMode = "PinnedServerCertificate", isEnabled = true,
                serverCertificate = Convert.ToBase64String(TestServerCertificates.File(cert))
            }, Ct);
            other.EnsureSuccessStatusCode();
            var otherId = (await other.ReadJsonAsync()).GetProperty("id").GetGuid();
            using var tested = await client.PostAsync("/api/external-databases/" + otherId + "/test", null, Ct);
            tested.EnsureSuccessStatusCode();
            await CheckPersonalAsync(host.Services, provider);
            return;
        }
        Guid? conversationId = null;
        long? expectedRevision = null;
        for (var index = 0; index < 2; index++)
        {
            var requestId = Guid.NewGuid();
            using var submitted = await client.PostAsJsonAsync(Turns, new { requestId, conversationId, expectedRevision,
                question = index == 0 ? "How many people in area 3?" : "And now?",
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
            Assert.True(turn.GetProperty("state").GetString() == "completed", $"Observed {counter.Calls} reads. {provider.Trace}");
            Assert.Equal((index + 1) * 3, counter.Calls);
            conversationId = turn.GetProperty("conversationId").GetGuid();
            expectedRevision = turn.GetProperty("conversationRevision").GetInt64();
            Assert.Equal(Wording, turn.GetProperty("answer").GetProperty("text").GetString());
            Assert.DoesNotContain("SELECT", turn.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task CheckPersonalAsync(IServiceProvider services, QueryProvider provider)
    {
        await using var scope = services.CreateAsyncScope();
        var employee = await scope.ServiceProvider.GetRequiredService<IUserReader>()
            .FindByEmailAsync(Email.Create(ApiFactory.AdminEmail).Value, Ct);
        Assert.NotNull(employee);
        var context = new AssistantChannelContext("whatsapp-assistant", employee.Id, employee.Id, "es", "UTC",
            new([], []), [AssistantReadProposal.Reference], [new("assistant_proposal", 2)])
            { InteractionMode = AssistantInteractionMode.Assistant };
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var request = new AssistantOperationRequest(Guid.NewGuid(), context, "How many people in area 3 in fixture?", now, now.AddMinutes(10));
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
        Assert.Equal(Wording, answer.PersonalAnswer?.Text);
        var receipt = Assert.IsType<AssistantReadProposal>(answer.Proposal!.Payload);
        var owner = Assert.Single(scope.ServiceProvider.GetServices<IAssistantCapabilitySource>().OfType<IAssistantPersonalReadSource>());
        Assert.True(await owner.CanDeliverAsync(context, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context with { SubjectUserId = Guid.NewGuid() }, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context with { ChannelId = "whatsapp-manual", InteractionMode = AssistantInteractionMode.Manual }, receipt, Ct));
        Assert.False(await owner.CanDeliverAsync(context, receipt with { Revision = receipt.Revision + 1 }, Ct));
    }

    private sealed class QueryReader : IExternalQuerySession, IExternalDatabaseTester
    {
        private ExternalQueryState? captured;
        public int Calls { get; private set; }
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<IReadOnlyList<string>?> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> terms, CancellationToken cancellationToken)
        {
            Assert.Contains("People", terms);
            Assert.Equal("fixture", connection.Target.DatabaseName);
            captured = state;
            return Task.FromResult<IReadOnlyList<string>?>(["dbo.People"]);
        }

        public Task<IReadOnlyList<string>?> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> names, CancellationToken cancellationToken)
        {
            Assert.Same(captured, state);
            Assert.Contains("dbo.People", names);
            return Task.FromResult<IReadOnlyList<string>?>(["dbo.People (Area int)"]);
        }

        public Task<ExternalQueryResult?> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            string sql, CancellationToken cancellationToken)
        {
            Assert.Same(captured, state);
            Calls++;
            if (Calls % 3 == 1) return Task.FromResult<ExternalQueryResult?>(null);
            if (Calls % 3 == 2) return Task.FromResult<ExternalQueryResult?>(new(["Area"], [[3]], true));
            Assert.Contains("Area = 3", sql, StringComparison.Ordinal);
            return Task.FromResult<ExternalQueryResult?>(new(["People"], [[42]], false));
        }
    }

    private sealed class QueryProvider : HttpMessageHandler
    {
        public string Trace { get; private set; } = "";
        private int step;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
            var root = json.RootElement;
            var names = root.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray();
            Assert.DoesNotContain("People = 42", root.GetRawText(), StringComparison.Ordinal);
            Assert.True(step < 16);
            var input = root.GetProperty("input").GetRawText();
            Assert.DoesNotContain("connectionId", input, StringComparison.Ordinal);
            Assert.DoesNotContain(Wording, input, StringComparison.Ordinal);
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
                0 => """{"action":"search","source":"fixture","names":["People","areas","sales","inventory","orders","team"],"sql":""}""",
                1 => """{"action":"describe","names":["dbo.People"],"sql":""}""",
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
