using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>Lo que trae la consulta a Jira sobre un pedido: el estado del ticket, los comentarios con #cliente y lo nuevo.</summary>
public sealed class HelpdeskConversationTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("#cliente Ya lo arreglamos.", "Ya lo arreglamos.")]
    [InlineData("  #CLIENTE: Ya lo arreglamos.  ", "Ya lo arreglamos.")]
    [InlineData("#cliente\nPrimera línea\nSegunda línea", "Primera línea\nSegunda línea")]
    [InlineData("#cliente, revisalo", ", revisalo")]
    public void A_comment_that_starts_with_the_marker_is_for_the_customer_without_it(string comment, string shown)
    {
        Assert.Equal(shown, HelpdeskSupportComment.TextForCustomer(comment));
    }

    [Theory]
    [InlineData("Nota interna: revisar el log.")]
    [InlineData("Lo vimos con #cliente adentro del texto.")]
    [InlineData("#clientes del norte")]
    [InlineData("#cliente2 algo")]
    [InlineData("#cliente   ")]
    [InlineData("#cliente:")]
    [InlineData("")]
    [InlineData(null)]
    public void A_comment_without_the_marker_at_the_start_or_with_nothing_after_it_is_not_for_the_customer(string? comment)
    {
        Assert.Null(HelpdeskSupportComment.TextForCustomer(comment));
    }

    [Fact]
    public void The_first_query_keeps_the_status_and_the_comments_and_marks_news_only_for_the_comments()
    {
        var request = Received();

        request.SyncTicket(HelpdeskTicketStatus.ToDo, [Comment("10001", "Lo estamos viendo.")], Now);

        Assert.Equal(HelpdeskTicketStatus.ToDo, request.TicketStatus);
        var comment = Assert.Single(request.SupportComments);
        Assert.Equal(("10001", "Lo estamos viendo.", Now.AddMinutes(-5), request.Id),
            (comment.JiraCommentId, comment.Text, comment.WrittenAtUtc, comment.RequestId));
        Assert.Equal(Now, request.NewsAtUtc);
    }

    [Fact]
    public void To_do_is_what_a_received_request_already_shows_so_it_is_not_news()
    {
        var request = Received();

        request.SyncTicket(HelpdeskTicketStatus.ToDo, [], Now);

        Assert.Equal(HelpdeskTicketStatus.ToDo, request.TicketStatus);
        Assert.Null(request.NewsAtUtc);
    }

    [Theory]
    [InlineData(HelpdeskTicketStatus.InProgress)]
    [InlineData(HelpdeskTicketStatus.Done)]
    public void A_status_that_changes_what_the_person_sees_is_news(HelpdeskTicketStatus status)
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.ToDo, [], Now);

        request.SyncTicket(status, [], Now.AddMinutes(2));

        Assert.Equal(status, request.TicketStatus);
        Assert.Equal(Now.AddMinutes(2), request.NewsAtUtc);
    }

    [Fact]
    public void The_same_comment_again_is_not_news_an_edited_one_is_and_a_deleted_one_goes_away()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.InProgress, [Comment("10001", "Lo estamos viendo."), Comment("10002", "¿Pasa siempre?")], Now);
        request.MarkSeen();

        request.SyncTicket(HelpdeskTicketStatus.InProgress, [Comment("10001", "Lo estamos viendo."), Comment("10002", "¿Pasa siempre?")], Now.AddMinutes(1));
        Assert.Null(request.NewsAtUtc);

        request.SyncTicket(HelpdeskTicketStatus.InProgress, [Comment("10002", "¿Te pasa siempre o a veces?")], Now.AddMinutes(2));

        var comment = Assert.Single(request.SupportComments);
        Assert.Equal(("10002", "¿Te pasa siempre o a veces?"), (comment.JiraCommentId, comment.Text));
        Assert.Equal(Now.AddMinutes(2), request.NewsAtUtc);
    }

    [Fact]
    public void A_deleted_comment_alone_is_not_news()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.ToDo, [Comment("10001", "Lo estamos viendo.")], Now);
        request.MarkSeen();

        request.SyncTicket(HelpdeskTicketStatus.ToDo, [], Now.AddMinutes(1));

        Assert.Empty(request.SupportComments);
        Assert.Null(request.NewsAtUtc);
    }

    [Fact]
    public void Opening_the_request_clears_the_news()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now);

        request.MarkSeen();

        Assert.Null(request.NewsAtUtc);
        Assert.Equal(HelpdeskTicketStatus.Done, request.TicketStatus);
    }

    [Fact]
    public void A_comment_text_that_cannot_be_stored_is_cleaned_and_cut_to_what_jira_allows()
    {
        var request = Received();
        var text = "a\0b" + new string('c', HelpdeskSupportComment.MaxTextLength);

        request.SyncTicket(HelpdeskTicketStatus.ToDo, [Comment("10001", text)], Now);

        var stored = Assert.Single(request.SupportComments).Text;
        Assert.Equal(HelpdeskSupportComment.MaxTextLength, stored.Length);
        Assert.StartsWith("abc", stored, StringComparison.Ordinal);
    }

    [Fact]
    public void Done_keeps_the_closure_date_from_jira_reopening_clears_it_and_deleted_marks_news_and_closes_at_that_moment()
    {
        var request = Received();
        var closedInJira = Now.AddMinutes(-20);

        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now, closedInJira);
        Assert.Equal(closedInJira, request.ClosedAtUtc);
        Assert.True(request.IsClosed);

        request.SyncTicket(HelpdeskTicketStatus.InProgress, [], Now.AddMinutes(5), Now.AddMinutes(5));
        Assert.Null(request.ClosedAtUtc);
        Assert.False(request.IsClosed);

        request.MarkSeen();
        var deletedAt = Now.AddMinutes(10);
        request.MarkDeletedInJira(deletedAt);
        Assert.Equal(HelpdeskTicketStatus.Deleted, request.TicketStatus);
        Assert.Equal(deletedAt, request.ClosedAtUtc);
        Assert.Equal(deletedAt, request.NewsAtUtc);
        Assert.True(request.IsClosed);
    }

    [Fact]
    public void Only_whoever_asked_or_has_delete_permission_can_delete_and_only_when_closed()
    {
        var open = Received();
        var otherUser = Guid.CreateVersion7();

        // An outsider without delete permission gets 404 even on an open request, never leaking its state.
        Assert.Equal(HelpdeskRequestErrors.NotFound, open.EnsureCanDelete(otherUser, canDeleteCompanyRequests: false).Error);
        Assert.Equal(HelpdeskRequestErrors.NotClosed, open.EnsureCanDelete(open.RequesterUserId!.Value, canDeleteCompanyRequests: false).Error);
        Assert.Equal(HelpdeskRequestErrors.NotClosed, open.EnsureCanDelete(otherUser, canDeleteCompanyRequests: true).Error);

        open.SyncTicket(HelpdeskTicketStatus.Done, [], Now, Now);
        Assert.Equal(HelpdeskRequestErrors.NotFound, open.EnsureCanDelete(otherUser, canDeleteCompanyRequests: false, hasUnsentReplies: true).Error);
        Assert.Equal(HelpdeskRequestErrors.ReplyPending, open.EnsureCanDelete(open.RequesterUserId!.Value, canDeleteCompanyRequests: false, hasUnsentReplies: true).Error);
        Assert.Equal(HelpdeskRequestErrors.ReplyPending, open.EnsureCanDelete(otherUser, canDeleteCompanyRequests: true, hasUnsentReplies: true).Error);
        Assert.True(open.EnsureCanDelete(open.RequesterUserId!.Value, canDeleteCompanyRequests: false).IsSuccess);
        Assert.True(open.EnsureCanDelete(otherUser, canDeleteCompanyRequests: true).IsSuccess);

        var deleted = Received("SOP-133");
        deleted.MarkDeletedInJira(Now);
        Assert.True(deleted.EnsureCanDelete(deleted.RequesterUserId!.Value, canDeleteCompanyRequests: false, hasUnsentReplies: true).IsSuccess);
        Assert.True(deleted.EnsureCanDelete(otherUser, canDeleteCompanyRequests: true, hasUnsentReplies: true).IsSuccess);
    }

    [Fact]
    public void Marking_a_request_with_pending_attachments_deleted_in_jira_closes_its_delivery_and_releases_its_lease()
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No sube video", "Detalle.", Guid.CreateVersion7(),
            "Ana", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], Now).Value;
        Assert.True(request.RecordTicket("SOP-55").IsSuccess);
        var attemptAt = Now;
        for (var i = 0; i < HelpdeskRequest.FailedFromAttempt; i++)
        {
            request.RecordFailure(attemptAt);
            attemptAt = request.NextAttemptAtUtc!.Value;
        }

        Assert.Equal(HelpdeskRequestState.Failed, request.State);
        Assert.True(request.Reserve(Guid.CreateVersion7(), attemptAt.AddMinutes(30), attemptAt).IsSuccess);

        var deletedAt = attemptAt.AddMinutes(1);
        request.MarkDeletedInJira(deletedAt);

        Assert.Equal(HelpdeskRequestState.Received, request.State);
        Assert.Equal(HelpdeskTicketStatus.Deleted, request.TicketStatus);
        Assert.Equal(deletedAt, request.ClosedAtUtc);
        Assert.Null(request.NextAttemptAtUtc);
        Assert.Null(request.LeaseOwner);
        Assert.True(request.IsClosed);
    }

    [Fact]
    public void Closed_retention_expires_only_after_the_configured_days_and_never_while_awaiting_confirmation_or_reopened()
    {
        var problem = Received("SOP-201");
        problem.SyncTicket(HelpdeskTicketStatus.Done, [], Now, Now);

        // With 3-day retention and a 7-day confirmation window, at day 4 an unanswered problem still awaits «¿Se arregló?».
        Assert.True(problem.IsAwaitingConfirmation(Now.AddDays(4), confirmationDays: 7));
        Assert.False(problem.IsExpiredClosed(Now.AddDays(4), retentionDays: 3, confirmationDays: 7));
        // The window comes from the settings: a shorter one, or the 7 days passing, expire it.
        Assert.True(problem.IsExpiredClosed(Now.AddDays(4), retentionDays: 3, confirmationDays: 4));
        Assert.True(problem.IsExpiredClosed(Now.AddDays(7), retentionDays: 3, confirmationDays: 7));

        // Before retentionDays, never expired; if reopened, never expired.
        Assert.False(problem.IsExpiredClosed(Now.AddDays(2), retentionDays: 3, confirmationDays: 1));
        problem.SyncTicket(HelpdeskTicketStatus.InProgress, [], Now.AddDays(8), Now.AddDays(8));
        Assert.False(problem.IsExpiredClosed(Now.AddDays(100), retentionDays: 3, confirmationDays: 7));
    }

    [Fact]
    public void Only_the_answer_to_the_question_ends_the_wait_for_confirmation_not_another_reply()
    {
        var problem = Received("SOP-202");
        problem.SyncTicket(HelpdeskTicketStatus.Done, [], Now, Now);
        var requester = problem.RequesterUserId!.Value;
        Assert.True(HelpdeskReply.Create(problem, requester, "Ana", "Gracias.", Now.AddHours(1)).IsSuccess);

        Assert.True(problem.IsAwaitingConfirmation(Now.AddHours(2), confirmationDays: 7));
        Assert.True(problem.Confirm(requester, true, null, 7, Now.AddHours(2)).IsSuccess);

        Assert.False(problem.IsAwaitingConfirmation(Now.AddHours(3), confirmationDays: 7));
        Assert.True(problem.IsExpiredClosed(Now.AddDays(4), retentionDays: 3, confirmationDays: 7));

        // Resolved again after reopening, it waits again.
        problem.MarkReopened();
        problem.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddDays(1), Now.AddDays(1));
        Assert.True(problem.IsAwaitingConfirmation(Now.AddDays(2), confirmationDays: 7));
    }

    private static HelpdeskSupportCommentContent Comment(string id, string text) => new(id, text, Now.AddMinutes(-5));

    internal static HelpdeskRequest Received(string ticket = "SOP-132")
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda el formulario", "Al tocar Guardar aparece un error.",
            Guid.CreateVersion7(), "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", [], Now.AddHours(-1)).Value;
        Assert.True(request.RecordTicket(ticket).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        return request;
    }
}
