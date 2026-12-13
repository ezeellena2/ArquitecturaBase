using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La consulta a pedido a Jira por HTTP sobre PostgreSQL y un <see cref="SimulatedJira"/> compartido: 401, 403 y 404 apagado;
/// dos consultas en el mismo minuto, también desde dos hosts, buscan una sola vez; un ticket en curso deja su estado, sólo el
/// comentario <c>#cliente</c> sin la marca y lo nuevo; pasado un minuto se ven la edición y el borrado; con Jira caído la
/// consulta responde el error sin tocar nada, lo repite dentro del minuto sin llamar y al volver anda. El token no sale en los
/// logs ni en las respuestas. La fila de la consulta es una por base: cada test la deja como al principio y mueve el reloj de
/// la factory; los contadores de Jira son acumulados, así que se comparan diferencias.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskSyncTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Refresh = "/api/helpdesk/refresh";
    private const string Label = "cliente-pruebas";
    private readonly List<Guid> seeded = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await ResetSyncAsync();

    public async ValueTask DisposeAsync()
    {
        if (seeded.Count > 0)
        {
            await factory.InTransactionAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => seeded.Contains(request.Id)).ToListAsync(Ct));
            });
        }

        await ResetSyncAsync();
    }

    [Fact]
    public async Task The_refresh_answers_401_without_a_session_403_without_permission_200_with_it_and_404_when_the_module_is_off()
    {
        using var anonymous = factory.CreateClient();
        using var outsider = await AccountAsync(factory, []);
        using var person = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        using var offPerson = await AccountAsync(off, [HelpdeskPermissions.Request]);

        using var withoutSession = await anonymous.PostAsync(Refresh, null, Ct);
        using var withoutPermission = await outsider.PostAsync(Refresh, null, Ct);
        using var allowed = await person.PostAsync(Refresh, null, Ct);
        using var moduleOff = await offPerson.PostAsync(Refresh, null, Ct);

        Assert.Equal(
            (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.NotFound),
            (withoutSession.StatusCode, withoutPermission.StatusCode, allowed.StatusCode, moduleOff.StatusCode));
        var status = await allowed.ReadJsonAsync();
        Assert.True(status.GetProperty("syncing").GetBoolean());
        Assert.Equal(0, status.GetProperty("syncRevision").GetInt64());
        await ResponseContractCapture.WriteAsync(allowed, "helpdesk-refresh-requested", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
    }

    [Fact]
    public async Task Two_queries_in_the_same_minute_and_from_two_hosts_search_jira_once()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        using var one = await AccountAsync(first, [HelpdeskPermissions.Request]);
        using var other = await AccountAsync(second, [HelpdeskPermissions.Request]);
        var before = jira.SearchCalls;

        using var firstAnswer = await one.PostAsync(Refresh, null, Ct);
        using var sameHost = await one.PostAsync(Refresh, null, Ct);
        using var otherHost = await other.PostAsync(Refresh, null, Ct);


        Assert.All([firstAnswer, sameHost, otherHost], answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        Assert.Equal(0, jira.SearchCalls - before);
        await RunPendingAsync(second);
        Assert.Equal(1, jira.SearchCalls - before);

        factory.Clock.Advance(HelpdeskSync.MinimumInterval);
        using var later = await other.PostAsync(Refresh, null, Ct);

        Assert.Equal(HttpStatusCode.OK, later.StatusCode);
        await RunPendingAsync(first);
        Assert.Equal(2, jira.SearchCalls - before);
    }

    [Fact]
    public async Task An_in_progress_ticket_leaves_its_status_and_only_the_customer_comment_without_the_marker_as_news()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var person = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var key = await SeedAsync(jira);
        jira.SetStatus(key, "indeterminate");
        var customer = jira.AddComment(key, "#cliente Ya lo estamos viendo");
        jira.AddComment(key, "Nota interna: es el cliente de siempre");

        using var response = await person.PostAsync(Refresh, null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await RunPendingAsync(host);
        var request = await StoredAsync(key);
        Assert.Equal(HelpdeskTicketStatus.InProgress, request.TicketStatus);
        var comment = Assert.Single(request.SupportComments);
        Assert.Equal((customer, "Ya lo estamos viendo"), (comment.JiraCommentId, comment.Text));
        Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime, request.NewsAtUtc);
    }

    [Fact]
    public async Task After_a_minute_an_edit_a_new_comment_and_a_delete_in_jira_are_seen()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        using var person = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var key = await SeedAsync(jira);
        var edited = jira.AddComment(key, "#cliente Primera versión");
        var deleted = jira.AddComment(key, "#cliente Se borra");
        using var first = await person.PostAsync(Refresh, null, Ct);
        await RunPendingAsync(host);
        Assert.Equal(2, (await StoredAsync(key)).SupportComments.Count);

        factory.Clock.Advance(HelpdeskSync.MinimumInterval);
        jira.EditComment(key, edited, "#cliente Segunda versión");
        jira.DeleteComment(key, deleted);
        var added = jira.AddComment(key, "#cliente Un comentario nuevo");
        using var second = await person.PostAsync(Refresh, null, Ct);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        await RunPendingAsync(host);
        var comments = (await StoredAsync(key)).SupportComments.ToDictionary(comment => comment.JiraCommentId, comment => comment.Text);
        Assert.Equal(new Dictionary<string, string> { [edited] = "Segunda versión", [added] = "Un comentario nuevo" }, comments);
    }

    [Fact]
    public async Task With_jira_down_the_query_answers_the_error_changes_nothing_repeats_inside_the_minute_and_works_again_when_jira_is_back()
    {
        var jira = NewJira();
        var logs = new HelpdeskLogCapture();
        await using var host = Host(jira, logs);
        using var person = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var key = await SeedAsync(jira);
        jira.SetStatus(key, "done");
        jira.AddComment(key, "#cliente Listo, probalo");
        jira.Down = true;
        var before = jira.CallsReceived;
        var answers = new List<string>();

        using var failed = await person.PostAsync(Refresh, null, Ct);
        answers.Add(await failed.Content.ReadAsStringAsync(Ct));
        await RunPendingAsync(host);
        using var repeated = await person.PostAsync(Refresh, null, Ct);
        answers.Add(await repeated.Content.ReadAsStringAsync(Ct));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (failed.StatusCode, repeated.StatusCode));
        Assert.False((await failed.ReadJsonAsync()).GetProperty("lastSyncFailed").GetBoolean());
        Assert.True((await repeated.ReadJsonAsync()).GetProperty("lastSyncFailed").GetBoolean());
        await ResponseContractCapture.WriteAsync(repeated, "helpdesk-refresh-failed", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        // A single call: Jira was down at the first one and the second never went out.
        Assert.Equal(1, jira.CallsReceived - before);
        var untouched = await StoredAsync(key);
        Assert.Null(untouched.TicketStatus);
        Assert.Empty(untouched.SupportComments);
        Assert.Null(untouched.NewsAtUtc);

        jira.Down = false;
        factory.Clock.Advance(HelpdeskSync.MinimumInterval);
        using var recovered = await person.PostAsync(Refresh, null, Ct);

        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        await RunPendingAsync(host);
        var saved = await StoredAsync(key);
        Assert.Equal(HelpdeskTicketStatus.Done, saved.TicketStatus);
        Assert.Equal("Listo, probalo", Assert.Single(saved.SupportComments).Text);

        Assert.NotEmpty(logs.Entries);
        foreach (var secret in new[] { HelpdeskTestModule.ApiToken, jira.BasicCredentials })
        {
            Assert.DoesNotContain(logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(answers, answer => answer.Contains(secret, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(logs.Entries, entry => entry.Contains("Listo, probalo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_openapi_declares_the_refresh_status_and_not_found()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var post = document.GetProperty("paths").GetProperty(Refresh).GetProperty("post").GetProperty("responses");
        Assert.True(post.TryGetProperty("200", out _));
        Assert.True(post.TryGetProperty("404", out _));
    }

    [Fact]
    public async Task Done_records_jira_status_category_change_date_reopening_clears_it_and_404_on_opened_request_marks_deleted()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (owner, ownerId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request]);
        var (colleague, colleagueId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request]);

        var doneKey = await SeedForUserAsync(jira, ownerId);
        var doneRequest = await StoredAsync(doneKey);
        var deletedKey = await SeedForUserAsync(jira, ownerId);
        var deletedRequest = await StoredAsync(deletedKey);

        factory.Clock.Advance(TimeSpan.FromMinutes(10));
        var closedInJira = TruncateToMilliseconds(factory.Clock.GetUtcNow().UtcDateTime);
        jira.SetStatus(doneKey, "done");
        factory.Clock.Advance(TimeSpan.FromMinutes(5));

        using var firstRefresh = await owner.PostAsync(Refresh, null, Ct);
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);
        await RunPendingAsync(host);
        Assert.Equal(closedInJira, (await StoredAsync(doneKey)).ClosedAtUtc);

        // Delete SOP in Jira, then within the same minute: the colleague cannot open the closed request of the owner, so asking for
        // it does not reach Jira; the open one they can open (HelpdeskAccessPolicy), so asking for it marks it deleted (AB-258).
        jira.DeleteIssue(deletedKey);
        factory.Clock.Advance(TimeSpan.FromSeconds(5));
        var callsBefore = jira.CallsReceived;
        using var closedByColleague = await colleague.PostAsJsonAsync(Refresh, new { requestId = doneRequest.Id }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, closedByColleague.StatusCode);
        Assert.Equal(callsBefore, jira.CallsReceived);

        var deletedMoment = factory.Clock.GetUtcNow().UtcDateTime;
        using var byColleague = await colleague.PostAsJsonAsync(Refresh, new { requestId = deletedRequest.Id }, Ct);
        Assert.Equal(HttpStatusCode.OK, byColleague.StatusCode);
        await RunPendingAsync(host, deletedRequest.Id, colleagueId);
        var afterDelete = await StoredAsync(deletedKey);
        Assert.Equal(HelpdeskTicketStatus.Deleted, afterDelete.TicketStatus);
        Assert.Equal(deletedMoment, afterDelete.ClosedAtUtc);

        // Reopening SOP in Jira clears ClosedAtUtc on the next query.
        factory.Clock.Advance(HelpdeskSync.MinimumInterval);
        jira.SetStatus(doneKey, "indeterminate");
        using var reopenRefresh = await owner.PostAsync(Refresh, null, Ct);
        Assert.Equal(HttpStatusCode.OK, reopenRefresh.StatusCode);
        await RunPendingAsync(host);
        var reopened = await StoredAsync(doneKey);
        Assert.Equal(HelpdeskTicketStatus.InProgress, reopened.TicketStatus);
        Assert.Null(reopened.ClosedAtUtc);
    }

    [Fact]
    public async Task A_follower_opening_a_resolved_request_whose_ticket_was_deleted_in_jira_marks_it_deleted()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (follower, followerId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request]);
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda " + key, "Lo que pasó.", Guid.CreateVersion7(), "Ana Pruebas",
            "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], now).Value;
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        Assert.True(request.Join(followerId, "Bruno Pruebas", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null, now).IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], now, now);
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        jira.AddIssue(key, Label);
        jira.DeleteIssue(key);

        using var opened = await follower.PostAsJsonAsync(Refresh, new { requestId = request.Id }, Ct);

        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        await RunPendingAsync(host, request.Id, followerId);
        Assert.Equal(HelpdeskTicketStatus.Deleted, (await StoredAsync(key)).TicketStatus);
    }

    [Fact]
    public async Task Opening_a_request_inside_the_minute_saves_its_changed_status_closure_date_and_customer_comments()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (owner, ownerId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request]);
        var key = await SeedForUserAsync(jira, ownerId);
        var request = await StoredAsync(key);

        using var initial = await owner.PostAsync(Refresh, null, Ct);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        await RunPendingAsync(host);

        factory.Clock.Advance(TimeSpan.FromSeconds(10));
        var closedInJira = TruncateToMilliseconds(factory.Clock.GetUtcNow().UtcDateTime);
        jira.SetStatus(key, "done");
        jira.AddComment(key, "#cliente Quedó corregido");
        jira.AddComment(key, "Nota interna");

        using var opened = await owner.PostAsJsonAsync(Refresh, new { requestId = request.Id }, Ct);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        await RunPendingAsync(host, request.Id, ownerId);

        var saved = await StoredAsync(key);
        Assert.Equal(HelpdeskTicketStatus.Done, saved.TicketStatus);
        Assert.Equal(closedInJira, saved.ClosedAtUtc);
        Assert.Equal("Quedó corregido", Assert.Single(saved.SupportComments).Text);
        Assert.NotNull(saved.NewsAtUtc);
    }

    [Fact]
    public async Task The_scheduled_query_asks_every_two_minutes_while_an_open_ticket_had_activity_in_the_last_day_and_hourly_otherwise()
    {
        var isolated = factory.NewDatabaseConnectionString("helpdesk_scheduled");
        await ApiFactory.CreateSchemaAsync(isolated, Ct);
        var jira = NewJira();
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", isolated)
                .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));
            await host.Services.SeedDatabaseAsync(Ct);
            var before = jira.SearchCalls;

            // Without an open ticket the job never asks Jira.
            Assert.False(await ScheduledRoundAsync(host));

            // A ticket sent now: every tick of the job asks.
            var key = await SeedInAsync(host, jira);
            Assert.True(await ScheduledRoundAsync(host));
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.True(await ScheduledRoundAsync(host));

            // A day without activity: an hour since the last query asks once, and the next ticks wait for the next hour.
            factory.Clock.Advance(HelpdeskSync.ActivityWindow);
            Assert.True(await ScheduledRoundAsync(host));
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.False(await ScheduledRoundAsync(host));
            factory.Clock.Advance(HelpdeskSync.IdleQueryInterval - TimeSpan.FromMinutes(2));
            Assert.True(await ScheduledRoundAsync(host));

            // The support moves the ticket in Jira: the hourly query saves it, and then it has activity again.
            jira.SetStatus(key, "indeterminate");
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.False(await ScheduledRoundAsync(host));
            factory.Clock.Advance(HelpdeskSync.IdleQueryInterval - TimeSpan.FromMinutes(2));
            Assert.True(await ScheduledRoundAsync(host));
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.True(await ScheduledRoundAsync(host));

            Assert.Equal(6, jira.SearchCalls - before);
            await using var scope = host.Services.CreateAsyncScope();
            var saved = Assert.Single(await scope.ServiceProvider.GetRequiredService<IHelpdeskRequestRepository>().ListForSyncAsync([key], Ct));
            Assert.Equal(HelpdeskTicketStatus.InProgress, saved.TicketStatus);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(isolated);
        }
    }

    // One tick of helpdesk-jira-sync: true if it queued a round, which runs here as the queue would.
    private static async Task<bool> ScheduledRoundAsync(WebApplicationFactory<Program> host)
    {
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IHelpdeskSyncQueueService>().RequestScheduledAsync(Ct);
        }

        await using var round = host.Services.CreateAsyncScope();
        var status = await round.ServiceProvider.GetRequiredService<IHelpdeskSyncReader>().FindStatusAsync(Ct);
        if (status.PendingRequestId is not { } messageId) return false;

        await round.ServiceProvider.GetRequiredService<IHelpdeskSyncRoundService>().RunAsync(new HelpdeskSyncPending(messageId, null, null), Ct);
        return true;
    }

    // A received request with its ticket in Jira, in the database of the host, sent at the time of the factory.
    private async Task<string> SeedInAsync(WebApplicationFactory<Program> host, SimulatedJira jira)
    {
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        jira.AddIssue(key, Label);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda " + key, "Lo que pasó.", Guid.CreateVersion7(),
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], factory.Clock.GetUtcNow().UtcDateTime).Value;
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        await using var scope = host.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
        {
            scope.ServiceProvider.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(saved.IsSuccess);
        return key;
    }

    private async Task RunPendingAsync(WebApplicationFactory<Program> host, Guid? requestId = null, Guid? actorId = null)
    {
        var pending = await factory.ExecuteScopeAsync(
            services => services.GetRequiredService<IHelpdeskSyncReader>().FindStatusAsync(Ct));
        var messageId = Assert.IsType<Guid>(pending.PendingRequestId);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IHelpdeskSyncRoundService>()
            .RunAsync(new HelpdeskSyncPending(messageId, requestId, actorId), Ct);
    }

    private static DateTime TruncateToMilliseconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);

    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    private WebApplicationFactory<Program> Host(SimulatedJira jira, HelpdeskLogCapture? logs = null) => factory.WithWebHostBuilder(builder => builder
        .ConfigureTestServices(services =>
        {
            HelpdeskTestModule.UseJira(services, jira);
            if (logs is not null) services.AddSingleton<ILoggerProvider>(logs);
        }));

    // A request of the installation with its ticket in Jira, with a key of its own: the ticket key is unique in the database.
    private Task<string> SeedAsync(SimulatedJira jira) => SeedForUserAsync(jira, Guid.CreateVersion7());

    private async Task<string> SeedForUserAsync(SimulatedJira jira, Guid requesterUserId)
    {
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        jira.AddIssue(key, Label);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda " + key, "Lo que pasó.", requesterUserId, "Ana Pruebas",
            "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], factory.Clock.GetUtcNow().UtcDateTime).Value;
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        return key;
    }

    private async Task<HelpdeskRequest> StoredAsync(string key) => Assert.Single(await factory.InTransactionAsync(services =>
        services.GetRequiredService<IHelpdeskRequestRepository>().ListForSyncAsync([key], Ct)));

    // The row of the query is one per database: every test starts and ends with the one the migration seeds. It is not auditable.
    private async Task ResetSyncAsync() => await factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
        """UPDATE "HelpdeskSyncs" SET "QueriedAtUtc" = NULL, "CheckedUpToUtc" = NULL, "LastQueryFailed" = FALSE, "PendingRequestId" = NULL, "RequestedAtUtc" = NULL, "SyncRevision" = 0""", Ct));

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<HttpClient> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions) =>
        (await AccountWithIdAsync(api, permissions)).Client;

    private async Task<(HttpClient Client, Guid Id)> AccountWithIdAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-sync")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
