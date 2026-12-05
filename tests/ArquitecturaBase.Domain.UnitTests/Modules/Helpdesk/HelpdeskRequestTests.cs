using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskRequestTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Requester = Guid.CreateVersion7();
    private static readonly Guid Owner = Guid.CreateVersion7();
    private static readonly Guid OtherOwner = Guid.CreateVersion7();

    [Fact]
    public void A_new_request_keeps_what_was_asked_and_is_due_at_once()
    {
        var files = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };

        var request = Create(attachments: files).Value;

        Assert.Equal(HelpdeskRequestType.Problem, request.Type);
        Assert.Equal("No guarda el formulario", request.Title);
        Assert.Equal(Requester, request.RequesterUserId);
        Assert.Equal("Ana Pruebas", request.RequesterName);
        Assert.Equal("ana@example.com", request.RequesterEmail);
        Assert.Equal("Formularios", request.ScreenName);
        Assert.Equal("/forms/123", request.ScreenPath);
        Assert.Equal("0123456789abcdef0123456789abcdef", request.LastTraceId);
        Assert.Equal("abc1234", request.AppVersion);
        Assert.Equal(HelpdeskRequestState.Sending, request.State);
        Assert.Equal(0, request.Attempts);
        Assert.Equal(Now, request.NextAttemptAtUtc);
        Assert.Null(request.TicketKey);
        Assert.Null(request.LeaseOwner);
        Assert.Equal(files, request.Attachments.OrderBy(x => x.Position).Select(x => x.StoredFileId));
        Assert.Equal([0, 1], request.Attachments.Select(x => x.Position).Order());
        Assert.All(request.Attachments, x => Assert.Equal(request.Id, x.RequestId));
    }

    [Fact]
    public void The_title_and_the_description_are_trimmed_and_accept_their_maximum_length()
    {
        var request = Create(
            title: "  " + new string('t', HelpdeskRequest.MaxTitleLength) + " ",
            description: new string('d', HelpdeskRequest.MaxDescriptionLength)).Value;

        Assert.Equal(HelpdeskRequest.MaxTitleLength, request.Title.Length);
        Assert.Equal(HelpdeskRequest.MaxDescriptionLength, request.Description.Length);
    }

    [Theory]
    [InlineData(121, 10, "Helpdesk.Request.TitleTooLong")]
    [InlineData(0, 10, "Helpdesk.Request.TitleRequired")]
    [InlineData(10, 4001, "Helpdesk.Request.DescriptionTooLong")]
    [InlineData(10, 0, "Helpdesk.Request.DescriptionRequired")]
    public void A_title_or_a_description_out_of_its_length_is_rejected(int titleLength, int descriptionLength, string code)
    {
        var result = Create(title: new string('t', titleLength), description: new string('d', descriptionLength));

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void An_unknown_type_is_rejected()
    {
        Assert.Equal(HelpdeskRequestErrors.TypeInvalid, Create(type: (HelpdeskRequestType)7).Error);
    }

    [Fact]
    public void More_screenshots_than_the_maximum_are_rejected()
    {
        var files = Enumerable.Range(0, HelpdeskRequest.MaxAttachments + 1).Select(_ => Guid.CreateVersion7()).ToArray();

        Assert.Equal(HelpdeskRequestErrors.TooManyAttachments, Create(attachments: files).Error);
    }

    // Las mitades sueltas de un emoji se arman acá: los datos de una teoría se serializan y las cambian por U+FFFD.
    [Fact]
    public void A_title_or_a_description_that_cannot_be_stored_is_rejected()
    {
        const string valid = "Al tocar Guardar.";

        Assert.Equal(HelpdeskRequestErrors.TitleInvalid, Create(title: "No guarda\0").Error);
        Assert.Equal(HelpdeskRequestErrors.TitleInvalid, Create(title: "No guarda " + '\ud83d').Error);
        Assert.Equal(HelpdeskRequestErrors.DescriptionInvalid, Create(description: "Al tocar\0 " + valid).Error);
        Assert.Equal(HelpdeskRequestErrors.DescriptionInvalid, Create(description: "Al tocar " + '\udc00' + valid).Error);
    }

    [Fact]
    public void A_title_with_a_whole_emoji_is_stored()
    {
        Assert.Equal("No guarda 😀", Create(title: "No guarda 😀").Value.Title);
    }

    // El título es el resumen del ticket, y Jira rechaza uno con saltos de línea: el pedido quedaría sin enviarse nunca.
    [Theory]
    [InlineData("Una línea\nY otra")]
    [InlineData("Una línea\r\nY otra")]
    [InlineData("Con\ttabulación")]
    public void A_title_on_more_than_one_line_is_rejected_because_it_is_the_ticket_summary(string title)
    {
        Assert.Equal(HelpdeskRequestErrors.TitleInvalid, Create(title: title).Error);
    }

    [Fact]
    public void A_description_keeps_its_lines()
    {
        Assert.Equal("Al tocar Guardar.\nNo pasa nada.", Create(description: "Al tocar Guardar.\nNo pasa nada.").Value.Description);
    }

    [Fact]
    public void The_same_screenshot_twice_is_rejected()
    {
        var file = Guid.CreateVersion7();

        Assert.Equal(HelpdeskRequestErrors.AttachmentRepeated, Create(attachments: [file, Guid.CreateVersion7(), file]).Error);
    }

    [Theory]
    [InlineData(HelpdeskRequest.MaxScreenNameLength + 1, 1, 1, "Helpdesk.Request.ScreenInvalid")]
    [InlineData(1, HelpdeskRequest.MaxScreenPathLength + 1, 1, "Helpdesk.Request.ScreenInvalid")]
    [InlineData(1, 1, HelpdeskRequest.MaxTraceIdLength + 1, "Helpdesk.Request.TraceIdInvalid")]
    public void What_the_screen_sends_beyond_its_length_is_a_validation_error(int screenName, int screenPath, int traceId, string code)
    {
        var result = Create(
            screenName: new string('s', screenName),
            screenPath: new string('p', screenPath),
            lastTraceId: new string('0', traceId));

        Assert.Equal(code, result.Error.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void What_the_screen_sends_at_its_maximum_length_is_kept()
    {
        var request = Create(
            screenName: new string('s', HelpdeskRequest.MaxScreenNameLength),
            screenPath: new string('p', HelpdeskRequest.MaxScreenPathLength),
            lastTraceId: new string('0', HelpdeskRequest.MaxTraceIdLength)).Value;

        Assert.Equal(HelpdeskRequest.MaxScreenPathLength, request.ScreenPath.Length);
    }

    [Theory]
    [InlineData("/forms\0", null, "Helpdesk.Request.ScreenInvalid")]
    [InlineData("/forms", "abc\0", "Helpdesk.Request.TraceIdInvalid")]
    public void What_the_screen_sends_that_cannot_be_stored_is_a_validation_error(string screenPath, string? lastTraceId, string code)
    {
        Assert.Equal(code, Create(screenPath: screenPath, lastTraceId: lastTraceId).Error.Code);
    }

    [Fact]
    public void What_the_server_puts_beyond_its_length_is_a_bug()
    {
        var tooLongName = new string('n', HelpdeskRequest.MaxRequesterNameLength + 1);
        var tooLongEmail = new string('e', HelpdeskRequest.MaxRequesterEmailLength + 1);
        var tooLongVersion = new string('v', HelpdeskRequest.MaxAppVersionLength + 1);

        Assert.ThrowsAny<ArgumentException>(() => Create(requesterName: tooLongName));
        Assert.ThrowsAny<ArgumentException>(() => Create(requesterEmail: tooLongEmail));
        Assert.ThrowsAny<ArgumentException>(() => Create(appVersion: tooLongVersion));
    }

    [Fact]
    public void A_due_request_is_reserved_until_the_given_time()
    {
        var request = Create().Value;

        Assert.True(request.Reserve(Owner, Now.AddMinutes(2), Now).IsSuccess);

        Assert.Equal(Owner, request.LeaseOwner);
        Assert.Equal(Now.AddMinutes(2), request.LeaseExpiresAtUtc);
        Assert.True(request.IsReservedBy(Owner, Now.AddMinutes(1)));
        Assert.False(request.IsReservedBy(Owner, Now.AddMinutes(2)));
        Assert.False(request.IsReservedBy(OtherOwner, Now.AddMinutes(1)));
    }

    [Fact]
    public void A_current_reservation_of_another_owner_is_rejected()
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);

        Assert.Equal(HelpdeskRequestErrors.Reserved, request.Reserve(OtherOwner, Now.AddMinutes(3), Now.AddMinutes(1)).Error);
        Assert.Equal(Owner, request.LeaseOwner);
        Assert.Equal(0, request.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_expired_reservation_without_a_ticket_counts_an_uncertain_attempt_and_is_taken_after_the_wait(bool sameOwner)
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);
        var next = sameOwner ? Owner : OtherOwner;
        var expired = Now.AddMinutes(2);

        Assert.Equal(HelpdeskRequestErrors.NotDue, request.Reserve(next, expired.AddMinutes(2), expired).Error);

        Assert.Equal(1, request.Attempts);
        Assert.True(request.LastAttemptUncertain);
        Assert.Equal(expired.Add(HelpdeskRequest.SearchDelay), request.NextAttemptAtUtc);
        Assert.Null(request.LeaseOwner);
        Assert.Null(request.LeaseExpiresAtUtc);
        Assert.Equal(HelpdeskRequestErrors.NotDue, request.Reserve(next, expired.AddMinutes(3), expired.AddSeconds(59)).Error);
        Assert.Equal(1, request.Attempts);

        var due = expired.Add(HelpdeskRequest.SearchDelay);
        Assert.True(request.Reserve(next, due.AddMinutes(2), due).IsSuccess);
        Assert.Equal(next, request.LeaseOwner);
        Assert.True(request.LastAttemptUncertain);
    }

    [Fact]
    public void An_expired_reservation_with_a_ticket_counts_a_failure_without_marking_it_uncertain()
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);
        request.RecordTicket("SOP-12");

        Assert.Equal(HelpdeskRequestErrors.NotDue, request.Reserve(OtherOwner, Now.AddMinutes(4), Now.AddMinutes(2)).Error);

        Assert.Equal(1, request.Attempts);
        Assert.False(request.LastAttemptUncertain);
        Assert.Equal(Now.AddMinutes(3), request.NextAttemptAtUtc);
        Assert.Null(request.LeaseOwner);
        Assert.Equal("SOP-12", request.TicketKey);
    }

    [Fact]
    public void A_host_that_falls_on_every_attempt_takes_the_request_to_failed_from_the_fifth_and_keeps_it_scheduled()
    {
        var request = Create().Value;
        var states = new List<HelpdeskRequestState>();

        for (var i = 0; i < 6; i++)
        {
            var due = request.NextAttemptAtUtc!.Value;
            Assert.True(request.Reserve(Owner, due.AddMinutes(2), due).IsSuccess);

            // El host se cae: nadie confirma, y la reserva vence.
            request.Reserve(OtherOwner, due.AddMinutes(4), due.AddMinutes(2));
            states.Add(request.State);
        }

        Assert.Equal(6, request.Attempts);
        Assert.True(request.LastAttemptUncertain);
        Assert.NotNull(request.NextAttemptAtUtc);
        Assert.Equal(
            [
                HelpdeskRequestState.Sending, HelpdeskRequestState.Sending, HelpdeskRequestState.Sending,
                HelpdeskRequestState.Sending, HelpdeskRequestState.Failed, HelpdeskRequestState.Failed,
            ],
            states);
    }

    [Fact]
    public void A_reservation_that_does_not_end_after_now_is_a_bug_of_the_caller()
    {
        var request = Create().Value;

        Assert.ThrowsAny<ArgumentException>(() => request.Reserve(Owner, Now, Now));
        Assert.ThrowsAny<ArgumentException>(() => request.Reserve(Owner, Now.AddSeconds(-1), Now));
        Assert.Null(request.LeaseOwner);
    }

    [Fact]
    public void The_same_owner_renews_its_own_reservation()
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);

        Assert.True(request.Reserve(Owner, Now.AddMinutes(3), Now.AddMinutes(1)).IsSuccess);
        Assert.Equal(Now.AddMinutes(3), request.LeaseExpiresAtUtc);
    }

    [Fact]
    public void A_request_whose_next_attempt_has_not_come_is_not_reserved()
    {
        var request = Create().Value;
        request.RecordFailure(Now);

        Assert.Equal(HelpdeskRequestErrors.NotDue, request.Reserve(Owner, Now.AddMinutes(2), Now.AddSeconds(59)).Error);
        Assert.Null(request.LeaseOwner);
        Assert.True(request.Reserve(Owner, Now.AddMinutes(3), Now.AddMinutes(1)).IsSuccess);
    }

    [Fact]
    public void The_ticket_key_and_its_number_are_recorded_once()
    {
        var request = Create().Value;

        Assert.True(request.RecordTicket("SOP-132").IsSuccess);
        Assert.True(request.RecordTicket("SOP-132").IsSuccess);

        Assert.Equal(HelpdeskRequestErrors.TicketAlreadyRecorded, request.RecordTicket("SOP-133").Error);
        Assert.Equal("SOP-132", request.TicketKey);
        Assert.Equal(132, request.TicketNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("SOP")]
    [InlineData("SOP-")]
    [InlineData("-12")]
    [InlineData("SOP-12a")]
    [InlineData("SOP-99999999999")]
    [InlineData("sop-12")]
    [InlineData("Sop-12")]
    [InlineData("1SOP-12")]
    [InlineData("_SOP-12")]
    [InlineData("SO P-12")]
    [InlineData("SO-P-12")]
    [InlineData("SÓP-12")]
    [InlineData("SOP--12")]
    [InlineData("SOP-+12")]
    public void A_key_without_a_project_and_a_number_is_not_recorded(string key)
    {
        var request = Create().Value;

        Assert.Equal(HelpdeskRequestErrors.TicketKeyInvalid, request.RecordTicket(key).Error);
        Assert.Null(request.TicketKey);
        Assert.Null(request.TicketNumber);
    }

    [Theory]
    [InlineData("SOP-1", 1)]
    [InlineData("S-100", 100)]
    [InlineData("SOP2-7", 7)]
    [InlineData("SOP_DEV-42", 42)]
    public void A_key_with_the_form_of_jira_is_recorded(string key, int number)
    {
        var request = Create().Value;

        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.Equal(number, request.TicketNumber);
    }

    [Fact]
    public void An_uncertain_attempt_with_a_ticket_counts_without_marking_it_uncertain()
    {
        var request = Create().Value;
        request.RecordTicket("SOP-7");

        request.RecordUncertain(Now);

        Assert.Equal(1, request.Attempts);
        Assert.False(request.LastAttemptUncertain);
    }

    [Fact]
    public void A_recorded_ticket_clears_the_uncertain_attempt()
    {
        var request = Create().Value;
        request.RecordUncertain(Now);

        request.RecordTicket("SOP-7");

        Assert.False(request.LastAttemptUncertain);
    }

    [Fact]
    public void An_uncertain_attempt_waits_for_the_search_and_releases_the_reservation()
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);

        request.RecordUncertain(Now);

        Assert.True(request.LastAttemptUncertain);
        Assert.Equal(1, request.Attempts);
        Assert.Equal(Now.Add(HelpdeskRequest.SearchDelay), request.NextAttemptAtUtc);
        Assert.Equal(TimeSpan.FromMinutes(1), HelpdeskRequest.SearchDelay);
        Assert.Null(request.LeaseOwner);
        Assert.Null(request.LeaseExpiresAtUtc);
    }

    [Fact]
    public void Failures_wait_longer_each_time_up_to_an_hour_and_fail_from_the_fifth_attempt_without_stopping()
    {
        var request = Create().Value;
        int[] expectedMinutes = [1, 2, 4, 8, 16, 32, 60, 60];
        var states = new List<HelpdeskRequestState>();

        foreach (var minutes in expectedMinutes)
        {
            var due = request.NextAttemptAtUtc!.Value;
            Assert.True(request.Reserve(Owner, due.AddMinutes(2), due).IsSuccess);

            request.RecordFailure(due);

            Assert.Equal(due.AddMinutes(minutes), request.NextAttemptAtUtc);
            Assert.Null(request.LeaseOwner);
            states.Add(request.State);
        }

        Assert.Equal(expectedMinutes.Length, request.Attempts);
        Assert.Equal(
            [
                HelpdeskRequestState.Sending, HelpdeskRequestState.Sending, HelpdeskRequestState.Sending,
                HelpdeskRequestState.Sending, HelpdeskRequestState.Failed, HelpdeskRequestState.Failed,
                HelpdeskRequestState.Failed, HelpdeskRequestState.Failed,
            ],
            states);
    }

    [Fact]
    public void An_uncertain_attempt_counts_as_a_failed_one_and_never_waits_less_than_the_search()
    {
        var request = Create().Value;
        for (var i = 0; i < 4; i++)
        {
            request.RecordFailure(Now);
        }

        request.RecordUncertain(Now);

        Assert.Equal(5, request.Attempts);
        Assert.Equal(HelpdeskRequestState.Failed, request.State);
        Assert.Equal(Now.AddMinutes(16), request.NextAttemptAtUtc);
    }

    [Fact]
    public void A_failure_keeps_the_uncertain_attempt_so_the_next_one_still_searches()
    {
        var request = Create().Value;
        request.RecordUncertain(Now);

        request.RecordFailure(Now.AddMinutes(1));

        Assert.True(request.LastAttemptUncertain);
    }

    [Fact]
    public void A_received_request_releases_the_reservation_and_is_not_reserved_again()
    {
        var request = Create().Value;
        for (var i = 0; i < 5; i++)
        {
            request.RecordFailure(Now);
        }

        Assert.True(request.Reserve(Owner, Now.AddHours(1).AddMinutes(2), Now.AddHours(1)).IsSuccess);
        request.RecordTicket("SOP-99");

        Assert.True(request.MarkReceived().IsSuccess);

        Assert.Equal(HelpdeskRequestState.Received, request.State);
        Assert.Null(request.LeaseOwner);
        Assert.Null(request.LeaseExpiresAtUtc);
        Assert.Null(request.NextAttemptAtUtc);
        Assert.Equal(HelpdeskRequestErrors.NotDue, request.Reserve(Owner, Now.AddDays(1), Now.AddHours(2)).Error);
    }

    [Fact]
    public void A_request_without_a_ticket_is_not_received()
    {
        var request = Create().Value;

        Assert.Equal(HelpdeskRequestErrors.TicketMissing, request.MarkReceived().Error);
        Assert.Equal(HelpdeskRequestState.Sending, request.State);
    }

    [Fact]
    public void The_text_of_the_request_is_not_in_its_description()
    {
        var text = Create().Value.ToString();

        Assert.DoesNotContain("formulario", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ana", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E }, null)]
    [InlineData(new byte[] { }, null)]
    public void A_screenshot_is_a_png_or_a_jpg_by_its_bytes(byte[] content, string? expected)
    {
        Assert.Equal(expected, HelpdeskRequest.AttachmentContentTypeOf(content));
        if (expected is not null) Assert.Contains(expected, HelpdeskRequest.AttachmentContentTypes);
    }

    [Fact]
    public void A_request_with_a_video_keeps_its_file_id_and_rejects_sharing_it_with_a_screenshot()
    {
        var capture = Guid.CreateVersion7();
        var video = Guid.CreateVersion7();

        var created = Create(attachments: [capture], videoFileId: video).Value;

        Assert.Equal(video, created.VideoFileId);
        Assert.Equal(HelpdeskRequestErrors.AttachmentRepeated, Create(attachments: [capture], videoFileId: capture).Error);
        Assert.ThrowsAny<ArgumentException>(() => Create(videoFileId: Guid.Empty));
    }

    [Fact]
    public void A_video_key_parses_only_with_the_prefix_and_two_non_empty_guids()
    {
        var userId = Guid.CreateVersion7();
        var videoId = Guid.CreateVersion7();
        var valid = HelpdeskRequest.VideoKeyFor(userId, videoId);

        Assert.True(HelpdeskRequest.TryParseVideoKey(valid, out var owner));
        Assert.Equal(userId, owner);

        Assert.False(HelpdeskRequest.TryParseVideoKey(null, out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey("", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"other/{userId:D}/{videoId:D}", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"helpdesk/videos/{userId:N}/{videoId:D}", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"helpdesk/videos/{Guid.Empty:D}/{videoId:D}", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"helpdesk/videos/{userId:D}/{Guid.Empty:D}", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"helpdesk/videos/{userId:D}/{videoId:D}/extra", out _));
        Assert.False(HelpdeskRequest.TryParseVideoKey($"helpdesk/videos/{userId:D}/../{videoId:D}", out _));
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2' }, "video/mp4", "video.mp4")]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x14, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'q', (byte)'t', (byte)' ', (byte)' ' }, "video/quicktime", "video.mov")]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m' }, "video/mp4", "video.mp4")]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81, 0x01, 0x42, 0xF2, 0x81, 0x04, 0x42, 0xF3, 0x81, 0x08, 0x42, 0x82, 0x84, (byte)'w', (byte)'e', (byte)'b', (byte)'m', 0x42, 0x87, 0x81, 0x04, 0x42, 0x85, 0x81, 0x02 }, "video/webm", "video.webm")]
    public void A_video_is_mp4_mov_or_webm_by_its_header_bytes(byte[] header, string expectedType, string expectedName)
    {
        var type = HelpdeskRequest.VideoContentTypeOf(header);

        Assert.Equal(expectedType, type);
        Assert.Contains(expectedType, HelpdeskRequest.VideoContentTypes);
        Assert.Equal(expectedName, HelpdeskRequest.VideoFileNameOf(type!));
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x08, (byte)'m', (byte)'o', (byte)'o', (byte)'v' })]
    // A Matroska that is not WebM, a HEIC photo, an M4A audio and a WebM header cut before its DocType.
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0xA3, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81, 0x01, 0x42, 0xF2, 0x81, 0x04, 0x42, 0xF3, 0x81, 0x08, 0x42, 0x82, 0x88, (byte)'m', (byte)'a', (byte)'t', (byte)'r', (byte)'o', (byte)'s', (byte)'k', (byte)'a', 0x42, 0x87, 0x81, 0x04, 0x42, 0x85, 0x81, 0x02 })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c' })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ' })]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81 })]
    public void Non_video_headers_are_rejected(byte[] header)
    {
        Assert.Null(HelpdeskRequest.VideoContentTypeOf(header));
    }

    private static Result<HelpdeskRequest> Create(
        HelpdeskRequestType type = HelpdeskRequestType.Problem,
        string title = "No guarda el formulario",
        string description = "Al tocar Guardar aparece un error.",
        IReadOnlyList<Guid>? attachments = null,
        string requesterName = "Ana Pruebas",
        string requesterEmail = "ana@example.com",
        string screenName = "Formularios",
        string screenPath = "/forms/123",
        string? lastTraceId = "0123456789abcdef0123456789abcdef",
        string appVersion = "abc1234",
        Guid? videoFileId = null) =>
        HelpdeskRequest.Create(
            type,
            title,
            description,
            Requester,
            requesterName,
            requesterEmail,
            screenName,
            screenPath,
            lastTraceId,
            appVersion,
            attachments ?? [],
            Now,
            videoFileId);
}
