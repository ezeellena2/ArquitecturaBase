using System.Globalization;
using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// Los pedidos «Sistema» (fase 6, JT64) de punta a punta, sobre PostgreSQL y un <see cref="SimulatedJira"/>: un 500 de la Api deja su
/// falla, con la ruta, en la cola del proveedor de logs, y el worker crea un pedido «Sistema» que el envío manda con
/// <c>origen-sistema</c> (se exporta su fila en «De todos»); la misma falla otra vez sólo se cuenta; resuelto en Jira, vuelve a pasar y
/// lo reabre con un solo «Volvió a pasar», aunque pase dos veces antes del envío, y también si nadie abrió Soporte (la falla pregunta
/// por el ticket); 21 fallas distintas en un día crean 20 pedidos, y una falla del propio módulo, de EF Core o de Npgsql no crea nada
/// (un 500 por la base crea uno solo). Dos hosts se turnan por la huella y por los nuevos del día, y el choque de la huella única termina
/// en un pedido con las dos ocurrencias. Nunca viaja el texto de la excepción.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskSystemRequestTests(ApiFactory factory)
{
    private const string Boom = "/test/boom";
    private const string BoomRoute = "test/boom";
    private const string ExceptionText = "Sensitive detail";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_500_creates_one_system_request_that_counts_the_same_failure_and_one_ticket_with_the_system_label()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var client = host.CreateClient();
        Guid? created = null;
        try
        {
            await FailAsync(client);
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);

            var request = await SystemRequestAtAsync(BoomRoute);
            created = request.Id;
            Assert.Equal((HelpdeskRequestType.Problem, (Guid?)null, 2, $"Falla en {BoomRoute}: InvalidOperationException"),
                (request.Type, request.RequesterUserId, request.FailureOccurrences, request.Title));
            Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", request.LastTraceId);
            Assert.Contains($"Dónde: {BoomRoute}\nFalla: System.InvalidOperationException\nCódigo: {request.LastTraceId}", request.Description,
                StringComparison.Ordinal);
            Assert.DoesNotContain(ExceptionText, request.Description, StringComparison.Ordinal);

            await Dispatch(host).ProcessDueAsync(Ct);

            var ticket = Assert.Single(jira.Issues);
            Assert.Equal(["cliente-pruebas", $"pedido-{request.Id:D}", "origen-sistema"], ticket.Labels);
            Assert.DoesNotContain(ExceptionText, ticket.Description, StringComparison.Ordinal);

            var admin = await AccountAsync(host, [HelpdeskPermissions.ReadAll]);
            using var all = await admin.GetAsync($"/api/helpdesk/requests?scope=all&search={Uri.EscapeDataString(BoomRoute)}", Ct);
            await ResponseContractCapture.WriteAsync(all, "helpdesk-requests-all-system", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
            var row = Assert.Single((await all.ReadJsonAsync()).GetProperty("items").EnumerateArray());
            Assert.Equal(("system", ticket.Key, "received"),
                (row.GetProperty("origin").GetString(), row.GetProperty("ticketKey").GetString(), row.GetProperty("state").GetString()));
            Assert.False(row.TryGetProperty("requesterName", out _));
        }
        finally
        {
            if (created is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task Resolved_in_jira_the_failure_that_comes_back_reopens_it_once_with_a_single_came_back()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var client = host.CreateClient();
        Guid? created = null;
        try
        {
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);
            var request = await SystemRequestAtAsync(BoomRoute);
            created = request.Id;
            await Dispatch(host).ProcessDueAsync(Ct);
            var ticket = Assert.Single(jira.Issues);
            jira.SetStatus(ticket.Key, "done");
            await ResolveInAppAsync(request.Id);

            // Twice before the dispatch reopens it: one «Volvió a pasar», and the other one is only counted.
            await FailAsync(client);
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);
            var recurred = Assert.Single(await RepliesOfAsync(request.Id));
            Assert.Equal(HelpdeskReplyKind.Recurred, recurred.Kind);
            Assert.StartsWith("Volvió a pasar. Código: 00-", recurred.Text, StringComparison.Ordinal);
            Assert.Equal(2, (await StoredAsync(request.Id)).FailureOccurrences);

            await Dispatch(host).ProcessDueAsync(Ct);

            Assert.Equal("new", ticket.CategoryKey);
            var comment = Assert.Single(ticket.Comments);
            Assert.Contains(recurred.Text, comment.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(ExceptionText, comment.Text, StringComparison.Ordinal);
            var reopened = await StoredAsync(request.Id);
            Assert.Equal((HelpdeskTicketStatus.ToDo, (DateTime?)null), (reopened.TicketStatus, reopened.ClosedAtUtc));

            // Open again, the same failure is only counted.
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);
            Assert.Single(await RepliesOfAsync(request.Id));
            Assert.Equal(3, (await StoredAsync(request.Id)).FailureOccurrences);
        }
        finally
        {
            if (created is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task Twenty_one_different_failures_in_a_day_create_twenty_requests()
    {
        await using var host = Host(NewJira());
        var place = "Nightly" + Guid.NewGuid().ToString("N");
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ArquitecturaBase.Tests." + place);
        // Others may have left some today: the room left in the day, plus one more that does not fit.
        var room = HelpdeskRequest.MaxNewSystemRequestsPerDay - await CountCreatedTodayAsync();
        try
        {
            for (var eventId = 1; eventId <= room + 1; eventId++)
            {
                logger.Log(LogLevel.Error, new EventId(eventId, "Failed" + eventId.ToString(CultureInfo.InvariantCulture)), "state", null,
                    (state, _) => state);
            }

            await Failures(host).ProcessPendingAsync(Ct);

            Assert.Equal(HelpdeskRequest.MaxNewSystemRequestsPerDay, await CountCreatedTodayAsync());
            Assert.Equal(room, (await SystemRequestsAtAsync(place)).Count);
        }
        finally
        {
            await RemoveAsync([.. (await SystemRequestsAtAsync(place)).Select(request => request.Id)]);
        }
    }

    [Fact]
    public async Task A_failure_of_the_module_itself_creates_nothing()
    {
        await using var host = Host(NewJira());
        var category = typeof(HelpdeskDispatchBackgroundService).FullName!;
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);
        var exception = new InvalidOperationException(ExceptionText);

        logger.Log(LogLevel.Critical, new EventId(1, "RoundFailed"), "state", exception, (state, _) => state);
        await Failures(host).ProcessPendingAsync(Ct);

        Assert.Empty(await SystemRequestsAtAsync(nameof(HelpdeskDispatchBackgroundService)));
    }

    [Fact]
    public async Task Resolved_in_jira_while_nobody_opens_soporte_the_failure_that_comes_back_asks_jira_and_reopens_it()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var client = host.CreateClient();
        Guid? created = null;
        try
        {
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);
            var request = await SystemRequestAtAsync(BoomRoute);
            created = request.Id;
            await Dispatch(host).ProcessDueAsync(Ct);
            var ticket = Assert.Single(jira.Issues);

            // Support resolves it in Jira and nobody opens Soporte: what the app has is still open.
            jira.SetStatus(ticket.Key, "done");
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);

            var recurred = Assert.Single(await RepliesOfAsync(request.Id));
            Assert.Equal(HelpdeskReplyKind.Recurred, recurred.Kind);
            var resolved = await StoredAsync(request.Id);
            Assert.Equal((HelpdeskTicketStatus.Done, true), (resolved.TicketStatus, resolved.ClosedAtUtc is not null));

            await Dispatch(host).ProcessDueAsync(Ct);
            Assert.Equal("new", ticket.CategoryKey);

            // Inside the minute, the failure that comes back again does not ask Jira again.
            var calls = jira.CallsReceived;
            await FailAsync(client);
            await Failures(host).ProcessPendingAsync(Ct);
            Assert.Equal(calls, jira.CallsReceived);
            Assert.Equal(2, (await StoredAsync(request.Id)).FailureOccurrences);
        }
        finally
        {
            if (created is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task A_unique_collision_that_the_app_handles_creates_nothing()
    {
        await using var host = Host(NewJira());
        var place = "Handled" + Guid.NewGuid().ToString("N");
        var fingerprint = new HelpdeskFailure("ArquitecturaBase.Tests." + place, 1, "Handled", null, null, null,
            factory.Clock.GetUtcNow().UtcDateTime).Fingerprint;
        try
        {
            await AddSystemAsync(host, fingerprint, place);

            // The index refuses the same fingerprint again, and whoever saves takes it as an answer (like AlreadyJoined).
            await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => AddSystemAsync(host, fingerprint, place));
            await Failures(host).ProcessPendingAsync(Ct);

            Assert.Empty(await DatabaseRequestsAsync());
        }
        finally
        {
            await RemoveAsync([.. (await SystemRequestsAtAsync(place)).Concat(await DatabaseRequestsAsync()).Select(request => request.Id)]);
        }
    }

    [Fact]
    public async Task A_500_from_the_database_creates_a_single_request()
    {
        await using var host = Host(NewJira());
        using var client = host.CreateClient();
        try
        {
            using var response = await client.GetAsync("/test/db-boom", Ct);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            await Failures(host).ProcessPendingAsync(Ct);

            Assert.Single(await SystemRequestsAtAsync("test/db-boom"));
            Assert.Empty(await DatabaseRequestsAsync());
        }
        finally
        {
            await RemoveAsync([.. (await SystemRequestsAtAsync("test/db-boom")).Concat(await DatabaseRequestsAsync()).Select(request => request.Id)]);
        }
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("day")]
    public async Task Recording_a_new_failure_waits_for_whoever_holds_its_fingerprint_or_the_new_ones_of_the_day(string held)
    {
        await using var host = Host(NewJira());
        var place = "Locked" + Guid.NewGuid().ToString("N");
        var category = "ArquitecturaBase.Tests." + place;
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var key = held == "failure"
            ? "helpdesk:failure:" + new HelpdeskFailure(category, 5, "Locked", null, null, null, now).Fingerprint
            : "helpdesk:system-day:" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = factory.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<ApplicationDbContext>().Database
                .ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", Ct);
            holding.SetResult();
            await release.Task;
        });
        try
        {
            await holding.Task;
            Log(host, category, new EventId(5, "Locked"));
            var recording = Failures(host).ProcessPendingAsync(Ct);

            // Another host is creating that failure or a new one of the day: this one counts and creates after it.
            Assert.NotSame(recording, await Task.WhenAny(recording, Task.Delay(TimeSpan.FromSeconds(1), Ct)));
            release.SetResult();
            await holder;
            await recording;

            Assert.Single(await SystemRequestsAtAsync(place));
        }
        finally
        {
            release.TrySetResult();
            await holder;
            await RemoveAsync([.. (await SystemRequestsAtAsync(place)).Select(request => request.Id)]);
        }
    }

    [Fact]
    public async Task A_request_of_the_same_failure_inserted_at_the_same_time_collides_and_ends_in_one_request_with_both_occurrences()
    {
        await using var host = Host(NewJira());
        var place = "Collided" + Guid.NewGuid().ToString("N");
        var category = "ArquitecturaBase.Tests." + place;
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var failure = new HelpdeskFailure(category, 9, "Collided", null, null, null, now);
        var inserted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The request of that failure, inserted elsewhere and not committed yet (as without the locks): the insert of the worker waits
        // for it on the unique index and collides when it commits.
        var other = factory.InTransactionAsync(async services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(
                HelpdeskRequest.CreateSystem(failure.Fingerprint, failure.Place, failure.FailureType, null, "abc1234", now).Value);
            await services.GetRequiredService<ApplicationDbContext>().SaveChangesAsync(Ct);
            inserted.SetResult();
            await release.Task;
        });
        try
        {
            await inserted.Task;
            Log(host, category, new EventId(9, "Collided"));
            var recording = Failures(host).ProcessPendingAsync(Ct);
            await Task.WhenAny(recording, Task.Delay(TimeSpan.FromSeconds(1), Ct));
            release.SetResult();
            await other;
            await recording;

            var request = Assert.Single(await SystemRequestsAtAsync(place));
            Assert.Equal(2, request.FailureOccurrences);
        }
        finally
        {
            release.TrySetResult();
            await other;
            await RemoveAsync([.. (await SystemRequestsAtAsync(place)).Select(request => request.Id)]);
        }
    }

    private static void Log(WebApplicationFactory<Program> host, string category, EventId eventId) =>
        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category).Log(LogLevel.Error, eventId, "state", null, (state, _) => state);

    // As whoever saves a request with its own transaction, from the scope of the host.
    private async Task AddSystemAsync(WebApplicationFactory<Program> host, string fingerprint, string place)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var request = HelpdeskRequest.CreateSystem(fingerprint, place, "System.InvalidOperationException", null, "abc1234",
            factory.Clock.GetUtcNow().UtcDateTime).Value;
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
        {
            scope.ServiceProvider.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);
    }

    // The generic ones that EF Core's own logs would create: «Falla en Update», «Falla en Command» or «Falla en Query».
    private Task<List<HelpdeskRequest>> DatabaseRequestsAsync() => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Origin == HelpdeskRequestOrigin.System && (request.Title.StartsWith("Falla en Update:")
                || request.Title.StartsWith("Falla en Command:") || request.Title.StartsWith("Falla en Query:")))
            .ToListAsync(Ct));

    private static async Task FailAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Boom, Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    private WebApplicationFactory<Program> Host(SimulatedJira jira) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", "false")
        .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

    private static HelpdeskFailureBackgroundService Failures(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskFailureBackgroundService>();

    private static HelpdeskDispatchBackgroundService Dispatch(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    // As a refresh would leave it after support resolves the ticket in Jira.
    private Task ResolveInAppAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var request = await services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(requestId, Ct)
            ?? throw new InvalidOperationException("The request is gone.");
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        request.SyncTicket(HelpdeskTicketStatus.Done, [], now, now);
    });

    private Task<HelpdeskRequest> SystemRequestAtAsync(string place) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking()
            .SingleAsync(request => request.Origin == HelpdeskRequestOrigin.System && request.Title.StartsWith("Falla en " + place + ":"), Ct));

    private Task<List<HelpdeskRequest>> SystemRequestsAtAsync(string place) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Origin == HelpdeskRequestOrigin.System && request.Title.StartsWith("Falla en " + place + ":"))
            .ToListAsync(Ct));

    private Task<int> CountCreatedTodayAsync()
    {
        var today = factory.Clock.GetUtcNow().UtcDateTime.Date;
        return factory.ExecuteDbContextAsync(db => db.Set<HelpdeskRequest>()
            .CountAsync(request => request.Origin == HelpdeskRequestOrigin.System && request.CreatedAtUtc >= today, Ct));
    }

    private Task<HelpdeskRequest> StoredAsync(Guid requestId) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(request => request.Id == requestId, Ct));

    private Task<List<HelpdeskReply>> RepliesOfAsync(Guid requestId) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskReply>().AsNoTracking().Where(reply => reply.RequestId == requestId).ToListAsync(Ct));

    private Task RemoveAsync(params Guid[] requestIds) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.RemoveRange(await db.Set<HelpdeskReply>().Where(reply => requestIds.Contains(reply.RequestId)).ToListAsync(Ct));
        db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => requestIds.Contains(request.Id)).ToListAsync(Ct));
    });

    private async Task<HttpClient> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-system")).Value, null, false, "Ana Pruebas", "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return client;
    }
}
