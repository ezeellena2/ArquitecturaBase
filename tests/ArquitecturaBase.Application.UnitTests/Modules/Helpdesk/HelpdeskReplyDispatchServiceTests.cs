using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// El envío de una respuesta como comentario, con un Jira falso y el reloj controlado, cada paso (reserva, efecto y confirmación)
/// con un servicio nuevo, como los scopes del worker: un comentario por respuesta aunque se pierda la respuesta de Jira, la
/// marca buscada antes de comentar otra vez, el rechazo que cuenta un intento, «No se pudo enviar» desde el quinto y el id
/// guardado aunque la reserva ya venció.
/// </summary>
public sealed class HelpdeskReplyDispatchServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reply_is_commented_once_with_its_author_and_marker_and_ends_sent_with_the_comment_id()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();

        Assert.Equal([reply.Id], await fixture.Service().ListDueIdsAsync(Ct));
        var outcome = await fixture.CycleAsync(reply.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, outcome);
        var comment = Assert.Single(fixture.Jira.Comments);
        Assert.Equal(("SOP-7", "Ana Pruebas", "Gracias, quedo atenta", $"respuesta-{reply.Id:D}"),
            (comment.Key, comment.Draft.AuthorName, comment.Draft.Text, comment.Draft.Marker));
        Assert.Equal((HelpdeskReplyState.Sent, comment.Id, null), (reply.State, reply.CommentId, reply.NextAttemptAtUtc));
        Assert.Equal(["commit", "reserve", "comment", "commit"], fixture.Events);
        Assert.Empty(await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));
    }

    [Fact]
    public async Task The_reservation_saves_on_any_result_with_a_new_owner_each_time()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();

        var first = await fixture.Service().ReserveAsync(reply.Id, Ct);
        Assert.Equal(CommitPolicy.OnAnyResult, fixture.UnitOfWork.LastPolicy);
        Assert.NotNull(first);
        Assert.Equal(first.Owner, reply.LeaseOwner);
        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime + HelpdeskDispatchService.LeaseDuration, reply.LeaseExpiresAtUtc);
        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));

        await fixture.Service().CompleteAsync(first, new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null), Ct);
        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await fixture.Service().ReserveAsync(reply.Id, Ct);

        Assert.NotNull(second);
        Assert.NotEqual(first.Owner, second.Owner);
    }

    [Fact]
    public async Task A_reply_whose_request_was_marked_deleted_in_jira_is_not_reserved()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);
        request.MarkDeletedInJira(fixture.Time.GetUtcNow().UtcDateTime.AddMinutes(1));

        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));
        Assert.Equal(0, fixture.Jira.CommentCalls);
    }

    [Fact]
    public async Task A_lost_response_is_searched_by_its_marker_after_the_wait_and_never_commented_twice()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();
        fixture.Jira.CommentScript.Enqueue(FakeJira.LoseResponse);

        var first = await fixture.CycleAsync(reply.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, first);
        Assert.Equal((HelpdeskReplyState.Sending, 1, true, null), (reply.State, reply.Attempts, reply.LastAttemptUncertain, reply.CommentId));
        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));

        fixture.Time.SetUtcNow(reply.NextAttemptAtUtc!.Value);
        var second = await fixture.CycleAsync(reply.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, second);
        Assert.Equal((HelpdeskReplyState.Sent, fixture.Jira.Comments.Single().Id, false), (reply.State, reply.CommentId, reply.LastAttemptUncertain));
        Assert.Equal((1, 1), (fixture.Jira.CommentCalls, fixture.Jira.FindCalls));
    }

    [Fact]
    public async Task An_empty_search_after_a_lost_request_comments_and_an_uncertain_one_comments_nothing()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();
        fixture.Jira.CommentScript.Enqueue(FakeJira.Unreachable);
        await fixture.CycleAsync(reply.Id);
        fixture.Time.SetUtcNow(reply.NextAttemptAtUtc!.Value);
        fixture.Jira.SearchUncertain = true;

        var uncertain = await fixture.CycleAsync(reply.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, uncertain);
        Assert.Equal((1, 1, 2, true), (fixture.Jira.CommentCalls, fixture.Jira.FindCalls, reply.Attempts, reply.LastAttemptUncertain));

        fixture.Time.SetUtcNow(reply.NextAttemptAtUtc!.Value);
        fixture.Jira.SearchUncertain = false;
        var third = await fixture.CycleAsync(reply.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, third);
        Assert.Equal((2, 2), (fixture.Jira.CommentCalls, fixture.Jira.FindCalls));
        Assert.Single(fixture.Jira.Comments);
    }

    [Fact]
    public async Task Repeated_rejections_fail_from_the_fifth_attempt_and_the_reply_is_still_sent_when_jira_is_back()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();
        fixture.Jira.RejectComments = 400;

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            fixture.Time.SetUtcNow(reply.NextAttemptAtUtc!.Value);
            Assert.Equal(HelpdeskDispatchOutcome.Failed, await fixture.CycleAsync(reply.Id));
            Assert.Equal(attempt < 5 ? HelpdeskReplyState.Sending : HelpdeskReplyState.Failed, reply.State);
            Assert.False(reply.LastAttemptUncertain);
        }

        Assert.Empty(fixture.Jira.Comments);
        fixture.Jira.RejectComments = null;
        fixture.Time.SetUtcNow(reply.NextAttemptAtUtc!.Value);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(reply.Id));

        Assert.Equal((HelpdeskReplyState.Sent, 0), (reply.State, fixture.Jira.FindCalls));
    }

    [Fact]
    public async Task A_comment_delivered_after_the_reservation_expired_is_still_recorded_and_a_late_failure_is_not()
    {
        var fixture = new Fixture();
        var reply = fixture.AddReply();
        var crashed = await fixture.Service().ReserveAsync(reply.Id, Ct);
        Assert.NotNull(crashed);

        fixture.Time.Advance(HelpdeskDispatchService.LeaseDuration);
        Assert.Equal([reply.Id], await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));
        Assert.Equal((1, true, null), (reply.Attempts, reply.LastAttemptUncertain, reply.LeaseOwner));

        var lateFailure = await fixture.Service().CompleteAsync(crashed, new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null), Ct);
        Assert.Equal(HelpdeskReplyErrors.Reserved, lateFailure.Error);
        Assert.Equal(1, reply.Attempts);

        var late = await fixture.Service().CompleteAsync(crashed, new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Delivered, "10042"), Ct);

        Assert.True(late.IsSuccess);
        Assert.Equal((HelpdeskReplyState.Sent, "10042"), (reply.State, reply.CommentId));
        Assert.Empty(await fixture.Service().ListDueIdsAsync(Ct));
    }

    [Fact]
    public async Task Reserving_a_me_too_adhesion_passes_the_account_email_screen_version_and_trace_id_to_the_comment_draft()
    {
        var fixture = new Fixture();
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", Guid.CreateVersion7(), "Ana Pruebas",
            "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], fixture.Time.GetUtcNow().UtcDateTime).Value;
        Assert.True(request.RecordTicket("SOP-77").IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        var adhesion = request.Join(Guid.CreateVersion7(), "Bruno Pruebas", "bruno@example.com", "Formularios", "/forms/1",
            "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", "def5678", "También me pasa",
            fixture.Time.GetUtcNow().UtcDateTime).Value;
        fixture.Replies.Saved.Add(adhesion);

        var reserved = await fixture.Service().ReserveAsync(adhesion.Id, Ct);

        Assert.NotNull(reserved);
        Assert.Equal(
            (HelpdeskReplyKind.MeToo, "Bruno Pruebas", "bruno@example.com", "Formularios", "/forms/1", "def5678", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", "También me pasa", adhesion.CommentMarker),
            (reserved.Draft.Kind, reserved.Draft.AuthorName, reserved.Draft.AuthorEmail, reserved.Draft.ScreenName, reserved.Draft.ScreenPath, reserved.Draft.AppVersion, reserved.Draft.LastTraceId, reserved.Draft.Text, reserved.Draft.Marker));
    }

    [Fact]
    public async Task With_the_connection_off_nothing_is_due_or_reserved()
    {
        var fixture = new Fixture(enabled: false);
        var reply = fixture.AddReply();

        Assert.Empty(await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(reply.Id, Ct));
        Assert.Null(reply.LeaseOwner);
    }

    [Fact]
    public async Task Still_happening_moves_the_ticket_back_before_commenting_once_and_the_request_is_no_longer_resolved()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(reply.Id));

        Assert.Equal(["commit", "reserve", "reopen", "comment", "commit"], fixture.Events);
        var comment = Assert.Single(fixture.Jira.Comments);
        Assert.Equal((HelpdeskReplyKind.StillHappening, "Sigue pasando. Sigue sin guardar"), (comment.Draft.Kind, comment.Draft.Text));
        Assert.Equal((HelpdeskTicketStatus.ToDo, (DateTime?)null, HelpdeskReplyState.Sent),
            (request.TicketStatus, request.ClosedAtUtc, reply.State));
    }

    [Fact]
    public async Task Fixed_only_comments_and_a_ticket_already_open_is_only_commented_and_no_longer_resolved()
    {
        var fixture = new Fixture();
        var (fixedRequest, fixedReply) = fixture.AddConfirmation(@fixed: true);
        var (openRequest, stillReply) = fixture.AddConfirmation(@fixed: false);
        fixture.Jira.ReopenScript.Enqueue(new HelpdeskTicketReopenResult.AlreadyOpen());

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(fixedReply.Id));
        Assert.Equal(0, fixture.Jira.ReopenCalls);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(stillReply.Id));

        Assert.Equal((1, 2), (fixture.Jira.ReopenCalls, fixture.Jira.Comments.Count));
        // The client has just read that the ticket is not done: the request is no longer resolved either.
        Assert.Equal((HelpdeskTicketStatus.Done, HelpdeskTicketStatus.ToDo, (DateTime?)null),
            (fixedRequest.TicketStatus, openRequest.TicketStatus, openRequest.ClosedAtUtc));
    }

    [Fact]
    public async Task An_uncertain_move_comments_nothing_and_the_retry_that_finds_it_open_comments_once_and_marks_it_reopened()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);
        fixture.Jira.ReopenScript.Enqueue(new HelpdeskTicketReopenResult.Uncertain());

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, await fixture.CycleAsync(reply.Id));
        Assert.Empty(fixture.Jira.Comments);
        Assert.Equal((1, true, HelpdeskTicketStatus.Done), (reply.Attempts, reply.LastAttemptUncertain, request.TicketStatus));

        fixture.Time.Advance(HelpdeskRequest.MaxRetryDelay);
        fixture.Jira.ReopenScript.Enqueue(new HelpdeskTicketReopenResult.AlreadyOpen());
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(reply.Id));

        Assert.Single(fixture.Jira.Comments);
        Assert.Equal((HelpdeskReplyState.Sent, HelpdeskTicketStatus.ToDo, (DateTime?)null), (reply.State, request.TicketStatus, request.ClosedAtUtc));
    }

    [Fact]
    public async Task Without_a_transition_back_to_to_do_the_refusal_says_to_check_the_permission_or_the_workflow()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);
        fixture.Jira.ReopenScript.Enqueue(new HelpdeskTicketReopenResult.Rejected(null));

        Assert.Equal(HelpdeskDispatchOutcome.Failed, await fixture.CycleAsync(reply.Id));

        // Without «Transicionar incidencias» Jira does not answer 403: it lists no transitions.
        var warning = Assert.Single(fixture.Log.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Equal("NoTransitionToToDo", warning.Id.Name);
        Assert.Contains("permission", warning.Message, StringComparison.Ordinal);
        Assert.Contains("workflow", warning.Message, StringComparison.Ordinal);
        Assert.Equal((1, HelpdeskTicketStatus.Done), (reply.Attempts, request.TicketStatus));
    }

    [Fact]
    public async Task A_refused_move_counts_failed_attempts_until_it_cannot_be_sent_and_keeps_retrying()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            fixture.Jira.ReopenScript.Enqueue(new HelpdeskTicketReopenResult.Rejected(403));
            Assert.Equal(HelpdeskDispatchOutcome.Failed, await fixture.CycleAsync(reply.Id));
            fixture.Time.Advance(HelpdeskRequest.MaxRetryDelay);
        }

        Assert.Empty(fixture.Jira.Comments);
        Assert.Equal((HelpdeskReplyState.Failed, 5, HelpdeskTicketStatus.Done), (reply.State, reply.Attempts, request.TicketStatus));
        Assert.Equal([reply.Id], await fixture.Service().ListDueIdsAsync(Ct));
    }

    [Fact]
    public async Task A_moved_ticket_whose_comment_was_lost_is_marked_reopened_and_the_retry_finds_the_comment_without_moving_it_again()
    {
        var fixture = new Fixture();
        var (request, reply) = fixture.AddConfirmation(@fixed: false);
        fixture.Jira.CommentScript.Enqueue(FakeJira.LoseResponse);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, await fixture.CycleAsync(reply.Id));
        Assert.Equal(HelpdeskTicketStatus.ToDo, request.TicketStatus);

        fixture.Time.Advance(HelpdeskRequest.MaxRetryDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(reply.Id));

        Assert.Equal((1, 1), (fixture.Jira.ReopenCalls, fixture.Jira.Comments.Count));
        Assert.Equal(HelpdeskReplyState.Sent, reply.State);
    }

    private sealed class FakeRequests(List<HelpdeskRequest> requests) : IHelpdeskRequestRepository
    {
        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(requests.SingleOrDefault(request => request.Id == requestId));

        public void Add(HelpdeskRequest request) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Fixture
    {
        private readonly bool enabled;

        public Fixture(bool enabled = true)
        {
            this.enabled = enabled;
            UnitOfWork = new FakeUnitOfWork(Events);
            Jira = new FakeJira(Events);
            Replies = new FakeReplies();
        }

        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        public FakeUnitOfWork UnitOfWork { get; }
        public FakeJira Jira { get; }
        public FakeReplies Replies { get; }
        public FakeLogger<HelpdeskReplyDispatchService> Log { get; } = new();

        public HelpdeskReply AddReply()
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", Guid.CreateVersion7(), "Ana Pruebas",
                "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], Time.GetUtcNow().UtcDateTime).Value;
            Assert.True(request.RecordTicket("SOP-7").IsSuccess);
            var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Gracias, quedo atenta", Time.GetUtcNow().UtcDateTime).Value;
            Replies.Saved.Add(reply);
            return reply;
        }

        public List<HelpdeskRequest> Requests { get; } = [];

        // «¿Se arregló?» of a resolved problem: «Se arregló» or «Sigue pasando», which moves the ticket back first.
        public (HelpdeskRequest Request, HelpdeskReply Reply) AddConfirmation(bool @fixed)
        {
            var now = Time.GetUtcNow().UtcDateTime;
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", Guid.CreateVersion7(), "Ana Pruebas",
                "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], now).Value;
            Assert.True(request.RecordTicket("SOP-8").IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
            request.SyncTicket(HelpdeskTicketStatus.Done, [], now, now);
            var reply = request.Confirm(request.RequesterUserId!.Value, @fixed, @fixed ? null : "Sigue sin guardar", 7, now).Value;
            Requests.Add(request);
            Replies.Saved.Add(reply);
            return (request, reply);
        }

        // Each step with a new service, as the worker does with a new scope.
        public HelpdeskReplyDispatchService Service() => new(Replies, new FakeRequests(Requests), Replies, Jira,
            Options.Create(enabled
                ? new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = "https://soporte.example.atlassian.net" }, CustomerLabel = "cliente-pruebas" }
                : new HelpdeskOptions()),
            UnitOfWork, Time, Log);

        public async Task<HelpdeskDispatchOutcome?> CycleAsync(Guid replyId)
        {
            var work = await Service().ReserveAsync(replyId, Ct);
            if (work is null) return null;
            Events.Add("reserve");
            var sent = await Service().SendAsync(work, Ct);
            var completed = await Service().CompleteAsync(work, sent, Ct);
            Assert.True(completed.IsSuccess);
            return sent.Outcome;
        }
    }

    private sealed class FakeReplies : IHelpdeskReplyRepository, IHelpdeskRequestReader
    {
        public List<HelpdeskReply> Saved { get; } = [];

        public void Add(HelpdeskReply reply) => Saved.Add(reply);

        public Task<HelpdeskReply?> GetAsync(Guid replyId, CancellationToken cancellationToken) =>
            Task.FromResult(Saved.SingleOrDefault(reply => reply.Id == replyId));

        public Task<HelpdeskReply?> GetForDispatchAsync(Guid replyId, CancellationToken cancellationToken) => GetAsync(replyId, cancellationToken);

        public Task<bool> ExistsRecurredSinceAsync(Guid requestId, DateTime? sinceUtc, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> ExistsUnsentAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>([.. Saved
                .Where(reply => reply.State != HelpdeskReplyState.Sent
                    && (reply.LeaseOwner is null ? reply.NextAttemptAtUtc <= nowUtc : reply.LeaseExpiresAtUtc <= nowUtc))
                .OrderBy(reply => reply.NextAttemptAtUtc).Take(limit).Select(reply => reply.Id)]);

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read requests.");

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not list requests.");

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not list requests.");

        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not check the health.");

        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read captures.");

        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read videos.");

        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read the detail.");

        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read the detail.");

        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not apply queries.");

        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>Jira en memoria: guarda los comentarios con su id y los busca por marca; los guiones pierden la respuesta o rechazan.</summary>
    private sealed class FakeJira(List<string> events) : IHelpdeskTicketClient
    {
        public const string LoseResponse = "lose";
        public const string Unreachable = "unreachable";

        public List<Comment> Comments { get; } = [];
        public Queue<string> CommentScript { get; } = new();
        public int? RejectComments { get; set; }
        public bool SearchUncertain { get; set; }
        public int CommentCalls { get; private set; }
        public int FindCalls { get; private set; }

        public Task<HelpdeskCommentCreateResult> CommentAsync(string key, HelpdeskCommentDraft draft, CancellationToken cancellationToken)
        {
            CommentCalls++;
            events.Add("comment");
            if (RejectComments is { } status) return Task.FromResult<HelpdeskCommentCreateResult>(new HelpdeskCommentCreateResult.Rejected(status));
            var script = CommentScript.Count > 0 ? CommentScript.Dequeue() : null;
            if (script == Unreachable) return Task.FromResult<HelpdeskCommentCreateResult>(new HelpdeskCommentCreateResult.Uncertain());
            var comment = new Comment((10_000 + Comments.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), key, draft);
            Comments.Add(comment);
            return Task.FromResult<HelpdeskCommentCreateResult>(script == LoseResponse
                ? new HelpdeskCommentCreateResult.Uncertain()
                : new HelpdeskCommentCreateResult.Created(comment.Id));
        }

        public Task<HelpdeskCommentFindResult> FindCommentAsync(string key, string marker, CancellationToken cancellationToken)
        {
            FindCalls++;
            events.Add("find");
            if (SearchUncertain) return Task.FromResult<HelpdeskCommentFindResult>(new HelpdeskCommentFindResult.Uncertain());
            var found = Comments.FirstOrDefault(comment => comment.Key == key && comment.Draft.Marker == marker);
            return Task.FromResult<HelpdeskCommentFindResult>(found is null
                ? new HelpdeskCommentFindResult.NotFound()
                : new HelpdeskCommentFindResult.Found(found.Id));
        }

        public Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not create tickets.");

        public Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not search tickets.");

        public Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not list attachments.");

        public Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
            CancellationToken cancellationToken, TimeSpan? timeout = null) =>
            throw new NotSupportedException("The reply dispatch does not attach files.");

        public Task<HelpdeskTicketChangesResult> ListChangedAsync(string label, int? changedWithinMinutes, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not query the changes.");

        public Task<HelpdeskClassificationOptionsResult> ListClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not classify.");

        public Task<HelpdeskCustomerCommentsResult> ListCustomerCommentsAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not read comments.");

        public Queue<HelpdeskTicketReopenResult> ReopenScript { get; } = new();

        public int ReopenCalls { get; private set; }

        public Task<HelpdeskTicketReopenResult> ReopenAsync(string key, CancellationToken cancellationToken)
        {
            ReopenCalls++;
            events.Add("reopen");
            return Task.FromResult(ReopenScript.TryDequeue(out var scripted) ? scripted : new HelpdeskTicketReopenResult.Reopened());
        }

        public Task<HelpdeskTicketPresenceResult> CheckTicketAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The reply dispatch does not check ticket presence.");

        internal sealed record Comment(string Id, string Key, HelpdeskCommentDraft Draft);
    }
}
