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
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La respuesta de quien pidió por HTTP sobre PostgreSQL y un <see cref="SimulatedJira"/> compartido: 401, 403, 404 apagado,
/// inexistente y ajeno, 409 sin ticket, 400 vacía o larga y 202 «Enviando» (se exporta); el worker la comenta con el nombre y la
/// marca y queda «Enviada»; una respuesta perdida al comentar deja un solo comentario después de buscar su marca, también con dos
/// hosts a la vez; y después de los intentos queda «No se pudo enviar» con <c>/health</c> en Degraded. Cada test borra lo suyo.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskReplyTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Label = "cliente-pruebas";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_reply_answers_401_403_404_409_and_400_and_202_sending_for_my_request_with_its_ticket()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var anonymous = host.CreateClient();
        var (outsider, _) = await AccountAsync(host, []);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (other, _) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var withTicket = await SeedAsync(jira, personId, "Ana Pruebas");
        var withoutTicket = await SeedAsync(jira, personId, "Ana Pruebas", ticket: false);
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (offPerson, _) = await AccountAsync(off, [HelpdeskPermissions.Request]);
        try
        {
            using var withoutSession = await anonymous.PostAsJsonAsync(Replies(withTicket), new { text = "Hola" }, Ct);
            using var withoutPermission = await outsider.PostAsJsonAsync(Replies(withTicket), new { text = "Hola" }, Ct);
            using var moduleOff = await offPerson.PostAsJsonAsync(Replies(withTicket), new { text = "Hola" }, Ct);
            using var missing = await person.PostAsJsonAsync(Replies(Guid.NewGuid()), new { text = "Hola" }, Ct);
            using var foreign = await other.PostAsJsonAsync(Replies(withTicket), new { text = "Hola" }, Ct);
            using var noTicket = await person.PostAsJsonAsync(Replies(withoutTicket), new { text = "Hola" }, Ct);
            using var empty = await person.PostAsJsonAsync(Replies(withTicket), new { text = "   " }, Ct);
            using var tooLong = await person.PostAsJsonAsync(Replies(withTicket), new { text = new string('a', HelpdeskReply.MaxTextLength + 1) }, Ct);

            Assert.Equal(
                (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound,
                    HttpStatusCode.Conflict, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest),
                (withoutSession.StatusCode, withoutPermission.StatusCode, moduleOff.StatusCode, missing.StatusCode, foreign.StatusCode,
                    noTicket.StatusCode, empty.StatusCode, tooLong.StatusCode));
            Assert.Equal("Helpdesk.Request.NotFound", (await foreign.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.Equal("Helpdesk.Reply.TicketMissing", (await noTicket.ReadJsonAsync()).GetProperty("code").GetString());
            Assert.True((await empty.ReadJsonAsync()).GetProperty("errors").TryGetProperty("text", out _));
            Assert.True((await tooLong.ReadJsonAsync()).GetProperty("errors").TryGetProperty("text", out _));
            Assert.Empty(await RepliesOfAsync(withTicket));

            using var accepted = await person.PostAsJsonAsync(Replies(withTicket), new { text = "  Gracias, quedo atenta  " }, Ct);
            await ResponseContractCapture.WriteAsync(accepted, "helpdesk-reply-accepted", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            Assert.Null(accepted.Headers.Location);
            var body = await accepted.ReadJsonAsync();
            var stored = Assert.Single(await RepliesOfAsync(withTicket));
            Assert.Equal((stored.Id, "requester", "Gracias, quedo atenta", "sending", "Ana Pruebas", true),
                (body.GetProperty("id").GetGuid(), body.GetProperty("author").GetString(), body.GetProperty("text").GetString(),
                    body.GetProperty("state").GetString(), body.GetProperty("authorName").GetString(), body.GetProperty("isMine").GetBoolean()));
            Assert.Equal((HelpdeskReplyState.Sending, "Ana Pruebas"), (stored.State, stored.AuthorName));
        }
        finally
        {
            await RemoveAsync(withTicket, withoutTicket);
        }
    }

    [Fact]
    public async Task A_follower_replies_with_202_and_the_comment_reaches_jira_with_their_account_name()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (_, ownerId) = await AccountAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        var (follower, followerId) = await AccountAsync(host, [HelpdeskPermissions.Request], "Bruno Pruebas");
        var (colleague, _) = await AccountAsync(host, [HelpdeskPermissions.Request], "Carla Pruebas");
        var request = await SeedFollowedAsync(jira, ownerId, followerId);
        try
        {
            // A colleague who does not follow the open request cannot reply (404), even though they can open the request.
            using var notFollowing = await colleague.PostAsJsonAsync(Replies(request), new { text = "Intento responder sin sumarme" }, Ct);
            Assert.Equal(HttpStatusCode.NotFound, notFollowing.StatusCode);

            using var accepted = await follower.PostAsJsonAsync(Replies(request), new { text = "Aporto el caso desde mi pantalla" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var body = await accepted.ReadJsonAsync();
            Assert.Equal(("Bruno Pruebas", true), (body.GetProperty("authorName").GetString(), body.GetProperty("isMine").GetBoolean()));

            await Worker(host).ProcessDueAsync(Ct);

            var comment = Assert.Single(Ticket(jira, await TicketOfAsync(request)).Comments);
            Assert.Contains("Respondió: Bruno Pruebas", comment.Text, StringComparison.Ordinal);
            Assert.Contains("Aporto el caso desde mi pantalla", comment.Text, StringComparison.Ordinal);
        }
        finally
        {
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task The_worker_comments_with_the_name_and_the_marker_and_the_reply_ends_sent_and_shown_in_the_detail()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(jira, personId, "Ana Pruebas");
        try
        {
            using var accepted = await person.PostAsJsonAsync(Replies(request), new { text = "Gracias, quedo atenta" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var replyId = (await accepted.ReadJsonAsync()).GetProperty("id").GetGuid();
            var before = jira.CommentCreates;

            await Worker(host).ProcessDueAsync(Ct);

            Assert.Equal(1, jira.CommentCreates - before);
            var comment = Assert.Single(Ticket(jira, await TicketOfAsync(request)).Comments);
            Assert.Contains("Respondió: Ana Pruebas", comment.Text, StringComparison.Ordinal);
            Assert.Contains($"Marca: respuesta-{replyId:D}", comment.Text, StringComparison.Ordinal);
            Assert.Contains("Gracias, quedo atenta", comment.Text, StringComparison.Ordinal);
            var stored = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal((HelpdeskReplyState.Sent, comment.Id), (stored.State, stored.CommentId));

            await Worker(host).ProcessDueAsync(Ct);
            Assert.Equal(1, jira.CommentCreates - before);

            using var detail = await person.GetAsync($"{Requests}/{request}", Ct);
            var message = (await detail.ReadJsonAsync()).GetProperty("messages").EnumerateArray().Single(item => item.GetProperty("author").GetString() == "requester");
            Assert.Equal("sent", message.GetProperty("state").GetString());
        }
        finally
        {
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task A_reply_whose_response_was_lost_leaves_one_comment_after_searching_its_marker()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        var (person, personId) = await AccountAsync(first, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(jira, personId, "Ana Pruebas");
        try
        {
            using var accepted = await person.PostAsJsonAsync(Replies(request), new { text = "Se perdió la respuesta" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var (creates, reads) = (jira.CommentCreates, jira.CommentReads);

            jira.LoseNextCommentResponse();
            await Worker(first).ProcessDueAsync(Ct);

            var key = await TicketOfAsync(request);
            Assert.Equal(1, jira.CommentCreates - creates);
            var lost = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal((HelpdeskReplyState.Sending, 1, true), (lost.State, lost.Attempts, lost.LastAttemptUncertain));

            // Not due yet: nobody tries. Once it is, the other host searches the marker, finds the comment and creates nothing.
            await Worker(second).ProcessDueAsync(Ct);
            Assert.Equal(1, jira.CommentCreates - creates);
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
    public async Task Two_hosts_on_the_same_reply_leave_a_single_comment()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        var (person, personId) = await AccountAsync(first, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(jira, personId, "Ana Pruebas");
        try
        {
            using var accepted = await person.PostAsJsonAsync(Replies(request), new { text = "Una sola vez" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var creates = jira.CommentCreates;

            jira.Hold();
            var rounds = new[] { first, second }.Select(host => Task.Run(() => Worker(host).ProcessDueAsync(Ct), Ct)).ToArray();
            await jira.Arrived.WaitAsync(Patience, Ct);

            // The one holding the reservation waits for Jira; the other one finds nothing to do and ends.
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
    public async Task After_its_attempts_a_reply_is_failed_with_health_degraded_and_it_is_sent_when_jira_comes_back()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(jira, personId, "Ana Pruebas");
        try
        {
            using var accepted = await person.PostAsJsonAsync(Replies(request), new { text = "Jira está caído" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

            jira.Down = true;
            for (var attempt = 1; attempt <= HelpdeskRequest.FailedFromAttempt; attempt++)
            {
                factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
                await Worker(host).ProcessDueAsync(Ct);
            }

            var failed = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal((HelpdeskReplyState.Failed, HelpdeskRequest.FailedFromAttempt), (failed.State, failed.Attempts));
            Assert.Equal(HealthStatus.Degraded, await HelpdeskEntryAsync(host));

            jira.Down = false;
            factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
            await Worker(host).ProcessDueAsync(Ct);

            var sent = Assert.Single(await RepliesOfAsync(request));
            Assert.Equal(HelpdeskReplyState.Sent, sent.State);
            Assert.Single(Ticket(jira, await TicketOfAsync(request)).Comments);
            Assert.Equal(HealthStatus.Healthy, await HelpdeskEntryAsync(host));
        }
        finally
        {
            jira.Down = false;
            await RemoveAsync(request);
        }
    }

    [Fact]
    public async Task The_openapi_document_declares_the_reply()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var post = document.GetProperty("paths").GetProperty(Requests + "/{id}/replies").GetProperty("post").GetProperty("responses");
        foreach (var status in new[] { "400", "404", "409" }) Assert.True(post.TryGetProperty(status, out _), status);
        Assert.Contains("HelpdeskMessageResponse",
            post.GetProperty("202").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString(),
            StringComparison.Ordinal);
    }

    private static SimulatedJiraIssue Ticket(SimulatedJira jira, string key) => jira.Issues.Single(issue => issue.Key == key);

    private static string Replies(Guid requestId) => $"{Requests}/{requestId}/replies";

    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    // A host of the Api over the database of the factory, with the shared Jira; the worker runs alone only when asked.
    private WebApplicationFactory<Program> Host(SimulatedJira jira) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", "false")
        .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

    private static HelpdeskDispatchBackgroundService Worker(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    private static async Task<HealthStatus> HelpdeskEntryAsync(WebApplicationFactory<Program> host)
    {
        var report = await host.Services.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Name == HelpdeskHealthCheck.Name, Ct);
        return report.Entries[HelpdeskHealthCheck.Name].Status;
    }

    // A request of the person; with its ticket (in Jira too, with a key of its own) it is «Recibido».
    private async Task<Guid> SeedAsync(SimulatedJira jira, Guid requester, string name, bool ticket = true)
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", requester, name, "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], factory.Clock.GetUtcNow().UtcDateTime).Value;
        if (ticket)
        {
            var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
            jira.AddIssue(key, Label);
            Assert.True(request.RecordTicket(key).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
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

    private async Task<Guid> SeedFollowedAsync(SimulatedJira jira, Guid requester, Guid follower)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", requester, "Ana Pruebas", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], now).Value;
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        jira.AddIssue(key, Label);
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        Assert.True(request.Join(follower, "Bruno Inicial", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null, now).IsSuccess);

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        return request.Id;
    }

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<(HttpClient Client, Guid Id)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions,
        string? displayName = "Ana Pruebas")
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-reply")).Value, null, false, displayName, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
