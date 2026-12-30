using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// El envío a Jira sin duplicar, con un Jira falso, un motor de IA en memoria y el reloj controlado: cada paso (reserva,
/// clasificación, efecto y confirmación) con un servicio nuevo, como los scopes del worker, sobre los mismos pedidos. La
/// clasificación (fase 5) decide antes del alta: sin IA, cupo, a tiempo, vencida, propuesta inválida y el rechazo de Jira.
/// </summary>
public sealed class HelpdeskDispatchServiceTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 4, 5, 6];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_creates_a_ticket_records_its_key_at_once_and_ends_received_with_its_screenshots_uploaded_once()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync(Png, Jpeg);

        Assert.Equal([request.Id], await fixture.Service().ListDueIdsAsync(Ct));
        var outcome = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, outcome);
        Assert.Equal((HelpdeskRequestState.Received, "SOP-1", 1), (request.State, request.TicketKey, request.TicketNumber));
        Assert.Null(request.NextAttemptAtUtc);
        // The reservation; without the assistant, «sin clasificar» in its own boundary; then the key in its own boundary before the
        // screenshots, and the confirmation.
        Assert.Equal(["commit", "reserve", "availability", "commit", "create", "commit", "list", "attach", "attach", "commit"], fixture.Events);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.NoAssistant), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        var ticket = Assert.Single(fixture.Jira.Tickets);
        var files = request.Attachments.OrderBy(attachment => attachment.Position).Select(attachment => attachment.StoredFileId).ToArray();
        Assert.Equal([$"captura-1-{files[0]:D}.png", $"captura-2-{files[1]:D}.jpg"], ticket.Attachments);
        Assert.Equal([Png, Jpeg], ticket.Contents);
        Assert.Equal(["cliente-pruebas", $"pedido-{request.Id:D}"], ticket.Draft.Labels);
        Assert.Equal((HelpdeskRequestType.Problem, "No guarda el formulario", "Al apretar Guardar no pasa nada."),
            (ticket.Draft.Type, ticket.Draft.Title, ticket.Draft.Description));
        Assert.Equal(new HelpdeskTicketHeader("Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", "abc1234", null), ticket.Draft.Header);

        Assert.Empty(await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));
        Assert.Equal((1, 2), (fixture.Jira.CreateCalls, fixture.Jira.AttachCalls));
    }

    [Fact]
    public async Task A_system_request_goes_without_the_assistant_and_its_ticket_also_carries_the_system_label()
    {
        var fixture = new Fixture(classifies: true);
        var request = fixture.AddSystemRequest();

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        var ticket = Assert.Single(fixture.Jira.Tickets);
        Assert.Equal(["cliente-pruebas", $"pedido-{request.Id:D}", "origen-sistema"], ticket.Draft.Labels);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.NoRequester), ticket.Draft.Classification);
        Assert.Equal(HelpdeskRequestState.Received, request.State);
    }

    [Fact]
    public async Task The_reservation_saves_on_any_result_and_each_one_has_a_new_owner()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();

        var first = await fixture.Service().ReserveAsync(request.Id, Ct);
        Assert.Equal(CommitPolicy.OnAnyResult, fixture.UnitOfWork.LastPolicy);
        Assert.NotNull(first);
        Assert.Equal(first.Owner, request.LeaseOwner);
        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime + HelpdeskDispatchService.LeaseDuration, request.LeaseExpiresAtUtc);

        await fixture.Service().CompleteAsync(first, new HelpdeskSendResponse(HelpdeskDispatchOutcome.Failed), Ct);
        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await fixture.Service().ReserveAsync(request.Id, Ct);

        Assert.NotNull(second);
        Assert.NotEqual(first.Owner, second.Owner);
    }

    [Fact]
    public async Task A_lost_response_is_searched_after_the_wait_and_its_key_saved_without_creating_another_ticket()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();
        fixture.Jira.CreateScript.Enqueue(FakeJira.LoseResponse);

        var first = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, first);
        Assert.Equal((HelpdeskRequestState.Sending, 1, true, null), (request.State, request.Attempts, request.LastAttemptUncertain, request.TicketKey));
        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime + HelpdeskRequest.SearchDelay, request.NextAttemptAtUtc);
        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));

        fixture.Time.Advance(HelpdeskRequest.SearchDelay);
        var second = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, second);
        Assert.Equal((HelpdeskRequestState.Received, "SOP-1", false), (request.State, request.TicketKey, request.LastAttemptUncertain));
        Assert.Equal((1, 1), (fixture.Jira.CreateCalls, fixture.Jira.FindCalls));
        Assert.Single(fixture.Jira.Tickets);
    }

    [Fact]
    public async Task An_empty_search_after_the_wait_creates_the_ticket()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();
        fixture.Jira.CreateScript.Enqueue(FakeJira.Unreachable);

        await fixture.CycleAsync(request.Id);
        fixture.Time.Advance(HelpdeskRequest.SearchDelay);
        var outcome = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, outcome);
        Assert.Equal((2, 1), (fixture.Jira.CreateCalls, fixture.Jira.FindCalls));
        Assert.Single(fixture.Jira.Tickets);
        Assert.Equal(HelpdeskRequestState.Received, request.State);
    }

    [Fact]
    public async Task An_uncertain_search_creates_nothing_and_waits_for_the_next_search()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();
        fixture.Jira.CreateScript.Enqueue(FakeJira.LoseResponse);
        await fixture.CycleAsync(request.Id);
        fixture.Time.Advance(HelpdeskRequest.SearchDelay);
        fixture.Jira.SearchUncertain = true;

        var outcome = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, outcome);
        Assert.Equal((1, 1, 2, true), (fixture.Jira.CreateCalls, fixture.Jira.FindCalls, request.Attempts, request.LastAttemptUncertain));
    }

    [Fact]
    public async Task A_screenshot_already_in_the_ticket_is_not_uploaded_again_and_a_failed_upload_keeps_the_key()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync(Png, Jpeg);
        fixture.Jira.AttachScript.Enqueue(null);
        fixture.Jira.AttachScript.Enqueue(new HelpdeskTicketAttachResult.Uncertain());

        var first = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Failed, first);
        Assert.Equal((HelpdeskRequestState.Sending, "SOP-1", 1, false), (request.State, request.TicketKey, request.Attempts, request.LastAttemptUncertain));

        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, second);
        Assert.Equal(HelpdeskRequestState.Received, request.State);
        var ticket = Assert.Single(fixture.Jira.Tickets);
        Assert.Equal(2, ticket.Attachments.Count);
        Assert.Equal((1, 3), (fixture.Jira.CreateCalls, fixture.Jira.AttachCalls));
    }

    [Fact]
    public async Task A_request_held_by_another_owner_is_not_taken_and_an_expired_reservation_is_searched_without_another_ticket()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();

        // The first host reserves and creates the ticket, then goes down before saving its key.
        var crashed = await fixture.Service().ReserveAsync(request.Id, Ct);
        Assert.NotNull(crashed);
        await fixture.Jira.CreateAsync(crashed.Draft, Ct);

        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));
        Assert.Equal(crashed.Owner, request.LeaseOwner);

        fixture.Time.Advance(HelpdeskDispatchService.LeaseDuration);
        Assert.Equal([request.Id], await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));
        Assert.Equal(CommitPolicy.OnAnyResult, fixture.UnitOfWork.LastPolicy);
        Assert.Equal((1, true, null), (request.Attempts, request.LastAttemptUncertain, request.LeaseOwner));

        // Its late confirmation no longer counts.
        var late = await fixture.Service().CompleteAsync(crashed, new HelpdeskSendResponse(HelpdeskDispatchOutcome.Delivered), Ct);
        Assert.Equal(HelpdeskRequestErrors.Reserved, late.Error);
        Assert.Equal(HelpdeskRequestState.Sending, request.State);

        fixture.Time.Advance(HelpdeskRequest.SearchDelay);
        var outcome = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, outcome);
        Assert.Equal((HelpdeskRequestState.Received, "SOP-1"), (request.State, request.TicketKey));
        Assert.Equal((1, 1), (fixture.Jira.CreateCalls, fixture.Jira.FindCalls));
    }

    [Fact]
    public async Task Repeated_rejections_fail_from_the_fifth_attempt_with_the_next_one_scheduled_and_end_received_when_jira_is_back()
    {
        var fixture = new Fixture();
        var request = await fixture.AddRequestAsync();
        fixture.Jira.RejectCreates = 400;

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            fixture.Time.SetUtcNow(request.NextAttemptAtUtc!.Value);
            Assert.Equal(HelpdeskDispatchOutcome.Failed, await fixture.CycleAsync(request.Id));
            Assert.Equal(attempt < 5 ? HelpdeskRequestState.Sending : HelpdeskRequestState.Failed, request.State);
            Assert.False(request.LastAttemptUncertain);
        }

        Assert.Equal(fixture.Time.GetUtcNow().UtcDateTime + TimeSpan.FromMinutes(16), request.NextAttemptAtUtc);
        Assert.Empty(fixture.Jira.Tickets);

        fixture.Jira.RejectCreates = null;
        fixture.Time.SetUtcNow(request.NextAttemptAtUtc!.Value);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        Assert.Equal((HelpdeskRequestState.Received, "SOP-1"), (request.State, request.TicketKey));
        Assert.Equal(0, fixture.Jira.FindCalls);
    }

    [Fact]
    public async Task With_the_connection_off_nothing_is_due_or_reserved()
    {
        var fixture = new Fixture(enabled: false);
        var request = await fixture.AddRequestAsync();

        Assert.Empty(await fixture.Service().ListDueIdsAsync(Ct));
        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));
        Assert.Null(request.LeaseOwner);
    }

    [Fact]
    public async Task A_video_uploads_after_the_screenshots_with_a_ten_minute_timeout_a_thirty_minute_lease_and_is_not_uploaded_twice_when_413_kept_it()
    {
        byte[] mov = [0x00, 0x00, 0x00, 0x14, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'q', (byte)'t', (byte)' ', (byte)' ', 9, 8, 7];
        var fixture = new Fixture();
        var request = await fixture.AddRequestWithVideoAsync(mov, "video/quicktime", Png, Jpeg);
        fixture.Jira.KeepAttachmentThenReturn413Prefix = "video-";

        Assert.Equal(TimeSpan.FromMinutes(30), HelpdeskDispatchService.LeaseDuration);

        var first = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Failed, first);
        Assert.Equal((HelpdeskRequestState.Sending, "SOP-1", 1), (request.State, request.TicketKey, request.Attempts));
        var ticket = Assert.Single(fixture.Jira.Tickets);
        var files = request.Attachments.OrderBy(attachment => attachment.Position).Select(attachment => attachment.StoredFileId).ToArray();
        Assert.Equal(
            [$"captura-1-{files[0]:D}.png", $"captura-2-{files[1]:D}.jpg", $"video-{request.VideoFileId:D}.mov"],
            ticket.Attachments);
        Assert.Equal([null, null, TimeSpan.FromMinutes(10)], fixture.Jira.AttachTimeouts);

        fixture.Time.Advance(HelpdeskRequest.FirstRetryDelay);
        var second = await fixture.CycleAsync(request.Id);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, second);
        Assert.Equal(HelpdeskRequestState.Received, request.State);
        Assert.Equal(3, fixture.Jira.AttachCalls);
        Assert.Equal([Png, Jpeg, mov], ticket.Contents);
    }

    [Fact]
    public async Task Without_the_assistant_the_ticket_goes_out_at_once_unclassified_without_reading_the_options()
    {
        var fixture = new Fixture();
        fixture.Assistant.Availability = "notConfigured";
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.NoAssistant);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.NoAssistant), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        Assert.Equal((0, 0, 0), (fixture.Jira.OptionsCalls, fixture.Assistant.Submitted.Count, request.Attempts));
    }

    [Fact]
    public async Task A_proposal_in_time_creates_the_ticket_with_its_component_and_priority_after_waits_that_count_no_attempt()
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();

        // «Pedida» is saved before the engine is asked, and the reservation is released without counting an attempt.
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        var submitted = Assert.Single(fixture.Assistant.Submitted);
        Assert.Equal((HelpdeskClassificationState.Requested, (Guid?)submitted.RequestId), (request.ClassificationState, request.ClassificationOperationId));
        Assert.Equal((HelpdeskClassificationRequestPolicy.ChannelId, (Guid?)request.Id, request.RequesterUserId),
            (submitted.Context.ChannelId, submitted.Context.ChannelConversationId, submitted.Context.ActorUserId));
        Assert.Equal((0, (Guid?)null, (DateTime?)(fixture.Now + HelpdeskRequest.ClassificationRecheckDelay)),
            (request.Attempts, request.LeaseOwner, request.NextAttemptAtUtc));
        Assert.Empty(fixture.Jira.Tickets);
        Assert.Null(await fixture.Service().ReserveAsync(request.Id, Ct));

        // Still running a few seconds later: it is looked at with the context it was asked with, and waits again.
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        Assert.Equal((submitted.Context.ChannelId, submitted.Context.ChannelConversationId),
            (Assert.Single(fixture.Assistant.ReadContexts).ChannelId, fixture.Assistant.ReadContexts[0].ChannelConversationId));

        fixture.Assistant.Complete(submitted.RequestId, "completed", "10001", "3", "Falla al guardar un formulario.");
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Classified, 0), (request.State, request.ClassificationState, request.Attempts));
        Assert.Equal(
            new HelpdeskTicketClassification.Classified(new("10001", "Formularios"), new("3", "Medium"), "Falla al guardar un formulario."),
            Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        Assert.Equal((1, 1, 1), (fixture.Jira.OptionsCalls, fixture.Assistant.Submitted.Count, fixture.Jira.CreateCalls));
        Assert.Empty(fixture.Assistant.Canceled);
    }

    [Theory]
    [InlineData(HelpdeskRequestType.Problem)]
    [InlineData(HelpdeskRequestType.Improvement)]
    public async Task The_options_are_those_of_the_type_of_the_request_whose_ticket_they_go_in(HelpdeskRequestType type)
    {
        var fixture = new Fixture(classifies: true) { RequestType = type };
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));

        Assert.Equal([type], fixture.Jira.OptionsTypes);
    }

    [Fact]
    public async Task A_submission_the_engine_refuses_for_its_quota_sends_the_ticket_unclassified_at_once()
    {
        var fixture = new Fixture(classifies: true);
        fixture.Assistant.SubmitFailure = Error.TooManyRequests("Ai.Assistant.QuotaExceeded", "The acceptance quota is exhausted.");
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.AssistantFailed);
        Assert.Equal(Assert.Single(fixture.Assistant.Submitted).RequestId, request.ClassificationOperationId);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.AssistantFailed), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Past_the_minute_an_operation_still_running_or_not_found_is_read_then_canceled_without_asking_again_and_the_ticket_goes_out_unclassified(
        bool notFound)
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        var operation = Assert.Single(fixture.Assistant.Submitted);

        fixture.Time.Advance(HelpdeskClassificationRequestPolicy.Wait - HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        if (notFound) fixture.Assistant.Lost.Add(operation.RequestId);
        fixture.Events.Clear();
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        // It is read first: a proposal that came in time would classify it. Running or not found, it is canceled and not asked again.
        Assert.Equal(["get", "cancel"], fixture.Events.Where(item => item is "get" or "cancel" or "submit"));
        Assert.Equal([operation.RequestId], fixture.Assistant.Canceled);
        Assert.Single(fixture.Assistant.Submitted);
        Assert.Equal(2, fixture.Assistant.ReadContexts.Count);
        AssertUnclassified(request, HelpdeskUnclassifiedReason.TimedOut);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.TimedOut), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
    }

    [Fact]
    public async Task A_proposal_that_came_in_time_classifies_the_ticket_even_when_the_worker_looks_after_the_minute()
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        var operation = Assert.Single(fixture.Assistant.Submitted);

        // Done in five seconds, but another request uploads a long video, or the host restarts, and the worker looks minutes later.
        fixture.Time.Advance(TimeSpan.FromSeconds(5));
        fixture.Assistant.Complete(operation.RequestId, "completed", "10001", "3", "Falla al guardar un formulario.");
        fixture.Time.Advance(HelpdeskClassificationRequestPolicy.Wait + TimeSpan.FromMinutes(3));
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        Assert.Equal(
            new HelpdeskTicketClassification.Classified(new("10001", "Formularios"), new("3", "Medium"), "Falla al guardar un formulario."),
            Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        Assert.Equal((HelpdeskClassificationState.Classified, 0, 1), (request.ClassificationState, request.Attempts, fixture.Assistant.Submitted.Count));
        Assert.Empty(fixture.Assistant.Canceled);
    }

    [Fact]
    public async Task Options_jira_refuses_for_good_send_the_ticket_unclassified_at_once_without_counting_an_attempt()
    {
        var fixture = new Fixture(classifies: true);
        fixture.Jira.Options = new HelpdeskClassificationOptionsResult.Refused(403);
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.OptionsUnavailable);
        Assert.Equal((HelpdeskRequestState.Received, 0, 0), (request.State, request.Attempts, fixture.Assistant.Submitted.Count));
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.OptionsUnavailable),
            Assert.Single(fixture.Jira.Tickets).Draft.Classification);
    }

    [Fact]
    public async Task Options_that_alone_do_not_fit_what_the_assistant_reads_send_the_ticket_unclassified_and_log_their_sizes_without_their_content()
    {
        var fixture = new Fixture(classifies: true);
        var components = Enumerable.Range(1, 20).Select(index => new HelpdeskClassificationOption(
            (10000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture), $"Componente {index}", new string('d', 199) + ".")).ToArray();
        fixture.Jira.Options = new HelpdeskClassificationOptionsResult.Listed(new(components, JiraOptions.Priorities));
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.OptionsTooLong);
        Assert.Equal((0, 0), (fixture.Assistant.Submitted.Count, request.Attempts));
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.OptionsTooLong),
            Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        var warning = Assert.Single(fixture.ClassificationLog.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Equal(("20", "2", "4000"), (warning.GetStructuredStateValue("Components"), warning.GetStructuredStateValue("Priorities"),
            warning.GetStructuredStateValue("MaxCharacters")));
        Assert.True(int.Parse(warning.GetStructuredStateValue("Characters")!, System.Globalization.CultureInfo.InvariantCulture)
            > HelpdeskClassificationRequestPolicy.MaxTextLength);
        Assert.All(warning.StructuredState!.Select(pair => pair.Value).Append(warning.Message), text =>
        {
            Assert.DoesNotContain("Componente", text ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain("ddd", text ?? "", StringComparison.Ordinal);
            Assert.DoesNotContain("No guarda el formulario", text ?? "", StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("completed", "99999")]
    [InlineData("failed", null)]
    [InlineData("expired", null)]
    [InlineData("canceled", null)]
    [InlineData("uncertain", null)]
    public async Task An_invalid_proposal_or_an_operation_that_ends_without_one_sends_the_ticket_unclassified(string state, string? componentId)
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));

        fixture.Assistant.Complete(Assert.Single(fixture.Assistant.Submitted).RequestId, state, componentId, null, "No encaja en ninguno.");
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.AssistantFailed);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.AssistantFailed), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
    }

    [Fact]
    public async Task Options_unavailable_for_now_count_a_failed_attempt_and_without_any_the_ticket_goes_out_unclassified()
    {
        var fixture = new Fixture(classifies: true);
        fixture.Jira.Options = new HelpdeskClassificationOptionsResult.Unavailable();
        var request = await fixture.AddRequestAsync();

        Assert.Equal(HelpdeskDispatchOutcome.Failed, await fixture.CycleAsync(request.Id));
        Assert.Equal((1, HelpdeskClassificationState.Undecided), (request.Attempts, request.ClassificationState));
        Assert.Empty(fixture.Jira.Tickets);

        fixture.Jira.Options = new HelpdeskClassificationOptionsResult.Listed(new([], []));
        fixture.Time.SetUtcNow(request.NextAttemptAtUtc!.Value);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        AssertUnclassified(request, HelpdeskUnclassifiedReason.NoOptions);
        Assert.Empty(fixture.Assistant.Submitted);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.NoOptions), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
    }

    [Fact]
    public async Task An_operation_the_engine_does_not_find_is_asked_again_with_the_same_request()
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        var first = Assert.Single(fixture.Assistant.Submitted);

        fixture.Assistant.Lost.Add(first.RequestId);
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));

        Assert.Equal(2, fixture.Assistant.Submitted.Count);
        var again = fixture.Assistant.Submitted[1];
        Assert.Equal((first.RequestId, first.Text, first.OccurredAtUtc, first.ContentExpiresAtUtc),
            (again.RequestId, again.Text, again.OccurredAtUtc, again.ContentExpiresAtUtc));
        Assert.Equal((HelpdeskClassificationState.Requested, 0), (request.ClassificationState, request.Attempts));
    }

    [Fact]
    public async Task When_jira_rejects_the_fields_the_ticket_is_created_again_at_once_without_them_and_only_once()
    {
        var fixture = new Fixture(classifies: true);
        fixture.Jira.RejectClassification = true;
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        fixture.Assistant.Complete(Assert.Single(fixture.Assistant.Submitted).RequestId, "completed", "10002", "1", "No puede entrar nadie.");
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);

        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        Assert.Equal(2, fixture.Jira.CreateCalls);
        Assert.Equal(new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.JiraRejected), Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        AssertUnclassified(request, HelpdeskUnclassifiedReason.JiraRejected);
        Assert.Equal(HelpdeskRequestState.Received, request.State);
    }

    [Fact]
    public async Task After_an_uncertain_create_the_retry_uses_the_saved_classification_without_asking_the_assistant_again()
    {
        var fixture = new Fixture(classifies: true);
        var request = await fixture.AddRequestAsync();
        Assert.Equal(HelpdeskDispatchOutcome.Waiting, await fixture.CycleAsync(request.Id));
        fixture.Assistant.Complete(Assert.Single(fixture.Assistant.Submitted).RequestId, "completed", null, "3", "Molesta, pero hay otra forma.");
        fixture.Time.Advance(HelpdeskRequest.ClassificationRecheckDelay);
        fixture.Jira.CreateScript.Enqueue(FakeJira.LoseResponse);

        Assert.Equal(HelpdeskDispatchOutcome.Uncertain, await fixture.CycleAsync(request.Id));
        fixture.Time.Advance(HelpdeskRequest.SearchDelay);
        Assert.Equal(HelpdeskDispatchOutcome.Delivered, await fixture.CycleAsync(request.Id));

        Assert.Equal((1, 1, 1, 1), (fixture.Jira.CreateCalls, fixture.Jira.FindCalls, fixture.Assistant.Submitted.Count, fixture.Assistant.AvailabilityCalls));
        Assert.Equal(new HelpdeskTicketClassification.Classified(null, new("3", "Medium"), "Molesta, pero hay otra forma."),
            Assert.Single(fixture.Jira.Tickets).Draft.Classification);
        Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Classified), (request.State, request.ClassificationState));
    }

    private static readonly HelpdeskClassificationOptions JiraOptions = new(
        [new("10001", "Formularios", "Cargar y guardar formularios."), new("10002", "Usuarios", "Cuentas, roles e ingreso.")],
        [new("1", "Highest", "Nadie puede trabajar."), new("3", "Medium", "Molesta, pero hay otra forma de hacerlo.")]);

    private static void AssertUnclassified(HelpdeskRequest request, HelpdeskUnclassifiedReason reason) =>
        Assert.Equal((HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)reason), (request.ClassificationState, request.UnclassifiedReason));

    private sealed class Fixture
    {
        private readonly bool enabled;

        public Fixture(bool enabled = true, bool classifies = false)
        {
            this.enabled = enabled;
            UnitOfWork = new FakeUnitOfWork(Events);
            Jira = new FakeJira(Events);
            Requests = new FakeRequests();
            Assistant = new FakeAssistant(Events, Time) { Availability = classifies ? "available" : "notInstalled" };
            if (classifies) Jira.Options = new HelpdeskClassificationOptionsResult.Listed(JiraOptions);
        }

        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        public DateTime Now => Time.GetUtcNow().UtcDateTime;
        public MemoryPrivateFileStore Files { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; }
        public FakeJira Jira { get; }
        public FakeRequests Requests { get; }
        public FakeAssistant Assistant { get; }
        public FakeLogger<HelpdeskClassificationService> ClassificationLog { get; } = new();

        /// <summary>El tipo de los pedidos que suma (un problema, si no se dice).</summary>
        public HelpdeskRequestType RequestType { get; init; } = HelpdeskRequestType.Problem;

        public Task<HelpdeskRequest> AddRequestAsync(params byte[][] captures) =>
            AddRequestWithVideoAsync(null, null, captures);

        public async Task<HelpdeskRequest> AddRequestWithVideoAsync(byte[]? video, string? videoContentType, params byte[][] captures)
        {
            var fileIds = captures.Select(_ => Guid.CreateVersion7()).ToArray();
            var videoId = video is null ? (Guid?)null : Guid.CreateVersion7();
            var request = HelpdeskRequest.Create(RequestType, "No guarda el formulario", "Al apretar Guardar no pasa nada.",
                Guid.CreateVersion7(), "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", fileIds,
                Time.GetUtcNow().UtcDateTime, videoId).Value;
            for (var position = 0; position < captures.Length; position++)
            {
                var contentType = HelpdeskRequest.AttachmentContentTypeOf(captures[position])!;
                var key = $"helpdesk/{fileIds[position]:N}";
                await using (var stream = new MemoryStream(captures[position])) await Files.WriteOnceAsync(key, stream, contentType, Ct);
                Requests.Files.Add(new HelpdeskAttachmentFileRow(position, fileIds[position], key, contentType));
            }

            if (video is not null && videoId is { } vId && videoContentType is not null)
            {
                var videoKey = HelpdeskRequest.VideoKeyFor(request.RequesterUserId!.Value, vId);
                await using (var stream = new MemoryStream(video)) await Files.WriteOnceAsync(videoKey, stream, videoContentType, Ct);
                Requests.Videos[request.Id] = new HelpdeskVideoFileRow(vId, videoKey, videoContentType);
            }

            Requests.Saved.Add(request);
            return request;
        }

        // A «Sistema» request (fase 6): without a person, already decided without classification.
        public HelpdeskRequest AddSystemRequest()
        {
            var request = HelpdeskRequest.CreateSystem(new string('a', HelpdeskRequest.MaxFailureFingerprintLength), "api/forms/{id:guid}",
                "System.InvalidOperationException", null, "abc1234", Time.GetUtcNow().UtcDateTime).Value;
            Requests.Saved.Add(request);
            return request;
        }

        // Each step with a new service, as the worker does with a new scope.
        public HelpdeskDispatchService Service() => new(Requests, Requests, Jira, Files,
            Options.Create(enabled
                ? new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = "https://soporte.example.atlassian.net" }, CustomerLabel = "cliente-pruebas" }
                : new HelpdeskOptions()),
            UnitOfWork, Time, NullLogger<HelpdeskDispatchService>.Instance);

        public HelpdeskClassificationService Classification() => new(new HelpdeskClassificationSteps(Requests, UnitOfWork, Time), Assistant, Jira,
            Time, ClassificationLog);

        // As the worker: a request whose classification Jira rejected is dispatched again at once, without it.
        public async Task<HelpdeskDispatchOutcome?> CycleAsync(Guid requestId)
        {
            var outcome = await CycleOnceAsync(requestId);
            return outcome == HelpdeskDispatchOutcome.ClassificationRejected ? await CycleOnceAsync(requestId) : outcome;
        }

        // The reservation, the classification, the effect and the confirmation, each with a new service, as the worker with its scopes.
        private async Task<HelpdeskDispatchOutcome?> CycleOnceAsync(Guid requestId)
        {
            var work = await Service().ReserveAsync(requestId, Ct);
            if (work is null) return null;
            Events.Add("reserve");
            var classified = await Classification().ClassifyAsync(work, Ct);
            var sent = classified.Ended is { } ended ? new HelpdeskSendResponse(ended) : await Service().SendAsync(classified.Work, Ct);
            var completed = await Service().CompleteAsync(work, sent, Ct);
            Assert.True(completed.IsSuccess);
            return sent.Outcome;
        }
    }

    private sealed class FakeRequests : IHelpdeskRequestRepository, IHelpdeskRequestReader
    {
        public List<HelpdeskRequest> Saved { get; } = [];
        public List<HelpdeskAttachmentFileRow> Files { get; } = [];
        public Dictionary<Guid, HelpdeskVideoFileRow> Videos { get; } = [];

        public void Add(HelpdeskRequest request) => Saved.Add(request);

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Saved.SingleOrDefault(request => request.Id == requestId));

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) =>
            GetAsync(requestId, cancellationToken);

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not apply queries.");

        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not delete requests.");

        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not delete requests.");

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not read the response.");

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not list pages.");

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>([.. Saved
                .Where(request => request.State != HelpdeskRequestState.Received
                    && (request.LeaseOwner is null ? request.NextAttemptAtUtc <= nowUtc : request.LeaseExpiresAtUtc <= nowUtc))
                .OrderBy(request => request.NextAttemptAtUtc).Take(limit).Select(request => request.Id)]);

        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The doubles do not list replies.");

        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Saved.Any(request => request.State == HelpdeskRequestState.Failed));

        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not read the detail.");

        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not read the detail.");

        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HelpdeskAttachmentFileRow>>([.. Saved.Single(request => request.Id == requestId).Attachments
                .OrderBy(attachment => attachment.Position)
                .Select(attachment => Files.Single(file => file.StoredFileId == attachment.StoredFileId))]);

        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Videos.GetValueOrDefault(requestId));

        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch does not apply queries.");

        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// Jira en memoria: crea tickets con su clave (SOP-1, SOP-2…), los busca por etiqueta y guarda los adjuntos. Los guiones
    /// pierden la respuesta de un alta, la cortan antes de llegar o rechazan las altas y las subidas.
    /// </summary>
    internal sealed class FakeJira(List<string> events) : IHelpdeskTicketClient
    {
        public const string LoseResponse = "lose";
        public const string Unreachable = "unreachable";

        public List<Ticket> Tickets { get; } = [];
        public Queue<string> CreateScript { get; } = new();
        public Queue<HelpdeskTicketAttachResult?> AttachScript { get; } = new();
        public List<TimeSpan?> AttachTimeouts { get; } = [];
        public string? KeepAttachmentThenReturn413Prefix { get; set; }
        public int? RejectCreates { get; set; }
        public bool SearchUncertain { get; set; }
        public int CreateCalls { get; private set; }
        public int FindCalls { get; private set; }
        public int AttachCalls { get; private set; }

        /// <summary>Los componentes y las prioridades del proyecto, o que no se pudieron leer.</summary>
        public HelpdeskClassificationOptionsResult Options { get; set; } = new HelpdeskClassificationOptionsResult.Unavailable();

        /// <summary>La pantalla de alta no tiene los campos: un alta con la clasificación de la IA se rechaza sin crear nada.</summary>
        public bool RejectClassification { get; set; }
        public int OptionsCalls => OptionsTypes.Count;

        /// <summary>El tipo del pedido de cada lectura de las opciones, en orden.</summary>
        public List<HelpdeskRequestType> OptionsTypes { get; } = [];

        public Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken)
        {
            CreateCalls++;
            events.Add("create");
            if (RejectClassification && draft.Classification is HelpdeskTicketClassification.Classified)
            {
                return Task.FromResult<HelpdeskTicketCreateResult>(new HelpdeskTicketCreateResult.ClassificationRejected());
            }

            if (RejectCreates is { } status) return Task.FromResult<HelpdeskTicketCreateResult>(new HelpdeskTicketCreateResult.Rejected(status));
            var script = CreateScript.Count > 0 ? CreateScript.Dequeue() : null;
            if (script == Unreachable) return Task.FromResult<HelpdeskTicketCreateResult>(new HelpdeskTicketCreateResult.Uncertain());
            var ticket = new Ticket($"SOP-{Tickets.Count + 1}", draft);
            Tickets.Add(ticket);
            return Task.FromResult<HelpdeskTicketCreateResult>(script == LoseResponse
                ? new HelpdeskTicketCreateResult.Uncertain()
                : new HelpdeskTicketCreateResult.Created(ticket.Key));
        }

        public Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken)
        {
            FindCalls++;
            events.Add("find");
            if (SearchUncertain) return Task.FromResult<HelpdeskTicketFindResult>(new HelpdeskTicketFindResult.Uncertain());
            var found = Tickets.FirstOrDefault(ticket => ticket.Draft.Labels.Contains(label));
            return Task.FromResult<HelpdeskTicketFindResult>(found is null
                ? new HelpdeskTicketFindResult.NotFound()
                : new HelpdeskTicketFindResult.Found(found.Key));
        }

        public Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken)
        {
            events.Add("list");
            return Task.FromResult<HelpdeskTicketAttachmentsResult>(
                new HelpdeskTicketAttachmentsResult.Listed([.. Tickets.Single(ticket => ticket.Key == key).Attachments]));
        }

        public async Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
            CancellationToken cancellationToken, TimeSpan? timeout = null)
        {
            AttachCalls++;
            AttachTimeouts.Add(timeout);
            events.Add("attach");
            if ((AttachScript.Count > 0 ? AttachScript.Dequeue() : null) is { } scripted) return scripted;
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var ticket = Tickets.Single(candidate => candidate.Key == key);
            ticket.Attachments.Add(fileName);
            ticket.Contents.Add(buffer.ToArray());
            if (KeepAttachmentThenReturn413Prefix is { } prefix && fileName.StartsWith(prefix, StringComparison.Ordinal))
            {
                KeepAttachmentThenReturn413Prefix = null;
                return new HelpdeskTicketAttachResult.Rejected(413);
            }

            return new HelpdeskTicketAttachResult.Attached();
        }

        public Task<HelpdeskTicketChangesResult> ListChangedAsync(string label, int? changedWithinMinutes, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch of requests does not query the changes.");

        public Task<HelpdeskClassificationOptionsResult> ListClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken)
        {
            OptionsTypes.Add(type);
            events.Add("options");
            return Task.FromResult(Options);
        }

        public Task<HelpdeskCustomerCommentsResult> ListCustomerCommentsAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch of requests does not read comments.");

        public Task<HelpdeskTicketReopenResult> ReopenAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<HelpdeskTicketPresenceResult> CheckTicketAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch of requests does not check ticket presence.");

        public Task<HelpdeskCommentFindResult> FindCommentAsync(string key, string marker, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch of requests does not read comments.");

        public Task<HelpdeskCommentCreateResult> CommentAsync(string key, HelpdeskCommentDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The dispatch of requests does not comment.");

        internal sealed record Ticket(string Key, HelpdeskTicketDraft Draft)
        {
            public List<string> Attachments { get; } = [];
            public List<byte[]> Contents { get; } = [];
        }
    }

    /// <summary>
    /// El motor de IA en memoria: dice si está disponible, acepta el pedido o lo rechaza, lo deja en curso hasta que el test lo
    /// termina, puede no encontrarlo (hasta que se lo vuelve a pedir, como reconoce un pedido repetido) y anota lo que se cancela.
    /// Como el motor, pasado el vencimiento del contenido ya no da lo que propuso.
    /// </summary>
    private sealed class FakeAssistant(List<string> events, TimeProvider time) : IAssistantOperations
    {
        private readonly Dictionary<Guid, AssistantOperationResponse> finished = [];

        public string Availability { get; set; } = "notInstalled";
        public Error? SubmitFailure { get; set; }
        public int AvailabilityCalls { get; private set; }
        public List<AssistantOperationRequest> Submitted { get; } = [];
        public List<AssistantChannelContext> ReadContexts { get; } = [];
        public List<Guid> Canceled { get; } = [];
        public HashSet<Guid> Lost { get; } = [];

        public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken)
        {
            AvailabilityCalls++;
            events.Add("availability");
            return Task.FromResult(new AssistantAvailabilityResponse(Availability));
        }

        public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken)
        {
            events.Add("submit");
            Submitted.Add(request);
            if (SubmitFailure is { } failure) return Task.FromResult(Result.Failure<AssistantOperationAcceptedResponse>(failure));
            Lost.Remove(request.RequestId);
            return Task.FromResult(Result.Success(new AssistantOperationAcceptedResponse(request.RequestId, "pending")));
        }

        public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken)
        {
            events.Add("cancel");
            Canceled.Add(requestId);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken)
        {
            events.Add("get");
            ReadContexts.Add(context);
            if (Lost.Contains(requestId) || Submitted.All(request => request.RequestId != requestId))
            {
                return Task.FromResult(Result.Failure<AssistantOperationResponse>(Error.NotFound("Ai.Assistant.NotFound", "The assistant resource was not found.")));
            }

            var operation = finished.GetValueOrDefault(requestId) ?? new AssistantOperationResponse(requestId, "running", null, null, null);
            var expired = time.GetUtcNow().UtcDateTime >= Submitted.First(request => request.RequestId == requestId).ContentExpiresAtUtc;
            return Task.FromResult(Result.Success(expired ? operation with { Proposal = null, Proposals = [] } : operation));
        }

        /// <summary>Termina la operación en <paramref name="state"/>; completa, con la propuesta de <c>helpdesk.classify@1</c>.</summary>
        public void Complete(Guid requestId, string state, string? componentId, string? priorityId, string reason)
        {
            var proposal = state == "completed"
                ? new AssistantObservedProposal(Guid.CreateVersion7(), Guid.CreateVersion7(), HelpdeskClassificationAssistantCapabilitySource.Reference,
                    new HelpdeskClassificationProposalPayload(Choice(componentId), Choice(priorityId), reason), AssistantCapabilityRole.None)
                : null;
            finished[requestId] = new AssistantOperationResponse(requestId, state, proposal, null, proposal is null ? "provider_failed" : null)
            {
                Proposals = proposal is null ? [] : [proposal],
            };
        }

        private static HelpdeskClassificationChoice? Choice(string? id) => id is null ? null : new(id, "Elegido " + id);
    }
}
