using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>La respuesta de quien pidió y su cola de envío, como la del pedido.</summary>
public sealed class HelpdeskReplyTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Owner = Guid.CreateVersion7();
    private static readonly Guid OtherOwner = Guid.CreateVersion7();

    [Fact]
    public void A_new_reply_keeps_its_ticket_and_author_and_is_due_at_once()
    {
        var request = HelpdeskConversationTests.Received("SOP-140");

        var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "  Sí, pasa siempre.  ", Now).Value;

        Assert.Equal((request.Id, "SOP-140", request.RequesterUserId, "Ana Pruebas", "Sí, pasa siempre.", HelpdeskReplyKind.Reply),
            (reply.RequestId, reply.TicketKey, reply.AuthorUserId, reply.AuthorName, reply.Text, reply.Kind));
        Assert.Null(reply.AuthorEmail);
        Assert.Equal((HelpdeskReplyState.Sending, 0, Now), (reply.State, reply.Attempts, reply.NextAttemptAtUtc));
        Assert.Null(reply.CommentId);
        Assert.Equal($"respuesta-{reply.Id:D}", reply.CommentMarker);
    }

    [Fact]
    public void A_follower_reply_keeps_the_follower_id_and_name()
    {
        var request = HelpdeskConversationTests.Received("SOP-141");
        var followerId = Guid.CreateVersion7();
        Assert.True(request.Join(followerId, "Luis Pruebas", "luis@example.com", "Formularios", "/forms", null, "abc1234", null, Now).IsSuccess);

        var reply = HelpdeskReply.Create(request, followerId, "Luis Pruebas", "A mí me volvió a pasar hoy.", Now.AddMinutes(3)).Value;

        Assert.Equal((HelpdeskReplyKind.Reply, followerId, "Luis Pruebas", "A mí me volvió a pasar hoy."),
            (reply.Kind, reply.AuthorUserId, reply.AuthorName, reply.Text));
        Assert.Null(reply.AuthorEmail);
    }

    [Fact]
    public void A_reply_waits_for_the_ticket()
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Error al guardar.", Guid.CreateVersion7(), "Ana Pruebas",
            "ana@example.com", "Formularios", "/forms", null, "abc1234", [], Now).Value;

        Assert.Equal("Helpdesk.Reply.TicketMissing",
            HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Hola", Now).Error.Code);
    }

    [Fact]
    public void A_reply_to_a_request_deleted_in_jira_is_rejected()
    {
        var deleted = HelpdeskConversationTests.Received();
        deleted.MarkDeletedInJira(Now);

        Assert.Equal(HelpdeskReplyErrors.TicketDeleted,
            HelpdeskReply.Create(deleted, deleted.RequesterUserId!.Value, deleted.RequesterName, "Hola", Now).Error);
    }

    [Theory]
    [InlineData("", "Helpdesk.Reply.TextRequired")]
    [InlineData("   ", "Helpdesk.Reply.TextRequired")]
    [InlineData(null, "Helpdesk.Reply.TextRequired")]
    [InlineData("a\0b", "Helpdesk.Reply.TextInvalid")]
    public void A_reply_without_text_or_with_text_that_cannot_be_stored_is_rejected(string? text, string code)
    {
        var request = HelpdeskConversationTests.Received();

        Assert.Equal(code, HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, text, Now).Error.Code);
    }

    [Fact]
    public void A_reply_accepts_up_to_the_length_of_a_description()
    {
        var request = HelpdeskConversationTests.Received();

        Assert.True(HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, new string('a', HelpdeskReply.MaxTextLength), Now).IsSuccess);
        Assert.Equal("Helpdesk.Reply.TextTooLong",
            HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, new string('a', HelpdeskReply.MaxTextLength + 1), Now).Error.Code);
    }

    [Fact]
    public void Another_owner_does_not_take_a_reserved_reply_and_the_own_reservation_confirms()
    {
        var reply = NewReply();

        Assert.True(reply.Reserve(Owner, Now.AddMinutes(10), Now).IsSuccess);

        Assert.Equal("Helpdesk.Reply.Reserved", reply.Reserve(OtherOwner, Now.AddMinutes(11), Now.AddMinutes(1)).Error.Code);
        Assert.True(reply.IsReservedBy(Owner, Now.AddMinutes(1)));
        Assert.False(reply.IsReservedBy(OtherOwner, Now.AddMinutes(1)));
    }

    [Fact]
    public void An_expired_reservation_counts_as_an_uncertain_attempt_and_is_not_taken()
    {
        var reply = NewReply();
        reply.Reserve(Owner, Now.AddMinutes(10), Now);

        var expired = reply.Reserve(OtherOwner, Now.AddMinutes(21), Now.AddMinutes(11));

        Assert.Equal("Helpdesk.Reply.NotDue", expired.Error.Code);
        Assert.Equal((1, true, Now.AddMinutes(12)), (reply.Attempts, reply.LastAttemptUncertain, reply.NextAttemptAtUtc));
        Assert.Null(reply.LeaseOwner);
        Assert.False(reply.IsReservedBy(Owner, Now.AddMinutes(11)));
    }

    [Fact]
    public void A_reply_that_is_not_due_is_not_taken()
    {
        var reply = NewReply();
        reply.RecordFailure(Now);

        Assert.Equal("Helpdesk.Reply.NotDue", reply.Reserve(Owner, Now.AddMinutes(10), Now.AddSeconds(30)).Error.Code);
        Assert.True(reply.Reserve(Owner, Now.AddMinutes(11), Now.AddMinutes(1)).IsSuccess);
    }

    [Fact]
    public void Failures_wait_longer_each_time_and_from_the_fifth_the_reply_shows_failed_but_is_still_due()
    {
        var reply = NewReply();

        for (var attempt = 1; attempt < HelpdeskRequest.FailedFromAttempt; attempt++) reply.RecordFailure(Now);
        Assert.Equal(HelpdeskReplyState.Sending, reply.State);
        Assert.Equal(Now.AddMinutes(8), reply.NextAttemptAtUtc);

        reply.RecordUncertain(Now);

        Assert.Equal((HelpdeskReplyState.Failed, 5, Now.AddMinutes(16)), (reply.State, reply.Attempts, reply.NextAttemptAtUtc));
        Assert.True(reply.LastAttemptUncertain);
    }

    [Fact]
    public void A_failure_after_an_uncertain_attempt_keeps_searching_first()
    {
        var reply = NewReply();
        reply.RecordUncertain(Now);

        reply.RecordFailure(Now.AddMinutes(1));

        Assert.True(reply.LastAttemptUncertain);
    }

    [Fact]
    public void Sending_keeps_the_comment_once_and_releases_the_reservation()
    {
        var reply = NewReply();
        reply.RecordUncertain(Now);
        reply.Reserve(Owner, Now.AddMinutes(12), Now.AddMinutes(2));

        Assert.True(reply.MarkSent("10077").IsSuccess);

        Assert.Equal((HelpdeskReplyState.Sent, "10077", false), (reply.State, reply.CommentId, reply.LastAttemptUncertain));
        Assert.Null(reply.NextAttemptAtUtc);
        Assert.Null(reply.LeaseOwner);
        Assert.True(reply.MarkSent("10077").IsSuccess);
        Assert.Equal("Helpdesk.Reply.CommentAlreadyRecorded", reply.MarkSent("10078").Error.Code);
        Assert.Equal("Helpdesk.Reply.NotDue", reply.Reserve(Owner, Now.AddMinutes(30), Now.AddMinutes(20)).Error.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123456789012345678901234567890123")]
    public void A_comment_id_that_is_empty_or_too_long_is_rejected(string commentId)
    {
        Assert.Equal("Helpdesk.Reply.CommentIdInvalid", NewReply().MarkSent(commentId).Error.Code);
    }

    private static HelpdeskReply NewReply()
    {
        var request = HelpdeskConversationTests.Received();
        return HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Sí, pasa siempre.", Now).Value;
    }
}
