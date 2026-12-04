using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>Seguir un pedido, la adhesión («A mí también me pasa»), lo nuevo por seguidor y el texto de búsqueda (fase 4).</summary>
public sealed class HelpdeskSimilarAndJoinTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Requester = Guid.CreateVersion7();
    private static readonly Guid FirstFollower = Guid.CreateVersion7();
    private static readonly Guid SecondFollower = Guid.CreateVersion7();

    [Fact]
    public void Only_a_received_request_whose_ticket_is_not_done_or_deleted_is_open()
    {
        var sending = NewRequest();
        Assert.False(sending.IsOpen);

        sending.RecordTicket("SOP-101");
        Assert.False(sending.IsOpen);

        for (var i = 0; i < HelpdeskRequest.FailedFromAttempt; i++) sending.RecordFailure(Now);
        Assert.Equal(HelpdeskRequestState.Failed, sending.State);
        Assert.False(sending.IsOpen);

        sending.MarkReceived();
        Assert.True(sending.IsOpen);

        sending.SyncTicket(HelpdeskTicketStatus.ToDo, [], Now);
        Assert.True(sending.IsOpen);

        sending.SyncTicket(HelpdeskTicketStatus.InProgress, [], Now.AddMinutes(1));
        Assert.True(sending.IsOpen);

        sending.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddMinutes(2), Now.AddMinutes(2));
        Assert.False(sending.IsOpen);

        var deleted = Received("SOP-102");
        deleted.MarkDeletedInJira(Now);
        Assert.False(deleted.IsOpen);
    }

    [Fact]
    public void Joining_own_unopened_failed_resolved_or_deleted_request_is_rejected_and_joining_twice_returns_already_joined()
    {
        var open = Received();
        var ownResult = Join(open, Requester);
        Assert.Equal(("Helpdesk.Request.JoinOwn", ErrorType.Conflict), (ownResult.Error.Code, ownResult.Error.Type));

        var withoutTicket = NewRequest();
        Assert.Equal(("Helpdesk.Request.JoinNotOpen", ErrorType.Conflict), (Join(withoutTicket, FirstFollower).Error.Code, Join(withoutTicket, FirstFollower).Error.Type));

        var sendingWithTicket = NewRequest();
        sendingWithTicket.RecordTicket("SOP-110");
        Assert.Equal("Helpdesk.Request.JoinNotOpen", Join(sendingWithTicket, FirstFollower).Error.Code);

        var failed = NewRequest();
        for (var i = 0; i < HelpdeskRequest.FailedFromAttempt; i++) failed.RecordFailure(Now);
        Assert.Equal("Helpdesk.Request.JoinNotOpen", Join(failed, FirstFollower).Error.Code);

        var resolved = Received("SOP-111");
        resolved.SyncTicket(HelpdeskTicketStatus.Done, [], Now, Now);
        Assert.Equal("Helpdesk.Request.JoinNotOpen", Join(resolved, FirstFollower).Error.Code);

        var deleted = Received("SOP-112");
        deleted.MarkDeletedInJira(Now);
        Assert.Equal("Helpdesk.Request.JoinNotOpen", Join(deleted, FirstFollower).Error.Code);

        Assert.True(Join(open, FirstFollower).IsSuccess);
        var repeated = Join(open, FirstFollower);
        Assert.Equal(("Helpdesk.Request.AlreadyJoined", ErrorType.Conflict), (repeated.Error.Code, repeated.Error.Type));
        Assert.Single(open.Followers);
    }

    [Theory]
    [InlineData("En la planilla tampoco coinciden los totales.", "En la planilla tampoco coinciden los totales.")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void Joining_an_open_request_adds_the_follower_without_news_and_creates_a_sending_adhesion_with_or_without_text(string? inputText, string expectedText)
    {
        var request = Received("SOP-120");
        request.SyncTicket(HelpdeskTicketStatus.InProgress, [], Now.AddMinutes(-10));

        var joined = request.Join(
            FirstFollower,
            "Luis Pruebas",
            "luis@example.com",
            "Respuestas",
            "/forms/456/responses",
            "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
            "abc9876",
            inputText,
            Now);

        Assert.True(joined.IsSuccess);
        Assert.True(request.IsFollowedBy(FirstFollower));
        Assert.False(request.IsFollowedBy(SecondFollower));

        var follower = Assert.Single(request.Followers);
        Assert.Equal((request.Id, FirstFollower), (follower.RequestId, follower.UserId));
        Assert.Null(follower.NewsAtUtc);

        var reply = joined.Value;
        Assert.Equal(HelpdeskReplyKind.MeToo, reply.Kind);
        Assert.Equal(request.Id, reply.RequestId);
        Assert.Equal("SOP-120", reply.TicketKey);
        Assert.Equal(FirstFollower, reply.AuthorUserId);
        Assert.Equal("Luis Pruebas", reply.AuthorName);
        Assert.Equal("luis@example.com", reply.AuthorEmail);
        Assert.Equal("Respuestas", reply.ScreenName);
        Assert.Equal("/forms/456/responses", reply.ScreenPath);
        Assert.Equal("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01", reply.LastTraceId);
        Assert.Equal("abc9876", reply.AppVersion);
        Assert.Equal(expectedText, reply.Text);
        Assert.Equal(HelpdeskReplyState.Sending, reply.State);
        Assert.Equal(Now, reply.NextAttemptAtUtc);
        Assert.Equal($"respuesta-{reply.Id:D}", reply.CommentMarker);
        Assert.DoesNotContain("luis@example.com", reply.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Joining_validates_screen_trace_and_optional_text_without_adding_the_follower_on_error()
    {
        var request = Received();

        Assert.Equal("Helpdesk.Request.ScreenInvalid",
            Join(request, FirstFollower, screenName: new string('s', HelpdeskRequest.MaxScreenNameLength + 1)).Error.Code);
        Assert.Equal("Helpdesk.Request.ScreenInvalid",
            Join(request, FirstFollower, screenPath: "/forms\0").Error.Code);
        Assert.Equal("Helpdesk.Request.TraceIdInvalid",
            Join(request, FirstFollower, lastTraceId: new string('0', HelpdeskRequest.MaxTraceIdLength + 1)).Error.Code);
        Assert.Equal("Helpdesk.Reply.TextTooLong",
            Join(request, FirstFollower, text: new string('a', HelpdeskReply.MaxTextLength + 1)).Error.Code);
        Assert.Equal("Helpdesk.Reply.TextInvalid",
            Join(request, FirstFollower, text: "Texto\0inválido").Error.Code);

        Assert.Empty(request.Followers);
        Assert.False(request.IsFollowedBy(FirstFollower));
    }

    [Fact]
    public void Syncing_news_marks_requester_and_every_follower_and_opening_clears_only_that_follower()
    {
        var request = Received();
        Assert.True(Join(request, FirstFollower).IsSuccess);
        Assert.True(Join(request, SecondFollower, authorName: "Carla Pruebas", authorEmail: "carla@example.com").IsSuccess);

        var newsAt = Now.AddMinutes(5);
        request.SyncTicket(HelpdeskTicketStatus.InProgress, [new HelpdeskSupportCommentContent("10001", "Lo estamos revisando.", Now)], newsAt);

        Assert.Equal(newsAt, request.NewsAtUtc);
        Assert.All(request.Followers, follower => Assert.Equal(newsAt, follower.NewsAtUtc));

        request.MarkSeenBy(FirstFollower);

        Assert.Equal(newsAt, request.NewsAtUtc);
        Assert.Null(request.Followers.Single(follower => follower.UserId == FirstFollower).NewsAtUtc);
        Assert.Equal(newsAt, request.Followers.Single(follower => follower.UserId == SecondFollower).NewsAtUtc);

        request.MarkSeen();

        Assert.Null(request.NewsAtUtc);
        Assert.Equal(newsAt, request.Followers.Single(follower => follower.UserId == SecondFollower).NewsAtUtc);
    }

    [Fact]
    public void Search_text_and_search_terms_normalize_accents_case_enie_signs_spaces_short_repeated_and_cap_at_eight()
    {
        var request = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "  ¡Los TOTALES del «Tablero»   no coinciden!  ",
            "En el año 2026,\nla contraseña   y el camión fallan en pingüino.",
            Requester,
            "Ana Pruebas",
            "ana@example.com",
            "Formularios",
            "/forms",
            null,
            "abc1234",
            [],
            Now).Value;

        Assert.Equal(
            "¡los totales del «tablero» no coinciden! en el ano 2026, la contrasena y el camion fallan en pinguino.",
            request.SearchText);

        var terms = HelpdeskRequest.SearchTermsOf(
            "  ¡Los   TOTALES, del «tablero» no dan: año 2026, TOTALES & contraseña | a!b (camión) pingüino octavo noveno décimo  ");

        Assert.Equal(
            ["los", "totales", "del", "tablero", "dan", "ano", "2026", "contrasena"],
            terms);
        Assert.Empty(HelpdeskRequest.SearchTermsOf("  de a 12 !?&*  "));
        Assert.Empty(HelpdeskRequest.SearchTermsOf(null));
    }

    private static Result<HelpdeskReply> Join(
        HelpdeskRequest request,
        Guid userId,
        string authorName = "Luis Pruebas",
        string authorEmail = "luis@example.com",
        string screenName = "Formularios",
        string screenPath = "/forms",
        string? lastTraceId = null,
        string appVersion = "abc1234",
        string? text = "También me pasa.") =>
        request.Join(userId, authorName, authorEmail, screenName, screenPath, lastTraceId, appVersion, text, Now);

    private static HelpdeskRequest NewRequest() =>
        HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "No guarda el formulario",
            "Al tocar Guardar aparece un error.",
            Requester,
            "Ana Pruebas",
            "ana@example.com",
            "Formularios",
            "/forms/123",
            null,
            "abc1234",
            [],
            Now.AddHours(-1)).Value;

    private static HelpdeskRequest Received(string ticket = "SOP-132")
    {
        var request = NewRequest();
        Assert.True(request.RecordTicket(ticket).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        return request;
    }
}
