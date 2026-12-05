using System.Globalization;
using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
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
/// lo reabre con un solo «Volvió a pasar», aunque pase dos veces antes del envío; 21 fallas distintas en un día crean 20 pedidos, y una
/// falla del propio módulo no crea nada. Nunca viaja el texto de la excepción.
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
