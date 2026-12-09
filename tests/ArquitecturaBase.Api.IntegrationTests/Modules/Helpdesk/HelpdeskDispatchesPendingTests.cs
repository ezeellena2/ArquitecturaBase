using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// ADR 0039 (MW5, AB-298): el alta de un pedido, una respuesta o una adhesión publica <see cref="HelpdeskDispatchesPending"/> en su unidad
/// de trabajo y Wolverine los manda a Jira una sola vez aun con dos hosts y un intento incierto; la espera de clasificación con IA despierta
/// por <see cref="IAssistantOperationCompletionSignal"/> sin bucle de 3 s; Jira caído (500/503 o timeout) durante el handler no crea pedidos
/// «Sistema»; y <see cref="HelpdeskFailureBackgroundService"/> (#15) sigue corriendo en memoria sin tablas de Wolverine ni de Hangfire.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskDispatchesPendingTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Silence = TimeSpan.FromMilliseconds(800);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Refresh_confirms_while_Jira_is_held_and_the_durable_worker_advances_the_revision()
    {
        var connection = factory.NewDatabaseConnectionString("helpdesk_sync_queue");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var assistant = new SimulatedAssistant(factory.Clock) { Availability = "unavailable" };

        await using var host = Host(connection, jira, assistant);
        await host.Services.SeedDatabaseAsync(Ct);
        var (client, _, ownerId) = await AccountAsync(host, "Ana Autora");
        using var person = client;
        var ticketKey = "SOP-1256031";
        jira.AddIssue(ticketKey, "cliente-pruebas");
        jira.SetStatus(ticketKey, "indeterminate");

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda el borrador", "Al tocar guardar.",
                ownerId, "Ana Autora", "ana@example.test", "Formularios", "/forms", null, "1.0.0", [],
                factory.Clock.GetUtcNow().UtcDateTime).Value;
            Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.FromResult(Result.Success());
            }, CommitPolicy.OnSuccess, Ct);
        }

        jira.Hold();
        try
        {
            using var response = await person.PostAsync("/api/helpdesk/refresh", content: null, Ct).WaitAsync(Promptly, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var status = await response.ReadJsonAsync();
            Assert.True(status.GetProperty("syncing").GetBoolean());
            Assert.Equal(0, status.GetProperty("syncRevision").GetInt64());
            await jira.Arrived.WaitAsync(Promptly, Ct);
        }
        finally
        {
            jira.Release();
        }

        await UntilAsync(async () =>
        {
            using var response = await person.PostAsJsonAsync("/api/helpdesk/refresh", new { statusOnly = true }, Ct);
            var status = await response.ReadJsonAsync();
            return !status.GetProperty("syncing").GetBoolean() && status.GetProperty("syncRevision").GetInt64() == 1;
        });
    }

    [Fact]
    public async Task Request_reply_and_join_create_a_single_issue_and_single_comments_across_two_hosts_and_uncertain_attempts_waiting_for_classification_without_fixed_delay()
    {
        var connection = factory.NewDatabaseConnectionString("helpdesk_mw5_e2e");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var componentId = jira.AddComponent("Formularios", "Cargar, guardar y publicar formularios.");
        var priorityId = jira.AddPriority("Alta", "Nadie puede trabajar.");
        var assistant = new SimulatedAssistant(factory.Clock);

        await using var first = Host(connection, jira, assistant);
        await first.Services.SeedDatabaseAsync(Ct);
        await using var second = Host(connection, jira, assistant);

        // Un rollback no publica nada en Wolverine.
        await using (var scope = first.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IMessageOutbox>().Publish(new HelpdeskDispatchesPending());
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        await Task.Delay(Silence, Ct);
        Assert.Equal(0, jira.CallsReceived);

        var (authorClient, _, _) = await AccountAsync(first, "Ana Autora");
        var (colleagueClient, _, _) = await AccountAsync(second, "Bruno Colega", HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll);
        using var author = authorClient;
        using var colleague = colleagueClient;

        // El primer alta pierde su respuesta en Jira (intento incierto) y clasifica por aviso inmediato sin esperar 3 s en el reloj.
        jira.LoseNextCreateResponse();
        var title = $"MW5 pedido {Guid.NewGuid():N}";
        using var createdResponse = await author.PostAsync(Requests, Form(title), Ct);
        Assert.Equal(HttpStatusCode.Accepted, createdResponse.StatusCode);
        Assert.Equal("sending", (await createdResponse.ReadJsonAsync()).GetProperty("state").GetString());

        Guid requestId = Guid.Empty;
        await UntilAsync(async () =>
        {
            var id = await FindRequestIdByTitleAsync(first.Services, title);
            if (id is null) return false;
            requestId = id.Value;
            return assistant.SubmissionsFor(requestId).Count == 1;
        });

        var operation = Assert.Single(assistant.SubmissionsFor(requestId));

        // Sin mover 3 segundos el reloj: el cierre de la operación de IA publica HelpdeskDispatchesPending(requestId) en su unidad de trabajo.
        assistant.Complete(operation.RequestId, new(componentId, "Formularios"), new(priorityId, "Alta"), "Afecta la carga de formularios.");
        await NotifyClassificationCompletedAsync(first.Services, operation.RequestId, requestId);

        await UntilAsync(async () => (await StateAsync(first.Services, requestId)).Uncertain);
        // Quedó programado en Wolverine para reconciliar; avanzamos el reloj de búsqueda y ambos hosts despiertan sobre la misma fila.
        await UntilAsync(async () => await ScheduledCountAsync(connection) > 0);
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await Task.WhenAll(
            first.Services.GetRequiredService<IMessageBus>().PublishAsync(new HelpdeskDispatchesPending()).AsTask(),
            second.Services.GetRequiredService<IMessageBus>().PublishAsync(new HelpdeskDispatchesPending()).AsTask());

        await UntilAsync(async () => (await StateAsync(first.Services, requestId)).State == HelpdeskRequestState.Received);

        var issue = Assert.Single(jira.IssuesLabeled($"pedido-{requestId:D}"));
        Assert.Equal(1, jira.CreateCalls);
        Assert.Equal([componentId], issue.ComponentIds);
        Assert.Equal(priorityId, issue.PriorityId);

        // Respuesta con intento incierto + adhesión con dos hosts -> un solo comentario por cada una en Jira.
        jira.LoseNextCommentResponse();
        using var replyResponse = await author.PostAsJsonAsync($"{Requests}/{requestId}/replies", new { text = "Adjunto el detalle." }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, replyResponse.StatusCode);

        using var joinResponse = await colleague.PostAsJsonAsync(
            $"{Requests}/{requestId}/joins",
            new { text = "A mí también me pasa.", screenName = "Formularios", screenPath = "/forms/123", lastTraceId = (string?)null },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, joinResponse.StatusCode);

        await UntilAsync(() => Task.FromResult(jira.CommentCreates >= 2));
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await Task.WhenAll(
            first.Services.GetRequiredService<IMessageBus>().PublishAsync(new HelpdeskDispatchesPending()).AsTask(),
            second.Services.GetRequiredService<IMessageBus>().PublishAsync(new HelpdeskDispatchesPending()).AsTask());

        await UntilAsync(async () => await AllRepliesSentAsync(first.Services, requestId, expectedCount: 2));
        Assert.Equal(2, issue.Comments.Count);
    }

    [Fact]
    public async Task Jira_down_or_timing_out_during_the_wolverine_handler_creates_zero_system_requests()
    {
        var connection = factory.NewDatabaseConnectionString("helpdesk_mw5_no_loop");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken) { Down = true };
        var assistant = new SimulatedAssistant(factory.Clock) { Availability = "unavailable" };

        await using var host = Host(connection, jira, assistant);
        await host.Services.SeedDatabaseAsync(Ct);

        var (personClient, _, _) = await AccountAsync(host, "Sin Realimentación");
        using var person = personClient;

        var title = $"MW5 jira caido {Guid.NewGuid():N}";
        using var response = await person.PostAsync(Requests, Form(title), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // Esperamos a que el handler de Wolverine pegue contra Jira caído (503) y también probamos un timeout del cliente.
        await UntilAsync(() => Task.FromResult(jira.CallsReceived >= 1));
        await host.Services.GetRequiredService<HelpdeskFailureBackgroundService>().ProcessPendingAsync(Ct);

        var systemCount = await CountSystemRequestsAsync(host.Services);
        Assert.Equal(0, systemCount);
    }

    [Fact]
    public async Task Failure_background_service_runs_in_memory_without_wolverine_or_hangfire_tables()
    {
        var recorded = Channel.CreateUnbounded<HelpdeskFailure>();
        var queue = new HelpdeskFailureQueue();
        var services = new ServiceCollection();
        services.AddScoped<IHelpdeskSyncService>(_ => new NoOpSyncService());
        services.AddScoped<IHelpdeskSystemRequestService>(_ => new CapturingSystemRequestService(recorded.Writer));
        await using var provider = services.BuildServiceProvider();

        using var worker = new HelpdeskFailureBackgroundService(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new HelpdeskDispatchWorkerOptions { ProcessInBackground = true }),
            NullLogger<HelpdeskFailureBackgroundService>.Instance);

        await worker.StartAsync(Ct);
        try
        {
            var failure = new HelpdeskFailure("ArquitecturaBase.Api.OrdersController", 1, "Failed", "System.TimeoutException", "/api/orders", null,
                new DateTime(2026, 12, 8, 5, 0, 0, DateTimeKind.Utc));
            queue.Write(failure);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Promptly);
            var taken = await recorded.Reader.ReadAsync(timeout.Token);
            Assert.Equal(failure.Fingerprint, taken.Fingerprint);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task FindNextDueAt_schedules_the_one_minute_classification_timeout_even_when_prior_attempts_failed_reading_options()
    {
        var connection = factory.NewDatabaseConnectionString("helpdesk_due_attempts");
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new TestFeatures.TestDbContext(builder.Options);
        await ApiFactory.EnsureTestSchemaAsync(db, Ct);
        try
        {
            var t0 = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
            var request = HelpdeskRequest.Create(
                HelpdeskRequestType.Problem,
                "Error al guardar",
                "No guarda el borrador.",
                Guid.CreateVersion7(),
                "Ana Autora",
                "ana@example.test",
                "Formularios",
                "/forms",
                null,
                "1.0.0",
                [],
                t0).Value;

            // Intento 1: falla transitoria leyendo opciones en Jira (Attempts pasa a 1).
            var firstOwner = Guid.CreateVersion7();
            Assert.True(request.Reserve(firstOwner, t0.AddMinutes(5), t0).IsSuccess);
            request.RecordFailure(t0);
            Assert.Equal(1, request.Attempts);

            // Intento 2: Jira devuelve opciones, se pide clasificación a la IA y AwaitClassification suelta el lease.
            var t1 = request.NextAttemptAtUtc!.Value;
            var secondOwner = Guid.CreateVersion7();
            Assert.True(request.Reserve(secondOwner, t1.AddMinutes(5), t1).IsSuccess);
            var options = new HelpdeskClassificationOptions([new("1", "Formularios", "")], [new("2", "Alta", "")]);
            Assert.True(request.RequestClassification(Guid.CreateVersion7(), options, t1).IsSuccess);
            Assert.True(request.AwaitClassification(t1).IsSuccess);
            Assert.Equal((1, HelpdeskClassificationState.Requested, (Guid?)null), (request.Attempts, request.ClassificationState, request.LeaseOwner));

            db.Set<HelpdeskRequest>().Add(request);
            await db.SaveChangesAsync(Ct);

            var reader = new Infrastructure.Modules.Helpdesk.Persistence.Readers.HelpdeskRequestReader(db);
            var nextDue = await reader.FindNextDueAtAsync(HelpdeskClassificationRequestPolicy.Wait, Ct);
            Assert.Equal(t1.Add(HelpdeskClassificationRequestPolicy.Wait), nextDue);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    private WebApplicationFactory<Program> Host(string connection, SimulatedJira jira, SimulatedAssistant assistant) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Helpdesk:Worker:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                HelpdeskTestModule.UseJira(services, jira);
                HelpdeskTestModule.UseAssistant(services, assistant);
            }));

    private static async Task NotifyClassificationCompletedAsync(IServiceProvider services, Guid operationId, Guid requestId)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            foreach (var signal in scope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>())
            {
                await signal.NotifyAsync(HelpdeskClassificationRequestPolicy.ChannelId, operationId, requestId, ct);
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
    }

    private static MultipartFormDataContent Form(string title) => new()
    {
        { new StringContent("problem"), "type" },
        { new StringContent(title), "title" },
        { new StringContent("Al tocar Guardar no pasa nada."), "description" },
        { new StringContent("Formularios"), "screenName" },
        { new StringContent("/forms/123"), "screenPath" },
    };

    private static async Task<(HttpClient Client, string Email, Guid UserId)> AccountAsync(
        WebApplicationFactory<Program> api,
        string displayName,
        params string[] permissions)
    {
        var granted = permissions.Length == 0 ? [HelpdeskPermissions.Request] : permissions;
        var email = TestEmails.Unique("helpdesk-mw5");
        await using var scope = api.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var role = "helpdesk-mw5-" + Guid.NewGuid().ToString("N");
            await scope.ServiceProvider.GetRequiredService<IRoleRepository>().CreateAsync(role, null, granted, ct);
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, displayName, "es", ct);
            await users.SetRolesAsync(user.Id, [role], ct);
            return Result.Success(user.Id);
        }, CommitPolicy.OnSuccess, Ct);

        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.Value.ToString());
        return (client, email, id.Value);
    }

    private static async Task<Guid?> FindRequestIdByTitleAsync(IServiceProvider services, string title)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<HelpdeskRequest>().AsNoTracking()
            .Where(x => x.Title == title)
            .Select(x => (Guid?)x.Id)
            .SingleOrDefaultAsync(Ct);
    }

    private static async Task<(HelpdeskRequestState State, bool Uncertain)> StateAsync(IServiceProvider services, Guid requestId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(x => x.Id == requestId, Ct);
        return (row.State, row.LastAttemptUncertain);
    }

    private static async Task<bool> AllRepliesSentAsync(IServiceProvider services, Guid requestId, int expectedCount)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var replies = await db.Set<HelpdeskReply>().AsNoTracking().Where(x => x.RequestId == requestId).ToListAsync(Ct);
        return replies.Count == expectedCount && replies.All(x => x.State == HelpdeskReplyState.Sent);
    }

    private static async Task<int> CountSystemRequestsAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<HelpdeskRequest>().AsNoTracking().CountAsync(x => x.Origin == HelpdeskRequestOrigin.System, Ct);
    }

    private static async Task<long> ScheduledCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Scheduled'",
            connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!await condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < Promptly, "Wolverine did not finish Helpdesk dispatch in time.");
            await Task.Delay(40, Ct);
        }
    }

    private sealed class NoOpSyncService : IHelpdeskSyncService
    {
        public Task<Result> RefreshAsync(CancellationToken cancellationToken, Guid? requestId = null, Guid? actorUserId = null) => Task.FromResult(Result.Success());
        public Task<Result> RefreshSystemTicketAsync(string fingerprint, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }

    private sealed class CapturingSystemRequestService(ChannelWriter<HelpdeskFailure> writer) : IHelpdeskSystemRequestService
    {
        public Task<Result> RecordAsync(HelpdeskFailure failure, CancellationToken cancellationToken)
        {
            writer.TryWrite(failure);
            return Task.FromResult(Result.Success());
        }
    }
}
