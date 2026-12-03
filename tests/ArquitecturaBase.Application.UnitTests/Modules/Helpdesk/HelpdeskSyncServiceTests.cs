using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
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
    public async Task A_comments_read_that_fails_leaves_every_request_untouched()
    {
        var fixture = new Fixture();
        var first = fixture.AddRequest("SOP-1");
        var second = fixture.AddRequest("SOP-2");
        fixture.Jira.Tickets["SOP-1"] = (HelpdeskTicketStatus.Done, []);
        fixture.Jira.Tickets["SOP-2"] = (HelpdeskTicketStatus.Done, []);
        fixture.Jira.CommentsFailFor = "SOP-2";

        var result = await fixture.Service().RefreshAsync(Ct);

        Assert.Equal(HelpdeskSyncErrors.JiraUnavailable.Code, result.Error.Code);
        Assert.Null(first.TicketStatus);
        Assert.Null(second.TicketStatus);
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
        public List<HelpdeskRequest> Requests { get; } = [];

        public HelpdeskRequest AddRequest(string ticketKey)
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", Guid.CreateVersion7(), "Ana", "ana@example.com",
                "Formularios", "/forms/1", null, "abc1234", [], Time.GetUtcNow().UtcDateTime).Value;
            Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            Requests.Add(request);
            return request;
        }

        // Each query with a new service, as each request gets a new scope.
        public HelpdeskSyncService Service() => new(
            new HelpdeskSyncSteps(new FakeSyncs(Sync), new FakeRequests(Requests), UnitOfWork, Time, NullLogger<HelpdeskSyncSteps>.Instance),
            Jira,
            Options.Create(enabled
                ? new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = "https://soporte.example.atlassian.net" }, CustomerLabel = "cliente-pruebas" }
                : new HelpdeskOptions()),
            NullLogger<HelpdeskSyncService>.Instance);
    }

    private sealed class FakeSyncs(HelpdeskSync sync) : IHelpdeskSyncRepository
    {
        public Task<HelpdeskSync> GetLockedAsync(CancellationToken cancellationToken) => Task.FromResult(sync);
    }

    private sealed class FakeRequests(List<HelpdeskRequest> saved) : IHelpdeskRequestRepository
    {
        public void Add(HelpdeskRequest request) => throw new NotSupportedException();

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HelpdeskRequest>>([.. saved.Where(request => request.TicketKey is { } key && ticketKeys.Contains(key))]);
    }

    private sealed class FakeJira(List<string> events) : IHelpdeskTicketClient
    {
        public Dictionary<string, (HelpdeskTicketStatus Status, IReadOnlyList<HelpdeskSupportCommentContent> Comments)> Tickets { get; } = [];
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
            var answer = new HelpdeskTicketChangesResult.Listed([.. Tickets.Select(ticket => new HelpdeskTicketChange(ticket.Key, ticket.Value.Status))]);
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
                : new HelpdeskCustomerCommentsResult.Listed(Tickets[key].Comments));
        }

        public Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken) => throw new NotSupportedException();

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
