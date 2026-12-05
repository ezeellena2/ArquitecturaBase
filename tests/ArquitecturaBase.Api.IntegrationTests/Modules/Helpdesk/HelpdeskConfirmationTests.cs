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
/// «¿Se arregló?» (fase 6) por HTTP sobre PostgreSQL y un <see cref="SimulatedJira"/>: <c>POST .../confirmation</c> con 401, 403,
/// 404, 400 y 409 (también vencido el plazo), 202 (se exporta) y el detalle con <c>canConfirm</c> (se exporta); el worker comenta
/// «Se arregló» sin mover el ticket, y «Sigue pasando» lo vuelve a «Por hacer» antes de comentar una sola vez, aunque Jira pierda
/// la respuesta al moverlo o al comentar, sólo comenta si ya estaba abierto y, sin el permiso de mover, cuenta intentos hasta «No
/// se pudo enviar». Un pedido «Sistema» se ve con <c>helpdesk.readall</c> y nadie lo responde ni se suma (se exporta su detalle).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskConfirmationTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Label = "cliente-pruebas";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_confirmation_answers_401_403_404_400_and_409_and_202_while_the_detail_offers_it()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (outsider, _) = await AccountAsync(host, []);
        var (colleague, colleagueId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var mine = await SeedResolvedAsync(jira, personId);
        var foreign = await SeedResolvedAsync(jira, colleagueId);
        try
        {
            using var anonymous = host.CreateClient();
            using var unauthenticated = await anonymous.PostAsJsonAsync(Confirmation(mine.Id), new { @fixed = true }, Ct);
            using var forbidden = await outsider.PostAsJsonAsync(Confirmation(mine.Id), new { @fixed = true }, Ct);
            Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden), (unauthenticated.StatusCode, forbidden.StatusCode));

            using var detail = await person.GetAsync($"{Requests}/{mine.Id}", Ct);
            await ResponseContractCapture.WriteAsync(detail, "helpdesk-request-detail-confirm", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
            Assert.True((await detail.ReadJsonAsync()).GetProperty("canConfirm").GetBoolean());
            using var colleagueDetail = await colleague.GetAsync($"{Requests}/{foreign.Id}", Ct);
            Assert.True((await colleagueDetail.ReadJsonAsync()).GetProperty("canConfirm").GetBoolean());

            using var withoutText = await person.PostAsJsonAsync(Confirmation(mine.Id), new { @fixed = false, text = "  " }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, withoutText.StatusCode);
            Assert.True((await withoutText.ReadJsonAsync()).GetProperty("errors").TryGetProperty("text", out _));

            using var notMine = await person.PostAsJsonAsync(Confirmation(foreign.Id), new { @fixed = true }, Ct);
            using var missing = await person.PostAsJsonAsync(Confirmation(Guid.CreateVersion7()), new { @fixed = true }, Ct);
            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (notMine.StatusCode, missing.StatusCode));

            using var accepted = await person.PostAsJsonAsync(Confirmation(mine.Id), new { @fixed = true }, Ct);
            await ResponseContractCapture.WriteAsync(accepted, "helpdesk-confirmation-accepted", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            var message = await accepted.ReadJsonAsync();
            Assert.Equal(("Se arregló.", "fixed", "sending", true), (message.GetProperty("text").GetString(),
                message.GetProperty("kind").GetString(), message.GetProperty("state").GetString(), message.GetProperty("isMine").GetBoolean()));

            using var again = await person.PostAsJsonAsync(Confirmation(mine.Id), new { @fixed = false, text = "Sigue" }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Equal(HelpdeskRequestErrors.ConfirmationNotDue.Code, (await again.ReadJsonAsync()).GetProperty("code").GetString());

            using var answered = await person.GetAsync($"{Requests}/{mine.Id}", Ct);
            var answeredJson = await answered.ReadJsonAsync();
            Assert.False(answeredJson.TryGetProperty("canConfirm", out _));
            Assert.Contains(answeredJson.GetProperty("messages").EnumerateArray(), item => item.TryGetProperty("kind", out var kind) && kind.GetString() == "fixed");
        }
        finally
        {
            await RemoveAsync(mine.Id, foreign.Id);
        }
    }

    [Fact]
    public async Task Past_the_days_of_the_settings_the_question_goes_away_and_the_confirmation_conflicts()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var expired = await SeedResolvedAsync(jira, personId, factory.Clock.GetUtcNow().UtcDateTime.AddDays(-HelpdeskSettings.ConfirmationDaysRange.Default));
        try
        {
            using var detail = await person.GetAsync($"{Requests}/{expired.Id}", Ct);
            Assert.False((await detail.ReadJsonAsync()).TryGetProperty("canConfirm", out _));

            using var late = await person.PostAsJsonAsync(Confirmation(expired.Id), new { @fixed = true }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
            Assert.Equal(HelpdeskRequestErrors.ConfirmationNotDue.Code, (await late.ReadJsonAsync()).GetProperty("code").GetString());
        }
        finally
        {
            await RemoveAsync(expired.Id);
        }
    }

    [Fact]
    public async Task Fixed_only_comments_and_still_happening_moves_the_ticket_back_and_comments_once()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var fixedOne = await SeedResolvedAsync(jira, personId);
        var stillOne = await SeedResolvedAsync(jira, personId);
        try
        {
            Assert.Equal(HttpStatusCode.Accepted, (await person.PostAsJsonAsync(Confirmation(fixedOne.Id), new { @fixed = true }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted,
                (await person.PostAsJsonAsync(Confirmation(stillOne.Id), new { @fixed = false, text = "Sigue sin guardar" }, Ct)).StatusCode);
            var moves = jira.TransitionCalls;

            await Worker(host).ProcessDueAsync(Ct);
            await Worker(host).ProcessDueAsync(Ct);

            Assert.Equal(1, jira.TransitionCalls - moves);
            var fixedComment = Assert.Single(Ticket(jira, fixedOne.Key).Comments);
            Assert.Contains("Confirmó: Ana Pruebas", fixedComment.Text, StringComparison.Ordinal);
            Assert.Contains("Se arregló.", fixedComment.Text, StringComparison.Ordinal);
            Assert.Equal("done", Ticket(jira, fixedOne.Key).CategoryKey);
            var stillComment = Assert.Single(Ticket(jira, stillOne.Key).Comments);
            Assert.Contains("Reabrió: Ana Pruebas", stillComment.Text, StringComparison.Ordinal);
            Assert.Contains("Sigue pasando. Sigue sin guardar", stillComment.Text, StringComparison.Ordinal);
            Assert.Equal("new", Ticket(jira, stillOne.Key).CategoryKey);

            Assert.Equal((HelpdeskTicketStatus.Done, HelpdeskTicketStatus.ToDo), ((await StoredAsync(fixedOne.Id)).TicketStatus, (await StoredAsync(stillOne.Id)).TicketStatus));
            using var reopened = await person.GetAsync($"{Requests}/{stillOne.Id}", Ct);
            Assert.Equal("received", (await reopened.ReadJsonAsync()).GetProperty("state").GetString());
            Assert.All(await RepliesOfAsync(fixedOne.Id, stillOne.Id), reply => Assert.Equal(HelpdeskReplyState.Sent, reply.State));
        }
        finally
        {
            await RemoveAsync(fixedOne.Id, stillOne.Id);
        }
    }

    [Fact]
    public async Task A_lost_answer_of_jira_when_moving_or_commenting_is_not_repeated_an_open_ticket_is_only_commented_and_none_stays_resolved()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var lostMove = await SeedResolvedAsync(jira, personId);
        var lostComment = await SeedResolvedAsync(jira, personId);
        var alreadyOpen = await SeedResolvedAsync(jira, personId);
        try
        {
            jira.SetStatus(alreadyOpen.Key, "indeterminate");
            foreach (var request in new[] { lostMove, lostComment, alreadyOpen })
            {
                using var accepted = await person.PostAsJsonAsync(Confirmation(request.Id), new { @fixed = false, text = "Sigue pasando igual" }, Ct);
                Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            }

            // One move and one comment lose their answer; the retry reads the status and the comments before doing anything again.
            var moves = jira.TransitionCalls;
            jira.LoseNextTransitionResponse();
            jira.LoseNextCommentResponse();
            await Worker(host).ProcessDueAsync(Ct);
            factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
            await Worker(host).ProcessDueAsync(Ct);

            Assert.Equal(2, jira.TransitionCalls - moves);
            foreach (var request in new[] { lostMove, lostComment, alreadyOpen })
            {
                Assert.Single(Ticket(jira, request.Key).Comments);
                Assert.Equal(HelpdeskReplyState.Sent, Assert.Single(await RepliesOfAsync(request.Id)).State);
            }

            Assert.Equal(("new", "new", "indeterminate"),
                (Ticket(jira, lostMove.Key).CategoryKey, Ticket(jira, lostComment.Key).CategoryKey, Ticket(jira, alreadyOpen.Key).CategoryKey));

            // The retry of the lost move finds it open, like the ticket that was already open: none stays «Resuelto» in the app.
            foreach (var request in new[] { lostMove, lostComment, alreadyOpen })
            {
                var stored = await StoredAsync(request.Id);
                Assert.Equal((HelpdeskTicketStatus.ToDo, (DateTime?)null), (stored.TicketStatus, stored.ClosedAtUtc));
            }
        }
        finally
        {
            await RemoveAsync(lostMove.Id, lostComment.Id, alreadyOpen.Id);
        }
    }

    [Fact]
    public async Task Without_the_permission_to_move_tickets_still_happening_counts_failed_attempts_until_it_cannot_be_sent()
    {
        var jira = NewJira();
        jira.WithoutTransitionPermission = true;
        await using var host = Host(jira);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedResolvedAsync(jira, personId);
        try
        {
            using var accepted = await person.PostAsJsonAsync(Confirmation(request.Id), new { @fixed = false, text = "Sigue" }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Worker(host).ProcessDueAsync(Ct);
                factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
            }

            var failed = Assert.Single(await RepliesOfAsync(request.Id));
            Assert.Equal((HelpdeskReplyState.Failed, 5), (failed.State, failed.Attempts));
            Assert.Empty(Ticket(jira, request.Key).Comments);
            Assert.Equal("done", Ticket(jira, request.Key).CategoryKey);
        }
        finally
        {
            await RemoveAsync(request.Id);
        }
    }

    [Fact]
    public async Task A_system_request_is_read_with_readall_and_nobody_answers_joins_or_confirms_it()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (admin, _) = await AccountAsync(host, [HelpdeskPermissions.ReadAll]);
        var system = await SeedSystemAsync(jira);
        try
        {
            using var detail = await admin.GetAsync($"{Requests}/{system}", Ct);
            await ResponseContractCapture.WriteAsync(detail, "helpdesk-request-detail-system", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
            var json = await detail.ReadJsonAsync();
            Assert.Equal("system", json.GetProperty("origin").GetString());
            Assert.False(json.TryGetProperty("requesterName", out _));
            foreach (var flag in new[] { "canJoin", "canReply", "canConfirm", "isFollowing" }) Assert.False(json.TryGetProperty(flag, out _));
            var recurred = Assert.Single(json.GetProperty("messages").EnumerateArray());
            Assert.Equal(("requester", "recurred"), (recurred.GetProperty("author").GetString(), recurred.GetProperty("kind").GetString()));

            using var reply = await admin.PostAsJsonAsync($"{Requests}/{system}/replies", new { text = "Hola" }, Ct);
            using var join = await admin.PostAsJsonAsync($"{Requests}/{system}/joins",
                new { text = (string?)null, screenName = "Soporte", screenPath = "/soporte", lastTraceId = (string?)null }, Ct);
            using var confirm = await admin.PostAsJsonAsync(Confirmation(system), new { @fixed = true }, Ct);
            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.Conflict), (reply.StatusCode, join.StatusCode, confirm.StatusCode));
        }
        finally
        {
            await RemoveAsync(system);
        }
    }

    [Fact]
    public async Task The_openapi_document_declares_the_confirmation()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var responses = document.GetProperty("paths").GetProperty(Requests + "/{id}/confirmation").GetProperty("post").GetProperty("responses");

        Assert.Equal("#/components/schemas/HelpdeskMessageResponse",
            responses.GetProperty("202").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "404", "409" }) Assert.True(responses.TryGetProperty(status, out _), status);
    }

    private static string Confirmation(Guid requestId) => $"{Requests}/{requestId}/confirmation";

    private static SimulatedJiraIssue Ticket(SimulatedJira jira, string key) => jira.Issues.Single(issue => issue.Key == key);

    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    private WebApplicationFactory<Program> Host(SimulatedJira jira) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", "false")
        .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

    private static HelpdeskDispatchBackgroundService Worker(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    // A problem of the person, resolved in Jira and in the app at resolvedAtUtc (now, by default).
    private async Task<(Guid Id, string Key)> SeedResolvedAsync(SimulatedJira jira, Guid requester, DateTime? resolvedAtUtc = null)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", requester, "Ana Pruebas", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], (resolvedAtUtc ?? now).AddHours(-1)).Value;
        var key = NewKey();
        jira.AddIssue(key, Label);
        jira.SetStatus(key, "done");
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], now, resolvedAtUtc ?? now);
        await AddAsync(request);
        return (request.Id, key);
    }

    // A «Sistema» request resolved in Jira whose failure came back: the message that reopens it, without an author.
    private async Task<Guid> SeedSystemAsync(SimulatedJira jira)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var fingerprint = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var request = HelpdeskRequest.CreateSystem(fingerprint, "api/forms/{id}", "System.InvalidOperationException",
            "00-7c1e9a40d2b84f6c9e0a3b5d6f718293-1a2b3c4d5e6f7081-01", "abc1234", now.AddHours(-2)).Value;
        var key = NewKey();
        jira.AddIssue(key, Label);
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], now.AddHours(-1), now.AddHours(-1));
        var recurred = Assert.IsType<HelpdeskReply>(request.Recur("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", now));
        await AddAsync(request, recurred);
        return request.Id;
    }

    private Task AddAsync(HelpdeskRequest request, params HelpdeskReply[] replies) => factory.InTransactionAsync(services =>
    {
        services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
        foreach (var reply in replies) services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
        return Task.CompletedTask;
    });

    private static string NewKey() => "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private Task<HelpdeskRequest> StoredAsync(Guid requestId) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(request => request.Id == requestId, Ct));

    private Task<List<HelpdeskReply>> RepliesOfAsync(params Guid[] requestIds) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskReply>().AsNoTracking().Where(reply => requestIds.Contains(reply.RequestId)).OrderBy(reply => reply.Id).ToListAsync(Ct));

    private Task RemoveAsync(params Guid[] requestIds) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.RemoveRange(await db.Set<HelpdeskReply>().Where(reply => requestIds.Contains(reply.RequestId)).ToListAsync(Ct));
        db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => requestIds.Contains(request.Id)).ToListAsync(Ct));
    });

    private async Task<(HttpClient Client, Guid Id)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-confirm")).Value, null, false, "Ana Pruebas", "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
