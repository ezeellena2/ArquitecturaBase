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
    public void A_current_reservation_of_another_owner_is_rejected_and_an_expired_one_is_taken()
    {
        var request = Create().Value;
        request.Reserve(Owner, Now.AddMinutes(2), Now);

        Assert.Equal(HelpdeskRequestErrors.Reserved, request.Reserve(OtherOwner, Now.AddMinutes(3), Now.AddMinutes(1)).Error);
        Assert.Equal(Owner, request.LeaseOwner);

        Assert.True(request.Reserve(OtherOwner, Now.AddMinutes(4), Now.AddMinutes(2)).IsSuccess);
        Assert.Equal(OtherOwner, request.LeaseOwner);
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
    public void A_key_without_a_project_and_a_number_is_not_recorded(string key)
    {
        var request = Create().Value;

        Assert.Equal(HelpdeskRequestErrors.TicketKeyInvalid, request.RecordTicket(key).Error);
        Assert.Null(request.TicketKey);
        Assert.Null(request.TicketNumber);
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

        request.Reserve(Owner, Now.AddMinutes(2), Now.AddHours(1));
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

    private static Result<HelpdeskRequest> Create(
        HelpdeskRequestType type = HelpdeskRequestType.Problem,
        string title = "No guarda el formulario",
        string description = "Al tocar Guardar aparece un error.",
        IReadOnlyList<Guid>? attachments = null) =>
        HelpdeskRequest.Create(
            type,
            title,
            description,
            Requester,
            "Ana Pruebas",
            "ana@example.com",
            "Formularios",
            "/forms/123",
            "0123456789abcdef0123456789abcdef",
            "abc1234",
            attachments ?? [],
            Now);
}
