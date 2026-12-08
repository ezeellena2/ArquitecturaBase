using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

/// <summary>
/// ADR 0039 (MW4): aceptar una publicación con canales publica <see cref="Application.Modules.BusinessForms.Models.FormPublicationsPending"/>
/// en la misma unidad de trabajo y despierta su handler de Wolverine al confirmar; un rollback o una publicación sólo en la app no despiertan
/// nada; una vuelta que pide otra enseguida la recibe; un plazo mayor queda programado; y al arrancar una operación abierta recibe su aviso.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class FormPublicationsPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_committed_channel_publication_wakes_the_handler_while_rollback_and_app_only_do_not()
    {
        var probe = new RoundProbe();
        await using var api = await IsolatedApiAsync(probe);
        var actorId = await CreatePublisherAsync(api.Services);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                var operation = BusinessFormPublicationOperation.Accept(
                    Guid.NewGuid(), Guid.NewGuid(), actorId, Guid.NewGuid(), 1, 1, null, [1, 2, 3], factory.Clock.GetUtcNow().UtcDateTime);
                scope.ServiceProvider.GetRequiredService<IFormPublicationRepository>().AddOperation(operation);
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        using var client = api.CreateAuthenticatedClient(actorId);
        await AcceptPublicationAsync(client, appOnly: true);
        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        await AcceptPublicationAsync(client, appOnly: false);
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        var probe = new RoundProbe(TimeSpan.Zero, null);
        await using var api = await IsolatedApiAsync(probe);
        var actorId = await CreatePublisherAsync(api.Services);

        using var client = api.CreateAuthenticatedClient(actorId);
        await AcceptPublicationAsync(client, appOnly: false);

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_returns_a_delay_schedules_the_next_notice_in_wolverine()
    {
        var probe = new RoundProbe(TimeSpan.FromMinutes(10));
        await using var api = await IsolatedApiAsync(probe);
        var actorId = await CreatePublisherAsync(api.Services);

        using var client = api.CreateAuthenticatedClient(actorId);
        await AcceptPublicationAsync(client, appOnly: false);

        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (await ScheduledCountAsync(api.Services) == 0)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact]
    public async Task An_open_publication_at_startup_gets_its_notice_when_the_api_starts()
    {
        var connection = factory.NewDatabaseConnectionString("form_pub_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        await using (var offline = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "false")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IStructuredFormChannel>();
                services.AddSingleton<IStructuredFormChannel>(new RetryingStructuredFormChannel { FailuresBeforeAccept = 0 });
            })))
        {
            await offline.Services.SeedDatabaseAsync(Ct);
            var actorId = await CreatePublisherAsync(offline.Services);
            using var client = offline.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actorId.ToString());
            await AcceptPublicationAsync(client, appOnly: false);
        }

        var probe = new RoundProbe();
        await using var started = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IStructuredFormChannel>();
                services.AddSingleton<IStructuredFormChannel>(new RetryingStructuredFormChannel { FailuresBeforeAccept = 0 });
                services.Replace(ServiceDescriptor.Singleton<IFormPublicationRoundService>(probe));
            }));
        try
        {
            _ = started.Server;
            Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        }
        finally
        {
            await using var scope = started.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync(Ct);
        }
    }

    private async Task<IsolatedApi> IsolatedApiAsync(RoundProbe probe)
    {
        var connection = factory.NewDatabaseConnectionString("form_pub_pending");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IStructuredFormChannel>();
                services.AddSingleton<IStructuredFormChannel>(new RetryingStructuredFormChannel { FailuresBeforeAccept = 0 });
                services.Replace(ServiceDescriptor.Singleton<IFormPublicationRoundService>(probe));
            }));
        await api.Services.SeedDatabaseAsync(Ct);
        var startup = api.Services.GetServices<IHostedService>().OfType<FormPublicationStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return new IsolatedApi(api);
    }

    private static async Task<Guid> CreatePublisherAsync(IServiceProvider root)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid userId = Guid.Empty;
        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var role = "pub-pending-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(
                role, null, [BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish], ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(role + "@example.test").Value, null, false, "Publicador", "es", ct);
            await users.SetRolesAsync(user.Id, [role], ct);
            userId = user.Id;
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
        return userId;
    }

    private static async Task AcceptPublicationAsync(HttpClient client, bool appOnly)
    {
        var payload = new JsonObject
        {
            ["requestId"] = Guid.NewGuid().ToString(),
            ["name"] = new JsonObject { ["es"] = "Formulario de prueba", ["en"] = "Test form" },
            ["prefix"] = "T" + Guid.NewGuid().ToString("N")[..10],
            ["draft"] = new JsonObject
            {
                ["format"] = 1,
                ["culture"] = "es",
                ["appOnly"] = appOnly,
                ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
                ["fields"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["localId"] = "first",
                        ["type"] = "shortText",
                        ["label"] = new JsonObject { ["es"] = "Nota", ["en"] = "Note" },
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
    }

    private static JsonObject CheckPayload(System.Text.Json.JsonElement definition)
    {
        var payload = JsonNode.Parse(definition.GetRawText())!.AsObject();
        payload.Remove("id");
        payload.Remove("prefixLocked");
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

    private static async Task<int> ScheduledCountAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
            .SqlQueryRaw<int>("""
                SELECT CAST(COUNT(*) AS integer) AS "Value" FROM wolverine.wolverine_incoming_envelopes
                WHERE status = 'Scheduled' AND message_type LIKE '%FormPublicationsPending%'
                """)
            .ToListAsync(Ct);
        return rows.Single();
    }

    private sealed class IsolatedApi(WebApplicationFactory<Program> api) : IAsyncDisposable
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
            await using (var scope = api.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync(Ct);
            }

            await api.DisposeAsync();
        }
    }

    private sealed class RoundProbe(params TimeSpan?[] answers) : IFormPublicationRoundService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public Task<TimeSpan?> ProcessNextAsync(Guid? readyOperationId, CancellationToken cancellationToken)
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
