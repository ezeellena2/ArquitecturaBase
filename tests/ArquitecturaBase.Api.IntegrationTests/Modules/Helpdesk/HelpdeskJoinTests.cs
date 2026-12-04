using System.Globalization;
using System.Net;
using System.Net.Http.Json;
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

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// Sumarse con «A mí también me pasa» (<c>POST /api/helpdesk/requests/{id}/joins</c>) sobre PostgreSQL y <see cref="SimulatedJira"/>:
/// 401, 403, 404 apagado, inexistente o que la persona no puede ver, 409 en el propio, en uno resuelto y al repetir, 400 con texto
/// largo o pantalla inválida, y 202 «Enviando» con <c>kind = meToo</c>, <c>authorName</c> e <c>isMine</c> (se exporta). El worker
/// comenta una sola vez con el encabezado en español y la marca, incluso tras respuesta perdida o entre dos hosts, y el pedido
/// aparece en «Míos» de quien se sumó.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskJoinTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Label = "cliente-pruebas";
    private const string ValidTraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Joining_answers_202_adds_the_request_to_mine_and_the_worker_comments_once_with_header_and_marker()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (_, ownerId, _) = await AccountAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        var (follower, _, followerEmail) = await AccountAsync(host, [HelpdeskPermissions.Request], "Bruno Pruebas");
        var (followerNoText, _, followerNoTextEmail) = await AccountAsync(host, [HelpdeskPermissions.Request], "Carla Pruebas");
        var marker = "marca" + Guid.NewGuid().ToString("N")[..10];
        var request = await SeedAsync(jira, ownerId, $"No guarda el formulario {marker}");
        try
        {
            using var response = await follower.PostAsJsonAsync(Joins(request), new
            {
                text = "  Me pasa también al guardar desde la planilla.  ",
                screenName = "Respuestas",
                screenPath = "/formularios/respuestas",
                lastTraceId = ValidTraceId,
            }, Ct);
            await ResponseContractCapture.WriteAsync(response, "helpdesk-join-accepted", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Null(response.Headers.Location);
            var body = await response.ReadJsonAsync();
            var stored = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal(
                (stored.Id, "requester", "Me pasa también al guardar desde la planilla.", "sending", "Bruno Pruebas", true, "meToo"),
                (body.GetProperty("id").GetGuid(),
                    body.GetProperty("author").GetString(),
                    body.GetProperty("text").GetString(),
                    body.GetProperty("state").GetString(),
                    body.GetProperty("authorName").GetString(),
                    body.GetProperty("isMine").GetBoolean(),
                    body.GetProperty("kind").GetString()));

            var before = jira.CommentCreates;
            await Worker(host).ProcessDueAsync(Ct);
            await Worker(host).ProcessDueAsync(Ct);

            Assert.Equal(1, jira.CommentCreates - before);
            var ticketKey = await TicketOfAsync(request);
            var comment = Assert.Single(Ticket(jira, ticketKey).Comments);
            Assert.Contains($"Se sumó: Bruno Pruebas ({followerEmail})", comment.Text, StringComparison.Ordinal);
            Assert.Contains("Pantalla: Respuestas (/formularios/respuestas)", comment.Text, StringComparison.Ordinal);
            Assert.Contains("Versión:", comment.Text, StringComparison.Ordinal);
            Assert.Contains($"Último error: {ValidTraceId}", comment.Text, StringComparison.Ordinal);
            Assert.Contains($"Marca: respuesta-{stored.Id:D}", comment.Text, StringComparison.Ordinal);
            Assert.Contains("A mí también me pasa.", comment.Text, StringComparison.Ordinal);
            Assert.Contains("Me pasa también al guardar desde la planilla.", comment.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(HelpdeskTestModule.ApiToken, comment.Text, StringComparison.Ordinal);

            // Joining without optional text also works and leaves an empty text in the app and «A mí también me pasa.» in Jira.
            using var emptyTextJoin = await followerNoText.PostAsJsonAsync(Joins(request), new
            {
                screenName = "Formularios",
                screenPath = "/formularios",
            }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, emptyTextJoin.StatusCode);
            Assert.Equal("", (await emptyTextJoin.ReadJsonAsync()).GetProperty("text").GetString());
            await Worker(host).ProcessDueAsync(Ct);
            Assert.Equal(2, Ticket(jira, ticketKey).Comments.Count);
            Assert.Contains($"Se sumó: Carla Pruebas ({followerNoTextEmail})", Ticket(jira, ticketKey).Comments[1].Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Último error:", Ticket(jira, ticketKey).Comments[1].Text, StringComparison.Ordinal);

            // Afterwards, the request is in «Míos» of whoever joined, with who asked.
            using var mine = await follower.GetAsync($"{Requests}?search={marker}", Ct);
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
            var item = Assert.Single((await mine.ReadJsonAsync()).GetProperty("items").EnumerateArray());
            Assert.Equal((request, "Ana Pruebas"), (item.GetProperty("id").GetGuid(), item.GetProperty("requesterName").GetString()));
        }
        finally
        {
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task Joining_answers_401_403_404_on_unseeable_409_on_own_resolved_or_second_join_and_400_on_long_text()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var anonymous = host.CreateClient();
        var (outsider, _, _) = await AccountAsync(host, [], "Sin Permiso");
        var (owner, ownerId, _) = await AccountAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        var (colleague, _, _) = await AccountAsync(host, [HelpdeskPermissions.Request], "Bruno Pruebas");
        var (reader, _, _) = await AccountAsync(host, [HelpdeskPermissions.ReadAll], "Carla Pruebas");
        var open = await SeedAsync(jira, ownerId, "Pedido abierto");
        var resolved = await SeedAsync(jira, ownerId, "Pedido resuelto", resolved: true);
        var sending = await SeedAsync(jira, ownerId, "Pedido enviando", ticket: false);
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (offPerson, _, _) = await AccountAsync(off, [HelpdeskPermissions.Request], "Bruno Off");
        try
        {
            var payload = new { text = "También me pasa", screenName = "Pedidos", screenPath = "/orders" };

            using var withoutSession = await anonymous.PostAsJsonAsync(Joins(open), payload, Ct);
            using var withoutPermission = await outsider.PostAsJsonAsync(Joins(open), payload, Ct);
            using var moduleOff = await offPerson.PostAsJsonAsync(Joins(open), payload, Ct);
            using var missing = await colleague.PostAsJsonAsync(Joins(Guid.NewGuid()), payload, Ct);
            // Colleague without readall cannot see resolved or sending requests -> 404.
            using var unseeableResolved = await colleague.PostAsJsonAsync(Joins(resolved), payload, Ct);
            using var unseeableSending = await colleague.PostAsJsonAsync(Joins(sending), payload, Ct);
            // Own request -> 409.
            using var ownRequest = await owner.PostAsJsonAsync(Joins(open), payload, Ct);
            // Resolved request seen with readall -> 409.
            using var resolvedWithReadAll = await reader.PostAsJsonAsync(Joins(resolved), payload, Ct);
            // First join -> 202; second join -> 409.
            using var firstJoin = await colleague.PostAsJsonAsync(Joins(open), payload, Ct);
            using var secondJoin = await colleague.PostAsJsonAsync(Joins(open), payload, Ct);
            // Overlong text -> 400.
            using var tooLong = await reader.PostAsJsonAsync(Joins(open), new
            {
                text = new string('a', HelpdeskReply.MaxTextLength + 1),
                screenName = "Pedidos",
                screenPath = "/orders",
            }, Ct);

            Assert.Equal(
                (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.NotFound,
                    HttpStatusCode.NotFound, HttpStatusCode.NotFound),
                (withoutSession.StatusCode, withoutPermission.StatusCode, moduleOff.StatusCode, missing.StatusCode,
                    unseeableResolved.StatusCode, unseeableSending.StatusCode));

            Assert.Equal(
                (HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.BadRequest),
                (ownRequest.StatusCode, resolvedWithReadAll.StatusCode, firstJoin.StatusCode, secondJoin.StatusCode, tooLong.StatusCode));

            Assert.Equal("Helpdesk.Request.JoinOwn", (await ownRequest.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.Equal("Helpdesk.Request.JoinNotOpen", (await resolvedWithReadAll.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.Equal("Helpdesk.Request.AlreadyJoined", (await secondJoin.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.True((await tooLong.ReadJsonAsync()).GetProperty("errors").TryGetProperty("text", out _));
        }
        finally
        {
            await RemoveAsync(open, resolved, sending);
        }
    }

    [Fact]
    public async Task With_a_lost_comment_response_the_retry_finds_the_marker_and_leaves_a_single_adhesion_comment()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        var (_, ownerId, _) = await AccountAsync(first, [HelpdeskPermissions.Request], "Ana Pruebas");
        var (follower, _, _) = await AccountAsync(first, [HelpdeskPermissions.Request], "Bruno Pruebas");
        var request = await SeedAsync(jira, ownerId, "No guarda");
        try
        {
            using var accepted = await follower.PostAsJsonAsync(Joins(request), new
            {
                text = "Se cortó la respuesta de Jira",
                screenName = "Pedidos",
                screenPath = "/orders",
            }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var (creates, reads) = (jira.CommentCreates, jira.CommentReads);

            jira.LoseNextCommentResponse();
            await Worker(first).ProcessDueAsync(Ct);

            var key = await TicketOfAsync(request);
            Assert.Equal(1, jira.CommentCreates - creates);
            var lost = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal((HelpdeskReplyState.Sending, 1, true), (lost.State, lost.Attempts, lost.LastAttemptUncertain));

            factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
            await Worker(second).ProcessDueAsync(Ct);

            Assert.Equal((1, true), (jira.CommentCreates - creates, jira.CommentReads > reads));
            var comment = Assert.Single(Ticket(jira, key).Comments);
            var sent = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal((HelpdeskReplyState.Sent, comment.Id, false), (sent.State, sent.CommentId, sent.LastAttemptUncertain));
        }
        finally
        {
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task Two_hosts_on_the_same_adhesion_leave_a_single_comment()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        var (_, ownerId, _) = await AccountAsync(first, [HelpdeskPermissions.Request], "Ana Pruebas");
        var (follower, _, _) = await AccountAsync(first, [HelpdeskPermissions.Request], "Bruno Pruebas");
        var request = await SeedAsync(jira, ownerId, "No guarda");
        try
        {
            using var accepted = await follower.PostAsJsonAsync(Joins(request), new
            {
                text = "Dos copias al mismo tiempo",
                screenName = "Pedidos",
                screenPath = "/orders",
            }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var creates = jira.CommentCreates;

            jira.Hold();
            var rounds = new[] { first, second }.Select(host => Task.Run(() => Worker(host).ProcessDueAsync(Ct), Ct)).ToArray();
            await jira.Arrived.WaitAsync(Patience, Ct);

            await (await Task.WhenAny(rounds).WaitAsync(Patience, Ct));
            Assert.Empty(Ticket(jira, await TicketOfAsync(request)).Comments);
            jira.Release();
            await Task.WhenAll(rounds).WaitAsync(Patience, Ct);

            Assert.Equal(1, jira.CommentCreates - creates);
            Assert.Single(Ticket(jira, await TicketOfAsync(request)).Comments);
            Assert.Equal(HelpdeskReplyState.Sent, Assert.Single(await RepliesOfAsync(request)).State);
        }
        finally
        {
            jira.Release();
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task The_openapi_document_declares_the_join_route()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var post = document.GetProperty("paths").GetProperty(Requests + "/{id}/joins").GetProperty("post").GetProperty("responses");
        foreach (var status in new[] { "400", "404", "409" }) Assert.True(post.TryGetProperty(status, out _), status);
        Assert.Contains("HelpdeskMessageResponse",
            post.GetProperty("202").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString(),
            StringComparison.Ordinal);
    }

    private static SimulatedJiraIssue Ticket(SimulatedJira jira, string key) => jira.Issues.Single(issue => issue.Key == key);

    private static string Joins(Guid requestId) => $"{Requests}/{requestId}/joins";

    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    private WebApplicationFactory<Program> Host(SimulatedJira jira) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", "false")
        .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

    private static HelpdeskDispatchBackgroundService Worker(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    private async Task<Guid> SeedAsync(SimulatedJira jira, Guid requester, string title, bool ticket = true, bool resolved = false)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, title, "Lo que pasó.", requester, "Ana Pruebas", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], now).Value;
        if (ticket)
        {
            var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
            jira.AddIssue(key, Label);
            Assert.True(request.RecordTicket(key).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
            if (resolved)
            {
                jira.SetStatus(key, "done");
                request.SyncTicket(HelpdeskTicketStatus.Done, [], now, now);
            }
        }

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        return request.Id;
    }

    private Task<string> TicketOfAsync(Guid requestId) => factory.ExecuteDbContextAsync(async db =>
        (await db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(request => request.Id == requestId, Ct)).TicketKey!);

    private Task<List<HelpdeskReply>> RepliesOfAsync(Guid requestId) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskReply>().AsNoTracking().Where(reply => reply.RequestId == requestId).OrderBy(reply => reply.Id).ToListAsync(Ct));

    private Task RemoveAsync(params Guid[] requestIds) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.RemoveRange(await db.Set<HelpdeskReply>().Where(reply => requestIds.Contains(reply.RequestId)).ToListAsync(Ct));
        db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => requestIds.Contains(request.Id)).ToListAsync(Ct));
    });

    private async Task<(HttpClient Client, Guid Id, string Email)> AccountAsync(WebApplicationFactory<Program> api,
        IReadOnlyCollection<string> permissions, string displayName)
    {
        var email = TestEmails.Unique("helpdesk-join");
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, displayName, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id, email);
    }
}
