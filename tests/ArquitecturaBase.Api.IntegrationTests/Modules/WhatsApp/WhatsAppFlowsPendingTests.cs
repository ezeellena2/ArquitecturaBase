using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0050 (MW4): aceptar un Flow publica <see cref="Application.Modules.WhatsApp.Models.WhatsAppFlowsPending"/> en su unidad de trabajo;
/// con ambos módulos encendidos, publicar un formulario recorre BusinessForms → WhatsAppFlow (Create → Upload → Publish → Verify) y activa
/// la versión por señales neutrales sin acoplar módulos ni repetir un Create o Publish incierto en Meta.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppFlowsPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_committed_flow_operation_wakes_the_handler_and_a_rollback_does_not()
    {
        var probe = new FlowRoundProbe();
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock);
        await using var api = await IsolatedProbeApiAsync(probe, provider, clock);
        var actorId = await CreatePublisherAsync(api.Services);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                var operation = WhatsAppFlowOperation.Accept(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), actorId);
                operation.SealManifest([1, 2, 3]);
                scope.ServiceProvider.GetRequiredService<IWhatsAppFlowRepository>().Add(operation);
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        await AcceptNeutralFlowAsync(api.Services, actorId);
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task A_copy_that_starts_with_an_open_flow_operation_sends_its_notice()
    {
        var connection = factory.NewDatabaseConnectionString("wa_flow_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock);

        await using (var offline = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:WabaId", "222")
            .UseSetting("WhatsApp:ProcessFlowsInBackground", "false")
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(provider));
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
            })))
        {
            await offline.Services.SeedDatabaseAsync(Ct);
            var actorId = await CreatePublisherAsync(offline.Services);
            await AcceptNeutralFlowAsync(offline.Services, actorId);
            await TestFeatures.Messaging.DispatchProbe.CompleteNoticesBeforeRestartAsync(offline.Services, "whatsapp-flows", Ct);
        }

        var probe = new FlowRoundProbe();
        var started = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:WabaId", "222")
            .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(provider));
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowRoundService>(probe));
            }));
        await using var isolated = new IsolatedApi(started, connection);
        _ = started.Server;
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task Form_publication_traverses_channel_steps_via_rabbitmq_and_activates_without_repeating_an_uncertain_publish()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");

        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock) { PublishUncertainOnce = true };
        await using var api = await IsolatedCompositionApiAsync(provider, clock);
        var actorId = await CreatePublisherAsync(api.Services);
        using var client = api.CreateAuthenticatedClient(actorId);

        var (definitionId, recoveryPath, versionId) = await PostFormPublicationAsync(client, "Publicación reactiva");

        var state = await WaitForPublicationStateAsync(client, recoveryPath, ["Published", "Failed"]);
        Assert.Equal("Published", state);
        Assert.Equal(1, provider.Creates);
        Assert.Equal(1, provider.Uploads);
        Assert.Equal(1, provider.Publishes);

        using var detail = await client.GetAsync($"/api/forms/definitions/{definitionId}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var detailJson = await detail.ReadJsonAsync();
        Assert.Equal("Published", detailJson.GetProperty("publication").GetProperty("displayState").GetString());
        Assert.Equal(1, detailJson.GetProperty("publication").GetProperty("activeVersion").GetProperty("versionNumber").GetInt64());
        await using var scope = api.Services.CreateAsyncScope();
        var binding = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppFlowBinding>()
            .AsNoTracking()
            .SingleAsync(b => b.VersionId == versionId, Ct);
        Assert.Equal(WhatsAppFlowPublicationState.Published, binding.State);
    }

    [Fact]
    public async Task An_uncertain_flow_creation_is_inspected_without_creating_a_second_flow_and_surfaces_review_to_the_owner()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");

        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock) { CreateUncertainOnce = true };
        await using var api = await IsolatedCompositionApiAsync(provider, clock);
        var actorId = await CreatePublisherAsync(api.Services);
        using var client = api.CreateAuthenticatedClient(actorId);

        var (_, recoveryPath, _) = await PostFormPublicationAsync(client, "Creación incierta");

        using (var inspectionWait = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            inspectionWait.CancelAfter(Promptly);
            while (provider.UnknownCreationInspections < 1)
            {
                await Task.Delay(50, inspectionWait.Token);
            }
        }

        var state = await WaitForPublicationStateAsync(client, recoveryPath, ["Uncertain", "Published", "Failed"]);
        Assert.Equal("Uncertain", state);
        Assert.Equal(1, provider.Creates);
        Assert.True(provider.UnknownCreationInspections >= 1);
    }

    private async Task<IsolatedApi> IsolatedProbeApiAsync(FlowRoundProbe probe, CapturingFlowProvider provider, FakeTimeProvider clock)
    {
        var connection = factory.NewDatabaseConnectionString("wa_flow_pending");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:WabaId", "222")
            .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(provider));
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowRoundService>(probe));
            }));
        await api.Services.SeedDatabaseAsync(Ct);
        var startup = api.Services.GetServices<IHostedService>().OfType<WhatsAppFlowStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return new IsolatedApi(api, connection);
    }

    private async Task<IsolatedApi> IsolatedCompositionApiAsync(CapturingFlowProvider provider, FakeTimeProvider clock)
    {
        var connection = factory.NewDatabaseConnectionString("wa_flow_e2e");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var publicationDriver = factory.Services.GetRequiredService<IStructuredFormPublicationDriver>();
        var api = factory.WithWebHostBuilder(builder =>
        {
            publicationDriver.EnableBackgroundPublication(builder);
            builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:WabaId", "222")
                .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
                .ConfigureTestServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(provider));
                    services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProcessor>(sp =>
                        new ClockAdvancingFlowProcessor(sp.GetRequiredService<WhatsAppFlowProcessor>(), clock)));
                });
        });
        await api.Services.SeedDatabaseAsync(Ct);
        return new IsolatedApi(api, connection);
    }

    private static async Task<Guid> CreatePublisherAsync(IServiceProvider root)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid userId = Guid.Empty;
        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var role = "wa-flow-pending-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(
                role, null, ["formtemplates.read", "formtemplates.manage", "formtemplates.publish"], ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(role + "@example.test").Value, null, false, "Publicador", "es", ct);
            await users.SetRolesAsync(user.Id, [role], ct);
            userId = user.Id;
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
        return userId;
    }

    private static async Task AcceptNeutralFlowAsync(IServiceProvider root, Guid actorId)
    {
        var fieldId = Guid.NewGuid();
        var snapshot = new StructuredFormCheckRequest(
            1,
            "es",
            new Dictionary<string, string> { ["es"] = "Formulario" },
            new Dictionary<string, string> { ["es"] = "Completar" },
            [new StructuredFormQuestion(fieldId, "field_" + fieldId.ToString("N"), "shortText",
                new Dictionary<string, string> { ["es"] = "Nombre" }, null, false, 100, null)],
            ["es"]);
        await using var scope = root.CreateAsyncScope();
        var channel = Assert.Single(scope.ServiceProvider.GetServices<IStructuredFormChannel>(), item => item.ChannelId == "phone");
        var checkedForm = (await channel.CheckAsync(snapshot, Ct)).Value!;
        var request = new StructuredFormPublicationRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            actorId,
            ["formtemplates.publish"],
            "flow-pending-fingerprint",
            checkedForm.ProfileRevision,
            checkedForm.Cultures.Select(item => new StructuredFormPublicationCulture(item.Culture, item.CompilationFingerprint)).ToArray(),
            snapshot);
        Assert.True((await channel.AcceptAsync(request, Ct)).IsSuccess);
    }

    private static async Task<(Guid DefinitionId, string RecoveryPath, Guid VersionId)> PostFormPublicationAsync(HttpClient client, string title)
    {
        var payload = new JsonObject
        {
            ["requestId"] = Guid.NewGuid().ToString(),
            ["name"] = new JsonObject { ["es"] = title },
            ["prefix"] = "T" + Guid.NewGuid().ToString("N")[..10],
            ["draft"] = new JsonObject
            {
                ["format"] = 1,
                ["culture"] = "es",
                ["submitLabel"] = new JsonObject { ["es"] = "Enviar" },
                ["fields"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["localId"] = "first",
                        ["type"] = "shortText",
                        ["label"] = new JsonObject { ["es"] = "Nota" },
                        ["required"] = true,
                        ["maxLength"] = 120,
                    },
                },
            },
        };

        using var created = await client.PostAsJsonAsync("/api/forms/definitions", payload, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = await created.ReadJsonAsync();
        var definition = saved.GetProperty("definition");
        var definitionId = definition.GetProperty("id").GetGuid();
        var checkBody = CheckPayload(definition);

        using var checkResponse = await client.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publication-checks", checkBody, Ct);
        Assert.Equal(HttpStatusCode.OK, checkResponse.StatusCode);
        var checkedJson = await checkResponse.ReadJsonAsync();
        Assert.True(checkedJson.GetProperty("canAccept").GetBoolean());

        var acceptBody = checkBody.DeepClone().AsObject();
        acceptBody["requestId"] = Guid.NewGuid().ToString();
        acceptBody["checkToken"] = checkedJson.GetProperty("checkToken").GetString();
        using var acceptResponse = await client.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publications", acceptBody, Ct);
        Assert.Equal(HttpStatusCode.Accepted, acceptResponse.StatusCode);
        var receipt = await acceptResponse.ReadJsonAsync();
        return (definitionId, receipt.GetProperty("recoveryPath").GetString()!, receipt.GetProperty("versionId").GetGuid());
    }

    private static JsonObject CheckPayload(System.Text.Json.JsonElement definition)
    {
        var payload = JsonNode.Parse(definition.GetRawText())!.AsObject();
        payload.Remove("id");
        payload.Remove("prefixLocked"); payload.Remove("conversationProblems");
        payload.Remove("revision");
        payload.Remove("offerWhen");
        payload["expectedRevision"] = definition.GetProperty("revision").GetInt64();
        var fields = payload["draft"]!["fields"]!.AsArray();
        for (var index = 0; index < fields.Count; index++)
        {
            fields[index]!["localId"] = "f" + index;
            fields[index]!.AsObject().Remove("key");
            fields[index]!.AsObject().Remove("replacesFieldId");
        }

        return payload;
    }

    private static async Task<string> WaitForPublicationStateAsync(HttpClient client, string recoveryPath, IReadOnlyCollection<string> terminalStates)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            using var response = await client.GetAsync(recoveryPath, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var state = (await response.ReadJsonAsync()).GetProperty("state").GetString()!;
            if (terminalStates.Contains(state, StringComparer.Ordinal))
            {
                return state;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    /// <summary>
    /// Avanza el reloj simulado por encima del enfriamiento entre pasos (15 s) y de revisión incierta (300 s) para ejercitar toda la cadena
    /// de RabbitMQ sin esperas artificiales de reloj real.
    /// </summary>
    private sealed class ClockAdvancingFlowProcessor(WhatsAppFlowProcessor inner, FakeTimeProvider clock) : IWhatsAppFlowProcessor
    {
        public async Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken)
        {
            var progressed = await inner.ProcessNextAsync(operationId, cancellationToken);
            clock.Advance(TimeSpan.FromSeconds(301));
            return progressed;
        }
    }

    private sealed class IsolatedApi(WebApplicationFactory<Program> api, string connection) : IAsyncDisposable
    {
        public IServiceProvider Services => api.Services;

        public HttpClient CreateAuthenticatedClient(Guid actorId)
        {
            var client = api.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actorId.ToString());
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            using (var pooled = new NpgsqlConnection(connection))
            {
                NpgsqlConnection.ClearPool(pooled);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>();
            options.UseNpgsql(connection);
            options.UseOpenIddict<Guid>();
            await using var db = new TestDbContext(options.Options);
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    private sealed class FlowRoundProbe(params TimeSpan?[] answers) : IWhatsAppFlowRoundService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var answer = _answers.TryDequeue(out var next) ? next : null;
            _rounds.Writer.TryWrite(round);
            return Task.FromResult(answer);
        }

        public async Task<bool> WaitForRoundsAsync(int count, TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            try
            {
                for (var round = 0; round < count; round++)
                {
                    await _rounds.Reader.ReadAsync(timeout.Token);
                }

                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
