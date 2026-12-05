using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>«¿Se arregló?» (fase 6, JT61 y JT62): a quién se le pregunta, hasta cuándo, y lo que mandan «Se arregló» y «Sigue pasando».</summary>
public sealed class HelpdeskConfirmationTests
{
    private const int Days = 7;
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ResolvedAt = Now.AddHours(-2);

    [Fact]
    public void A_resolved_problem_asks_whoever_asked_until_the_last_moment_of_the_days()
    {
        var request = Resolved();
        var requester = request.RequesterUserId!.Value;

        Assert.True(request.CanConfirm(requester, Days, Now));
        Assert.True(request.CanConfirm(requester, Days, ResolvedAt.AddDays(Days).AddTicks(-1)));
        Assert.False(request.CanConfirm(requester, Days, ResolvedAt.AddDays(Days)));
        Assert.False(request.CanConfirm(requester, Days, ResolvedAt.AddDays(Days + 1)));
    }

    [Fact]
    public void The_projection_of_a_reader_row_answers_like_the_request()
    {
        var request = Resolved();
        var improvement = Resolved(HelpdeskRequestType.Improvement);

        foreach (var (candidate, at) in new[] { (request, Now), (request, ResolvedAt.AddDays(Days)), (improvement, Now) })
        {
            Assert.Equal(candidate.IsAwaitingConfirmation(at, Days), HelpdeskRequest.IsAwaitingConfirmationState(candidate.Origin,
                candidate.Type, candidate.State, candidate.TicketStatus, candidate.ClosedAtUtc, candidate.ConfirmedAtUtc, Days, at));
        }

        Assert.True(HelpdeskRequest.IsAwaitingConfirmationState(request.Origin, request.Type, request.State, request.TicketStatus,
            request.ClosedAtUtc, request.ConfirmedAtUtc, Days, Now));
        Assert.False(HelpdeskRequest.IsAwaitingConfirmationState(HelpdeskRequestOrigin.System, request.Type, request.State,
            request.TicketStatus, request.ClosedAtUtc, null, Days, Now));
    }

    [Fact]
    public void An_improvement_is_not_asked()
    {
        var request = Resolved(HelpdeskRequestType.Improvement);

        Assert.False(request.CanConfirm(request.RequesterUserId!.Value, Days, Now));
    }

    [Fact]
    public void Another_person_and_a_follower_are_not_asked()
    {
        var request = HelpdeskConversationTests.Received("SOP-150");
        var follower = Guid.CreateVersion7();
        Assert.True(request.Join(follower, "Luis Pruebas", "luis@example.com", "Formularios", "/forms", null, "abc1234", null, Now.AddHours(-3)).IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now, ResolvedAt);

        Assert.False(request.CanConfirm(Guid.CreateVersion7(), Days, Now));
        Assert.False(request.CanConfirm(follower, Days, Now));
        Assert.Equal(HelpdeskRequestErrors.ConfirmationNotDue, request.Confirm(follower, true, null, Days, Now).Error);
    }

    [Theory]
    [InlineData(HelpdeskTicketStatus.ToDo)]
    [InlineData(HelpdeskTicketStatus.InProgress)]
    public void A_ticket_that_is_not_resolved_is_not_asked(HelpdeskTicketStatus status)
    {
        var unsynced = HelpdeskConversationTests.Received("SOP-151");
        var open = HelpdeskConversationTests.Received("SOP-152");
        open.SyncTicket(status, [], Now, ResolvedAt);
        var deleted = Resolved();
        deleted.MarkDeletedInJira(Now);

        Assert.False(unsynced.CanConfirm(unsynced.RequesterUserId!.Value, Days, Now));
        Assert.False(open.CanConfirm(open.RequesterUserId!.Value, Days, Now));
        Assert.False(deleted.CanConfirm(deleted.RequesterUserId!.Value, Days, Now));
    }

    [Fact]
    public void Fixed_sends_its_text_as_a_message_of_whoever_asked_and_the_question_goes_away()
    {
        var request = Resolved();
        var requester = request.RequesterUserId!.Value;

        var reply = request.Confirm(requester, true, "lo que sea", Days, Now).Value;

        Assert.Equal((HelpdeskReplyKind.Fixed, "Se arregló.", request.Id, "SOP-160", requester, "Ana Pruebas"),
            (reply.Kind, reply.Text, reply.RequestId, reply.TicketKey, reply.AuthorUserId, reply.AuthorName));
        Assert.False(reply.ReopensTicket);
        Assert.Equal((HelpdeskReplyState.Sending, Now), (reply.State, reply.NextAttemptAtUtc));
        Assert.Equal(Now, request.ConfirmedAtUtc);
        Assert.False(request.CanConfirm(requester, Days, Now.AddMinutes(1)));
        Assert.Equal(HelpdeskRequestErrors.ConfirmationNotDue, request.Confirm(requester, false, "Sigue igual.", Days, Now.AddMinutes(1)).Error);
    }

    [Fact]
    public void Still_happening_sends_what_still_happens_after_its_prefix_and_reopens_the_ticket()
    {
        var request = Resolved();
        var requester = request.RequesterUserId!.Value;

        var reply = request.Confirm(requester, false, "  Sigue sin guardar.  ", Days, Now).Value;

        Assert.Equal((HelpdeskReplyKind.StillHappening, "Sigue pasando. Sigue sin guardar.", requester),
            (reply.Kind, reply.Text, reply.AuthorUserId));
        Assert.True(reply.ReopensTicket);
        Assert.Equal(Now, request.ConfirmedAtUtc);
        Assert.Equal(HelpdeskRequestErrors.ConfirmationNotDue, request.Confirm(requester, true, null, Days, Now.AddMinutes(1)).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Still_happening_needs_what_still_happens(string? text)
    {
        var request = Resolved();

        var result = request.Confirm(request.RequesterUserId!.Value, false, text, Days, Now);

        Assert.Equal(HelpdeskReplyErrors.TextRequired, result.Error);
        Assert.Null(request.ConfirmedAtUtc);
    }

    [Fact]
    public void What_still_happens_fits_in_the_reply_counting_its_prefix()
    {
        var fits = Resolved();
        var tooLong = Resolved();
        var room = HelpdeskReply.MaxTextLength - HelpdeskReply.StillHappeningPrefix.Length;

        Assert.Equal(HelpdeskReply.MaxTextLength,
            fits.Confirm(fits.RequesterUserId!.Value, false, new string('a', room), Days, Now).Value.Text.Length);
        Assert.Equal(HelpdeskReplyErrors.TextTooLong, tooLong.Confirm(tooLong.RequesterUserId!.Value, false, new string('a', room + 1), Days, Now).Error);
        Assert.Equal(HelpdeskReplyErrors.TextInvalid, tooLong.Confirm(tooLong.RequesterUserId!.Value, false, "Sigue \0 igual", Days, Now).Error);
        Assert.Null(tooLong.ConfirmedAtUtc);
    }

    [Fact]
    public void Reopening_clears_the_resolution_and_resolving_again_asks_again()
    {
        var request = Resolved();
        var requester = request.RequesterUserId!.Value;
        Assert.True(request.Confirm(requester, false, "Sigue sin guardar.", Days, Now).IsSuccess);

        // Until the worker moves it, the next query still sees the same resolution: the question does not come back.
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddMinutes(1), ResolvedAt);
        Assert.False(request.CanConfirm(requester, Days, Now.AddMinutes(1)));

        request.MarkReopened();
        Assert.Equal(HelpdeskTicketStatus.ToDo, request.TicketStatus);
        Assert.Null(request.ClosedAtUtc);
        Assert.False(request.CanConfirm(requester, Days, Now.AddMinutes(2)));

        var resolvedAgain = Now.AddDays(1);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], resolvedAgain.AddMinutes(5), resolvedAgain);
        Assert.Equal(resolvedAgain, request.ClosedAtUtc);
        Assert.True(request.CanConfirm(requester, Days, resolvedAgain.AddMinutes(5)));
    }

    private static HelpdeskRequest Resolved(HelpdeskRequestType type = HelpdeskRequestType.Problem)
    {
        var request = HelpdeskRequest.Create(type, "No guarda el formulario", "Al tocar Guardar aparece un error.",
            Guid.CreateVersion7(), "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", [], Now.AddHours(-5)).Value;
        Assert.True(request.RecordTicket("SOP-160").IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddMinutes(-1), ResolvedAt);
        return request;
    }
}
