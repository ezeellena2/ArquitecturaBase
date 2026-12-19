using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// La consulta a pedido a Jira con un Jira falso y el reloj controlado: la primera mira todo y guarda el estado y los
/// comentarios, una segunda dentro del minuto no llama a Jira, una falla no toca los pedidos y se repite dentro del minuto,
/// y una consulta vieja que contesta tarde no pisa a la nueva.
/// </summary>
public sealed class HelpdeskSyncServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_query_looks_at_everything_and_saves_the_status_and_the_comments_as_news()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest("SOP-1");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.InProgress, [Comment("100", "Ya lo estamos viendo")]);

        var result = await fixture.Service().RefreshAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([(int?)null], fixture.Jira.Windows);
        Assert.Equal(HelpdeskTicketStatus.InProgress, request.TicketStatus);
        Assert.Equal("Ya lo estamos viendo", Assert.Single(request.SupportComments).Text);
        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime, request.NewsAtUtc);
        Assert.Equal(["commit", "changes", "comments:SOP-1", "commit"], fixture.Events);
        Assert.Equal(CommitPolicy.OnSuccess, fixture.UnitOfWork.LastPolicy);
    }

    [Fact]
    public async Task A_ticket_without_a_request_is_ignored_and_a_request_without_a_change_is_untouched()
    {
        var fixture = new Fixture();
        var untouched = fixture.AddRequest("SOP-2");
        fixture.Jira.Tickets["SOP-9"] = (HelpdeskTicketStatus.Done, []);

        var result = await fixture.Service().RefreshAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(untouched.TicketStatus);
        Assert.Null(untouched.NewsAtUtc);
    }

    [Fact]
    public async Task A_second_query_in_the_same_minute_does_not_call_jira_and_after_a_minute_looks_back_from_the_last_one()
    {
        var fixture = new Fixture();
        fixture.AddRequest("SOP-1");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.ToDo, []);
        await fixture.Service().RefreshAsync(Ct);
        var calls = fixture.Jira.Windows.Count;

        fixture.Time.Advance(TimeSpan.FromSeconds(59));
        var early = await fixture.Service().RefreshAsync(Ct);

        Assert.True(early.IsSuccess);
        Assert.Equal(calls, fixture.Jira.Windows.Count);

        fixture.Time.Advance(TimeSpan.FromSeconds(1));
        await fixture.Service().RefreshAsync(Ct);

        // The last one started a minute ago, plus the five minutes of margin of the search.
        Assert.Equal([null, 6], fixture.Jira.Windows);
    }

    [Fact]
    public async Task When_jira_fails_nothing_stored_changes_and_the_error_repeats_inside_the_minute_without_calling()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest("SOP-1");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.Done, [Comment("1", "Listo")]);
        fixture.Jira.ChangesFail = true;

        var first = await fixture.Service().RefreshAsync(Ct);
        var second = await fixture.Service().RefreshAsync(Ct);

        Assert.Equal(HelpdeskSyncErrors.JiraUnavailable.Code, first.Error.Code);
        Assert.Equal(HelpdeskSyncErrors.JiraUnavailable.Code, second.Error.Code);
        Assert.Single(fixture.Jira.Windows);
        Assert.Null(request.TicketStatus);
        Assert.Empty(request.SupportComments);
        Assert.True(fixture.Sync.LastQueryFailed);

        fixture.Time.Advance(HelpdeskSync.MinimumInterval);
        fixture.Jira.ChangesFail = false;
        var recovered = await fixture.Service().RefreshAsync(Ct);

        Assert.True(recovered.IsSuccess);
        Assert.False(fixture.Sync.LastQueryFailed);
        // The failed query was never saved, so the next one still looks at everything.
        Assert.Equal([null, null], fixture.Jira.Windows);
        Assert.Equal(HelpdeskTicketStatus.Done, request.TicketStatus);
    }

    [Fact]
    public async Task An_uncertain_comments_read_preserves_every_request_until_a_complete_refresh()
    {
        var fixture = new Fixture();
        var first = fixture.AddRequest("SOP-1");
        var second = fixture.AddRequest("SOP-2");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.ToDo, []);
        fixture.Jira.Tickets["SOP-2"] = (HelpdeskTicketStatus.InProgress, [Comment("1", "En revisión")]);
        Assert.True((await fixture.Service().RefreshAsync(Ct)).IsSuccess);

        fixture.Time.Advance(HelpdeskSync.MinimumInterval);
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.Done, []);
        fixture.Jira.Tickets["SOP-2"] = (HelpdeskTicketStatus.Done, [Comment("1", "Resuelto")]);
        fixture.Jira.CommentsFailFor = "SOP-2";

        var result = await fixture.Service().RefreshAsync(Ct);

        Assert.Equal(HelpdeskSyncErrors.JiraUnavailable.Code, result.Error.Code);
        Assert.Equal(HelpdeskTicketStatus.ToDo, first.TicketStatus);
        Assert.Equal(HelpdeskTicketStatus.InProgress, second.TicketStatus);
        Assert.Equal("En revisión", Assert.Single(second.SupportComments).Text);

        fixture.Time.Advance(HelpdeskSync.MinimumInterval);
        fixture.Jira.CommentsFailFor = null;
        Assert.True((await fixture.Service().RefreshAsync(Ct)).IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.Done, first.TicketStatus);
        Assert.Equal(HelpdeskTicketStatus.Done, second.TicketStatus);
        Assert.Equal("Resuelto", Assert.Single(second.SupportComments).Text);
    }

    [Fact]
    public async Task An_older_query_that_answers_late_does_not_overwrite_a_newer_one()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest("SOP-1");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.InProgress, []);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Jira.HoldFirstChanges = gate;

        var older = fixture.Service().RefreshAsync(Ct);
        await fixture.Jira.FirstChangesArrived.Task.WaitAsync(Ct);
        fixture.Time.Advance(HelpdeskSync.MinimumInterval);
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.Done, []);
        var newer = await fixture.Service().RefreshAsync(Ct);
        Assert.True(newer.IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.Done, request.TicketStatus);

        gate.SetResult();
        var late = await older;

        Assert.True(late.IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.Done, request.TicketStatus);
    }

    [Fact]
    public async Task With_the_connection_off_nobody_calls_jira_or_opens_a_boundary()
    {
        var fixture = new Fixture(enabled: false);

        var result = await fixture.Service().RefreshAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(fixture.Jira.Windows);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task Refreshing_a_request_whose_ticket_returns_404_marks_it_deleted_even_inside_the_minute_and_done_saves_closure_date()
    {
        var fixture = new Fixture();
        var closedInJira = fixture.Time.GetUtcNow().UtcDateTime.AddMinutes(-30);
        var doneRequest = fixture.AddReceivedRequest("SOP-1");
        var deletedRequest = fixture.AddReceivedRequest("SOP-2");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.Done, []);
        fixture.Jira.ClosureDates["SOP-1"] = closedInJira;
        fixture.Jira.DeletedKeys.Add("SOP-2");

        // First: list refresh runs JQL sync, storing ClosedAtUtc on SOP-1.
        Assert.True((await fixture.Service().RefreshAsync(Ct)).IsSuccess);
        Assert.Equal(closedInJira, doneRequest.ClosedAtUtc);
        Assert.Null(deletedRequest.TicketStatus);

        // Two seconds later (inside the minute!), opening SOP-2 checks GET /rest/api/3/issue/SOP-2?fields=status -> 404.
        fixture.Time.Advance(TimeSpan.FromSeconds(2));
        var opened = await fixture.Service().RefreshAsync(Ct, deletedRequest.Id);

        Assert.True(opened.IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.Deleted, deletedRequest.TicketStatus);
        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime, deletedRequest.ClosedAtUtc);
        Assert.Equal(["SOP-2"], fixture.Jira.CheckedKeys);
    }

    [Fact]
    public async Task Opening_a_request_whose_ticket_changed_status_saves_its_status_closing_date_and_comments_even_inside_the_minute()
    {
        var fixture = new Fixture();
        var followerId = Guid.CreateVersion7();
        var changed = fixture.AddReceivedRequest("SOP-10");
        Assert.True(changed.Join(followerId, "Bruno", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null,
            fixture.Time.GetUtcNow().UtcDateTime).IsSuccess);
        var unchanged = fixture.AddReceivedRequest("SOP-11");
        var commentsBroken = fixture.AddReceivedRequest("SOP-12");

        fixture.Jira.Tickets["SOP-10"] = (HelpdeskTicketStatus.ToDo, [Comment("1", "Ya lo miramos")]);
        fixture.Jira.Tickets["SOP-11"] = (HelpdeskTicketStatus.ToDo, [Comment("2", "Sigue igual")]);
        fixture.Jira.Tickets["SOP-12"] = (HelpdeskTicketStatus.ToDo, []);
        Assert.True((await fixture.Service().RefreshAsync(Ct)).IsSuccess);
        changed.MarkSeen();
        changed.MarkSeenBy(followerId);
        unchanged.MarkSeen();

        // Inside the global minute: SOP-10 resolves in Jira with a new customer comment; SOP-11 stays ToDo; SOP-12 moves to InProgress
        // while reading its comments fails.
        fixture.Time.Advance(TimeSpan.FromSeconds(15));
        var closedInJira = fixture.Time.GetUtcNow().UtcDateTime.AddSeconds(-5);
        fixture.Jira.Tickets["SOP-10"] = (HelpdeskTicketStatus.Done, [Comment("1", "Ya lo miramos"), Comment("3", "Quedó resuelto")]);
        fixture.Jira.ClosureDates["SOP-10"] = closedInJira;
        fixture.Jira.Tickets["SOP-12"] = (HelpdeskTicketStatus.InProgress, []);
        fixture.Jira.CommentsFailFor = "SOP-12";
        fixture.Events.Clear();

        Assert.True((await fixture.Service().RefreshAsync(Ct, changed.Id)).IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.Done, changed.TicketStatus);
        Assert.Equal(closedInJira, changed.ClosedAtUtc);
        Assert.Equal(["Ya lo miramos", "Quedó resuelto"], changed.SupportComments.Select(comment => comment.Text));
        Assert.NotNull(changed.NewsAtUtc);
        Assert.NotNull(Assert.Single(changed.Followers).NewsAtUtc);

        fixture.Events.Clear();
        Assert.True((await fixture.Service().RefreshAsync(Ct, unchanged.Id)).IsSuccess);
        Assert.Equal(HelpdeskTicketStatus.ToDo, unchanged.TicketStatus);
        Assert.Null(unchanged.NewsAtUtc);
        Assert.Equal(["Sigue igual"], unchanged.SupportComments.Select(comment => comment.Text));
        Assert.DoesNotContain("comments:SOP-11", fixture.Events);

        var failed = await fixture.Service().RefreshAsync(Ct, commentsBroken.Id);
        Assert.Equal(HelpdeskSyncErrors.JiraUnavailable, failed.Error);
        Assert.Equal(HelpdeskTicketStatus.ToDo, commentsBroken.TicketStatus);
    }

    [Fact]
    public async Task Opening_the_same_request_again_inside_a_minute_does_not_ask_jira_for_its_ticket_and_after_the_minute_asks_again()
    {
        var fixture = new Fixture();
        var request = fixture.AddReceivedRequest("SOP-3");

        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);
        fixture.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);
        Assert.Equal(["SOP-3"], fixture.Jira.CheckedKeys);

        fixture.Time.Advance(TimeSpan.FromSeconds(31));
        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);
        Assert.Equal(["SOP-3", "SOP-3"], fixture.Jira.CheckedKeys);
    }

    [Fact]
    public async Task A_follower_opening_a_request_whose_ticket_returns_404_marks_it_deleted()
    {
        var fixture = new Fixture();
        var request = fixture.AddReceivedRequest("SOP-4", requester: Guid.CreateVersion7());
        Assert.True(request.Join(fixture.UserId, "Bruno", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null,
            fixture.Time.GetUtcNow().UtcDateTime).IsSuccess);
        fixture.Jira.DeletedKeys.Add("SOP-4");

        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);

        Assert.Equal(HelpdeskTicketStatus.Deleted, request.TicketStatus);
        Assert.Equal(["SOP-4"], fixture.Jira.CheckedKeys);
    }

    [Fact]
    public async Task An_open_request_of_a_colleague_is_checked_with_helpdesk_request_and_not_without_it()
    {
        var fixture = new Fixture();
        var request = fixture.AddReceivedRequest("SOP-5", requester: Guid.CreateVersion7());
        fixture.Jira.DeletedKeys.Add("SOP-5");

        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);
        Assert.Empty(fixture.Jira.CheckedKeys);
        Assert.Null(request.TicketStatus);

        fixture.Permissions.Permissions[fixture.UserId] = [HelpdeskPermissions.Request];
        Assert.True((await fixture.Service().RefreshAsync(Ct, request.Id)).IsSuccess);

        Assert.Equal(HelpdeskTicketStatus.Deleted, request.TicketStatus);
        Assert.Equal(["SOP-5"], fixture.Jira.CheckedKeys);
    }

    private static HelpdeskSupportCommentContent Comment(string id, string text) =>
        new(id, text, new DateTime(2026, 12, 1, 11, 0, 0, DateTimeKind.Utc));

    private sealed class Fixture
    {
        private readonly bool enabled;

        public Fixture(bool enabled = true)
        {
            this.enabled = enabled;
            UnitOfWork = new FakeUnitOfWork(Events);
            Jira = new FakeJira(Events);
        }

        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        public FakeUnitOfWork UnitOfWork { get; }
        public FakeJira Jira { get; }
        public HelpdeskSync Sync { get; } = HelpdeskSync.Create();
        public Guid UserId { get; } = Guid.CreateVersion7();
        public FakePermissionService Permissions { get; } = new();
        public List<HelpdeskRequest> Requests { get; } = [];

        public HelpdeskRequest AddRequest(string ticketKey, Guid? requester = null)
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", requester ?? UserId, "Ana", "ana@example.com",
                "Formularios", "/forms/1", null, "abc1234", [], Time.GetUtcNow().UtcDateTime).Value;
            Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            Requests.Add(request);
            return request;
        }

        public HelpdeskRequest AddReceivedRequest(string ticketKey, Guid? requester = null)
        {
            var request = AddRequest(ticketKey, requester);
            Assert.True(request.MarkReceived().IsSuccess);
            return request;
        }

        // Each query with a new service, as each request gets a new scope.
        public HelpdeskSyncService Service() => new(
            new HelpdeskSyncSteps(new FakeSyncs(Sync), new FakeRequests(Requests), UnitOfWork, Time, NullLogger<HelpdeskSyncSteps>.Instance),
            new FakeReader(Requests),
            new FakeCurrentUser { UserId = UserId },
            new HelpdeskAccessPolicy(Permissions),
            Jira,
            Options.Create(enabled
                ? new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = "https://soporte.example.atlassian.net" }, CustomerLabel = "cliente-pruebas" }
                : new HelpdeskOptions()),
            NullLogger<HelpdeskSyncService>.Instance);
    }

    private sealed class FakeReader(List<HelpdeskRequest> saved) : IHelpdeskRequestReader
    {
        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            Task.FromResult(saved.SingleOrDefault(request => request.Id == requestId) is { } request
                ? new HelpdeskRequestSyncTargetRow(request.RequesterUserId, request.TicketKey, request.State, request.TicketStatus,
                    request.IsFollowedBy(viewerUserId), request.ClosedAtUtc)
                : null);

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ArquitecturaBase.Application.Common.Pagination.PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeSyncs(HelpdeskSync sync) : IHelpdeskSyncRepository
    {
        public Task<HelpdeskSync> GetLockedAsync(CancellationToken cancellationToken) => Task.FromResult(sync);
    }

    private sealed class FakeRequests(List<HelpdeskRequest> saved) : IHelpdeskRequestRepository
    {
        public void Add(HelpdeskRequest request) => throw new NotSupportedException();

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(saved.SingleOrDefault(request => request.Id == requestId));

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HelpdeskRequest>>([.. saved.Where(request => request.TicketKey is { } key && ticketKeys.Contains(key))]);

        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeJira(List<string> events) : IHelpdeskTicketClient
    {
        public Dictionary<string, (HelpdeskTicketStatus Status, IReadOnlyList<HelpdeskSupportCommentContent> Comments)> Tickets { get; } = [];
        public Dictionary<string, DateTime?> ClosureDates { get; } = [];
        public HashSet<string> DeletedKeys { get; } = [];
        public List<string> CheckedKeys { get; } = [];
        public List<int?> Windows { get; } = [];
        public bool ChangesFail { get; set; }
        public string? CommentsFailFor { get; set; }
        public TaskCompletionSource? HoldFirstChanges { get; set; }
        public TaskCompletionSource FirstChangesArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<HelpdeskTicketChangesResult> ListChangedAsync(string label, int? changedWithinMinutes, CancellationToken cancellationToken)
        {
            Assert.Equal("cliente-pruebas", label);
            Windows.Add(changedWithinMinutes);
            events.Add("changes");
            if (ChangesFail) return new HelpdeskTicketChangesResult.Uncertain();

            // The answer is what Jira had when it was asked; the held query answers late, with that.
            var answer = new HelpdeskTicketChangesResult.Listed([.. Tickets.Select(ticket =>
                new HelpdeskTicketChange(ticket.Key, ticket.Value.Status, ClosureDates.GetValueOrDefault(ticket.Key)))]);
            if (HoldFirstChanges is { } gate)
            {
                HoldFirstChanges = null;
                FirstChangesArrived.SetResult();
                await gate.Task.WaitAsync(cancellationToken);
            }

            return answer;
        }

        public Task<HelpdeskCustomerCommentsResult> ListCustomerCommentsAsync(string key, CancellationToken cancellationToken)
        {
            events.Add("comments:" + key);
            return Task.FromResult<HelpdeskCustomerCommentsResult>(key == CommentsFailFor
                ? new HelpdeskCustomerCommentsResult.Uncertain()
                : new HelpdeskCustomerCommentsResult.Listed(Tickets.TryGetValue(key, out var ticket) ? ticket.Comments : []));
        }

        public Task<HelpdeskTicketReopenResult> ReopenAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskTicketPresenceResult> CheckTicketAsync(string key, CancellationToken cancellationToken)
        {
            CheckedKeys.Add(key);
            events.Add("check:" + key);
            return Task.FromResult<HelpdeskTicketPresenceResult>(DeletedKeys.Contains(key)
                ? new HelpdeskTicketPresenceResult.NotFound()
                : Tickets.TryGetValue(key, out var ticket)
                    ? new HelpdeskTicketPresenceResult.Exists(ticket.Status, ClosureDates.GetValueOrDefault(key))
                    : new HelpdeskTicketPresenceResult.Exists(HelpdeskTicketStatus.ToDo));
        }

        public Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<HelpdeskClassificationOptionsResult> ListClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
            CancellationToken cancellationToken, TimeSpan? timeout = null) => throw new NotSupportedException();

        public Task<HelpdeskCommentFindResult> FindCommentAsync(string key, string marker, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskCommentCreateResult> CommentAsync(string key, HelpdeskCommentDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
