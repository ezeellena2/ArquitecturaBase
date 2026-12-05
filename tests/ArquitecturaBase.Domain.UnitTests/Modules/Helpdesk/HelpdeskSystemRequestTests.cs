using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>El pedido «Sistema» (fase 6, JT64): una falla que la app anotó como error, sin persona, que se cuenta o se reabre.</summary>
public sealed class HelpdeskSystemRequestTests
{
    private const string Fingerprint = "6f1c2b9e0a7d4c3b8e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5";
    private const string TraceId = "00-7c1e9a40d2b84f6c9e0a3b5d6f718293-1a2b3c4d5e6f7081-01";
    private static readonly DateTime Now = new(2026, 12, 2, 3, 14, 0, DateTimeKind.Utc);

    [Fact]
    public void A_failure_creates_a_problem_without_a_person_with_four_lines_and_one_occurrence()
    {
        var request = HelpdeskRequest.CreateSystem(
            Fingerprint, "EmailDispatchBackgroundService", "System.Net.Mail.SmtpException", TraceId, "2026.12.02", Now).Value;

        Assert.Equal((HelpdeskRequestOrigin.System, HelpdeskRequestType.Problem, "Falla en EmailDispatchBackgroundService: SmtpException"),
            (request.Origin, request.Type, request.Title));
        Assert.Equal(
            "Dónde: EmailDispatchBackgroundService\nFalla: System.Net.Mail.SmtpException\nCódigo: " + TraceId + "\nVersión: 2026.12.02",
            request.Description);
        Assert.Null(request.RequesterUserId);
        Assert.Equal(("", "", "", ""), (request.RequesterName, request.RequesterEmail, request.ScreenName, request.ScreenPath));
        Assert.Equal((Fingerprint, 1, TraceId, "2026.12.02"), (request.FailureFingerprint, request.FailureOccurrences, request.LastTraceId, request.AppVersion));
        Assert.Equal((HelpdeskRequestState.Sending, Now, 0), (request.State, request.NextAttemptAtUtc, request.Attempts));
        Assert.Null(request.ProposalId);
        Assert.Empty(request.Attachments);
    }

    [Fact]
    public void A_failure_has_no_one_to_classify_it_for_so_it_goes_unclassified()
    {
        var request = HelpdeskRequest.CreateSystem(Fingerprint, "api/forms/{id}", "System.InvalidOperationException", TraceId, "abc1234", Now).Value;

        Assert.Equal((HelpdeskClassificationState.Unclassified, HelpdeskUnclassifiedReason.NoRequester),
            (request.ClassificationState, request.UnclassifiedReason));
        Assert.Null(request.ClassificationOperationId);
    }

    [Fact]
    public void The_title_is_cut_to_its_length_and_stays_in_one_line()
    {
        var place = "Api " + new string('x', 200) + "\r\nsegunda línea";

        var request = HelpdeskRequest.CreateSystem(Fingerprint, place, "System.TimeoutException", TraceId, "abc1234", Now).Value;

        Assert.Equal(HelpdeskRequest.MaxTitleLength, request.Title.Length);
        Assert.StartsWith("Falla en Api xxx", request.Title, StringComparison.Ordinal);
        Assert.True(HelpdeskRequest.IsTitleText(request.Title));
        Assert.Equal(4, request.Description.Split('\n').Length);
    }

    [Theory]
    [InlineData("Npgsql.PostgresException", "PostgresException")]
    [InlineData("ArquitecturaBase.Jobs.Worker+StepFailedException", "StepFailedException")]
    [InlineData("Some.GenericException`1[[System.String, System.Private.CoreLib, Version=10.0.0.0]]", "GenericException`1")]
    [InlineData("TimeoutException", "TimeoutException")]
    public void The_title_names_the_short_type_and_the_description_the_full_one(string failureType, string shortName)
    {
        var request = HelpdeskRequest.CreateSystem(Fingerprint, "Worker", failureType, TraceId, "abc1234", Now).Value;

        Assert.Equal($"Falla en Worker: {shortName}", request.Title);
        Assert.Contains($"\nFalla: {failureType}\n", request.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_without_a_code_leaves_out_its_line()
    {
        var request = HelpdeskRequest.CreateSystem(Fingerprint, "Worker", "System.TimeoutException", null, "abc1234", Now).Value;

        Assert.Equal("Dónde: Worker\nFalla: System.TimeoutException\nVersión: abc1234", request.Description);
        Assert.Null(request.LastTraceId);
    }

    [Theory]
    [InlineData("00-7c1e9a40d2b84f6c9e0a3b5d6f718293-1a2b3c4d5e6f7081-01-and-much-more-than-sixty-four-characters")]
    [InlineData("00-7c1e\n9a40")]
    public void A_code_that_is_too_long_or_not_one_line_is_invalid(string traceId)
    {
        var result = HelpdeskRequest.CreateSystem(Fingerprint, "Worker", "System.TimeoutException", traceId, "abc1234", Now);

        Assert.Equal(HelpdeskRequestErrors.TraceIdInvalid, result.Error);
    }

    [Fact]
    public void What_the_server_puts_out_of_shape_throws()
    {
        Assert.Throws<ArgumentException>(() => HelpdeskRequest.CreateSystem(" ", "Worker", "System.TimeoutException", TraceId, "abc1234", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HelpdeskRequest.CreateSystem(new string('f', HelpdeskRequest.MaxFailureFingerprintLength + 1), "Worker", "System.TimeoutException", TraceId, "abc1234", Now));
        Assert.Throws<ArgumentException>(() => HelpdeskRequest.CreateSystem(Fingerprint, "", "System.TimeoutException", TraceId, "abc1234", Now));
        Assert.Throws<ArgumentException>(() => HelpdeskRequest.CreateSystem(Fingerprint, "Worker", " ", TraceId, "abc1234", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HelpdeskRequest.CreateSystem(Fingerprint, "Worker", "System.TimeoutException", TraceId, new string('v', HelpdeskRequest.MaxAppVersionLength + 1), Now));
    }

    [Fact]
    public void While_open_the_same_failure_is_only_counted()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.InProgress, [], Now.AddHours(1), Now.AddHours(1));

        Assert.Null(request.Recur("00-other-01", Now.AddHours(2)));
        request.RecordOccurrence();

        Assert.Equal(3, request.FailureOccurrences);
        Assert.Equal(HelpdeskTicketStatus.InProgress, request.TicketStatus);
    }

    [Fact]
    public void After_it_was_resolved_the_failure_comes_back_as_a_message_without_author_that_reopens_the_ticket()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddHours(1), Now.AddHours(1));

        var reply = request.Recur("00-again-01", Now.AddHours(2));

        Assert.NotNull(reply);
        Assert.Equal((HelpdeskReplyKind.Recurred, "Volvió a pasar. Código: 00-again-01", request.Id, "SOP-140"),
            (reply.Kind, reply.Text, reply.RequestId, reply.TicketKey));
        Assert.Null(reply.AuthorUserId);
        Assert.Equal("", reply.AuthorName);
        Assert.True(reply.ReopensTicket);
        Assert.Equal((HelpdeskReplyState.Sending, Now.AddHours(2)), (reply.State, reply.NextAttemptAtUtc));
        Assert.Equal(1, request.FailureOccurrences);
    }

    [Fact]
    public void A_failure_that_comes_back_without_a_code_says_only_that_it_happened_again()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddHours(1), Now.AddHours(1));

        Assert.Equal("Volvió a pasar.", request.Recur(null, Now.AddHours(2))?.Text);
    }

    [Fact]
    public void A_system_request_is_never_asked_whether_it_was_fixed()
    {
        var request = Received();
        request.SyncTicket(HelpdeskTicketStatus.Done, [], Now.AddHours(1), Now.AddHours(1));

        Assert.False(request.CanConfirm(Guid.CreateVersion7(), 7, Now.AddHours(2)));
        Assert.False(request.IsAwaitingConfirmation(Now.AddHours(2), 7));
        Assert.True(request.IsExpiredClosed(Now.AddDays(2), retentionDays: 1, confirmationDays: 7));
    }

    [Fact]
    public void A_request_from_a_person_is_neither_counted_nor_recurred()
    {
        var request = HelpdeskConversationTests.Received("SOP-141");

        Assert.Throws<InvalidOperationException>(request.RecordOccurrence);
        Assert.Throws<InvalidOperationException>(() => request.Recur(TraceId, Now));
        Assert.Equal((HelpdeskRequestOrigin.App, 0), (request.Origin, request.FailureOccurrences));
        Assert.Null(request.FailureFingerprint);
    }

    [Theory]
    [InlineData(HelpdeskReplyKind.Reply, false)]
    [InlineData(HelpdeskReplyKind.MeToo, false)]
    [InlineData(HelpdeskReplyKind.Fixed, false)]
    [InlineData(HelpdeskReplyKind.StillHappening, true)]
    [InlineData(HelpdeskReplyKind.Recurred, true)]
    public void Only_still_happening_and_recurred_reopen_the_ticket(HelpdeskReplyKind kind, bool reopens)
    {
        Assert.Equal(reopens, HelpdeskReply.Reopens(kind));
    }

    private static HelpdeskRequest Received()
    {
        var request = HelpdeskRequest.CreateSystem(Fingerprint, "Worker", "System.TimeoutException", TraceId, "abc1234", Now).Value;
        Assert.True(request.RecordTicket("SOP-140").IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        return request;
    }
}
