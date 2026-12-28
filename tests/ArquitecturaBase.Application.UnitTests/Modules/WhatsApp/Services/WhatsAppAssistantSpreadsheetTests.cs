using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// IA, Stage 2: the automatic assistant takes a stored spreadsheet with the request of its source (the reader pairs them): the operation
// carries it, the reference names it so a recovery makes the same request, a spreadsheet alone is only the answer a conversation waits
// for, and an interpretation in progress is replaced when its spreadsheet arrives in either order.
public sealed class WhatsAppAssistantSpreadsheetTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WhatsAppAssistantDispatchService Service(WhatsAppAssistantSuggestionFixture host, WhatsAppAssistantAutomaticPolicy? automatic = null) => new(host.Context.Policy,
        new(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation), host.Reader, host.Requests, host.Conversation, host.UnitOfWork,
        automatic ?? WhatsAppAssistantAcceptanceFixture.CreateAutomatic(host), NullLogger<WhatsAppAssistantDispatchService>.Instance);

    private static async Task<WhatsAppAssistantSuggestionFixture> HostAsync()
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync();
        host.Requests.Rows.Clear();
        host.Reader.Reference = null;
        host.Context.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        return host;
    }

    private static DateTime Now(WhatsAppAssistantSuggestionFixture host) => host.Context.Clock.GetUtcNow().UtcDateTime;

    // A message of the conversation, kept so the dispatcher can mark it processed.
    private static WhatsAppMessage Message(WhatsAppAssistantSuggestionFixture host, WhatsAppMessageKind kind, string? body)
    {
        var message = WhatsAppMessage.Inbound(host.Context.Contact.Id, "wamid." + Guid.NewGuid().ToString("N"), kind, body, null, Now(host));
        host.Messages.Messages.Add(message);
        return message;
    }

    // A spreadsheet that loads was prepared with its data rows (VC1-A, task 29).
    private static WhatsAppAssistantSpreadsheetRow Sheet(Guid messageId, DateTime expiresAtUtc, bool loads = false) => new(messageId, $"whatsapp/documents/{messageId:N}.csv",
        "clientes.csv", 27, new string('c', 64), expiresAtUtc, JsonSerializer.Serialize(new StructuredSpreadsheet("clientes.csv", StructuredSpreadsheetKind.Csv,
            "text/csv", 27, new string('c', 64), "", 3, 2, [new(1, new Dictionary<string, string> { ["A"] = "Código", ["B"] = "Texto" })])
            { DataRowCount = loads ? 2 : null }, JsonSerializerOptions.Web));

    private static WhatsAppAssistantSourceRow Source(WhatsAppMessage message, string body, WhatsAppAssistantSourceState state = WhatsAppAssistantSourceState.Ready,
        WhatsAppAssistantSpreadsheetRow? spreadsheet = null) =>
        new(message.Id, message.ContactId!.Value, body, message.OccurredAtUtc, message.OccurredAtUtc.AddDays(30))
        { WaMessageId = message.WaMessageId, Kind = message.Kind, State = state, Spreadsheet = spreadsheet };

    [Fact]
    public async Task A_spreadsheet_over_the_reading_quota_stays_unclassified_and_is_told()
    {
        var host = await HostAsync();
        var contact = host.Context.Contact;
        var message = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        var sheet = Sheet(message.Id, Now(host).AddDays(20), loads: true);
        host.Reader.Source = Source(message, "", WhatsAppAssistantSourceState.Alone, sheet);
        var documents = new WhatsAppAssistantDocumentTests.Documents(host.UnitOfWork);
        var rows = new WhatsAppAssistantFileHandoffTests.RowsChannel(host.UnitOfWork)
        {
            Registration = new(StructuredDocumentReplyKind.Quota) { DocumentId = Guid.NewGuid() }
        };
        var service = Service(host, WhatsAppAssistantAcceptanceFixture.CreateAutomaticForFiles(host, new(), documents, rows));
        var work = (await service.PrepareAsync(contact.Id, Ct)).Value!;
        Assert.True(work.ShouldSubmit);
        Assert.True(WhatsAppAssistantAccessPolicy.LoadsSpreadsheetOnly(work.Operation!.Context));
        Assert.Equal(sheet.StorageKey, work.Operation!.Attachment!.StorageKey);
        var quota = Error.TooManyRequests("Ai.Assistant.QuotaExceeded", "Fictitious quota.", new Dictionary<string, object?> { ["retryAfter"] = 60 });
        host.Assistant.ResetCalls();
        var commits = host.UnitOfWork.Commits;

        var result = await service.CompleteAsync(contact.Id, work.RequestId, quota, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        var registration = Assert.Single(rows.Registrations);
        Assert.Equal(StructuredDocumentNotRead.Quota, registration.NotRead);
        Assert.Null(registration.Proposal);
        Assert.Null(registration.FocusDefinitionId);
        Assert.Equal((message.Id.ToString("N"), host.Context.Subject.Id, sheet.StorageKey),
            (registration.SourceId, registration.SenderUserId, registration.Copy.StorageKey));
        Assert.Empty(documents.Registrations);
        Assert.Empty(documents.Sends);
        var notice = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal(WhatsAppOutgoingMessageState.Pending, notice.State);
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, notice.Kind);
        Assert.Equal("Por hoy llegué al tope de documentos que puedo leer. Lo dejé para que lo revise el equipo.", notice.Body);
        Assert.Empty(notice.QuickReplies);
        Assert.False(notice.IsAssistantHandoff);
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(work.RequestId, row.RequestId);
        Assert.Equal(work.RequestId, row.ProposalId);
        Assert.Equal(work.RequestId, notice.RequestId);
        Assert.Equal((message.Id, (Guid?)message.Id), (row.SourceMessageId, row.AttachmentMessageId));
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)notice.Id), (row.State, row.OutgoingId));
        Assert.Null(host.Conversation.Load);
        Assert.Empty(host.Sessions.Rows);
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
        Assert.Empty(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_spreadsheet_with_its_request_goes_with_the_interpretation_and_a_recovery_makes_the_same_request()
    {
        var host = await HostAsync();
        var spreadsheet = Message(host, WhatsAppMessageKind.Spreadsheet, "Armame un catálogo con esta planilla");
        var sheet = Sheet(spreadsheet.Id, Now(host).AddDays(20));
        host.Reader.Source = Source(spreadsheet, "Armame un catálogo con esta planilla", spreadsheet: sheet) with { ContentExpiresAtUtc = sheet.ExpiresAtUtc };

        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        var operation = work.Operation!;
        Assert.Equal(("Armame un catálogo con esta planilla", sheet.ExpiresAtUtc), (operation.Text, operation.ContentExpiresAtUtc));
        var attachment = operation.Attachment!;
        Assert.Equal((sheet.StorageKey, "clientes.csv", "text/csv", 27L, new string('c', 64), sheet.ExpiresAtUtc),
            (attachment.StorageKey, attachment.Name, attachment.ContentType, attachment.Size, attachment.Sha256, attachment.ExpiresAtUtc));
        Assert.Equal((3, "Código"), (attachment.Spreadsheet!.RowCount, attachment.Spreadsheet.Rows[0].Cells["A"]));
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((spreadsheet.Id, (Guid?)spreadsheet.Id), (row.SourceMessageId, row.AttachmentMessageId));

        var recovered = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        Assert.Equal((work.RequestId, operation.Text, attachment.StorageKey), (recovered.RequestId, recovered.Operation!.Text, recovered.Operation.Attachment!.StorageKey));
        Assert.Single(host.Requests.Rows);
    }

    [Fact]
    public async Task A_text_carries_the_contiguous_spreadsheet_it_pairs_with()
    {
        var host = await HostAsync();
        var previous = Guid.NewGuid();
        var text = Message(host, WhatsAppMessageKind.Text, "Armame un catálogo de clientes");
        host.Reader.Source = Source(text, "Armame un catálogo de clientes", spreadsheet: Sheet(previous, Now(host).AddDays(20)));

        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        Assert.Equal(($"whatsapp/documents/{previous:N}.csv", "Armame un catálogo de clientes"), (work.Operation!.Attachment!.StorageKey, work.Operation.Text));
        Assert.Equal((text.Id, (Guid?)previous), (Assert.Single(host.Requests.Rows).SourceMessageId, host.Requests.Rows[0].AttachmentMessageId));
    }

    [Fact]
    public async Task A_spreadsheet_alone_stays_in_the_chat_unless_it_answers_a_change_or_a_question()
    {
        var host = await HostAsync();
        var alone = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        host.Reader.Source = Source(alone, "", WhatsAppAssistantSourceState.Alone, Sheet(alone.Id, Now(host).AddDays(20)));

        Assert.Null((await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value);
        Assert.Empty(host.Requests.Rows);
        Assert.NotNull(alone.AssistantProcessedAtUtc);

        var answer = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        var change = Guid.NewGuid();
        host.Reader.ChangeRequest = change;
        host.Reader.Source = Source(answer, "", WhatsAppAssistantSourceState.Alone, Sheet(answer.Id, Now(host).AddDays(20)));

        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        Assert.Equal(("", (Guid?)change, $"whatsapp/documents/{answer.Id:N}.csv"), (work.Operation!.Text, work.Operation.PreviousRequestId, work.Operation.Attachment!.StorageKey));
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(((Guid?)change, (Guid?)answer.Id), (row.PreviousRequestId, row.AttachmentMessageId));
        Assert.Null(answer.AssistantProcessedAtUtc);
    }

    [Fact]
    public async Task A_spreadsheet_to_load_that_answers_a_change_goes_with_its_conversation_and_without_a_name()
    {
        var host = await HostAsync();
        var answer = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        var change = Guid.NewGuid();
        host.Reader.ChangeRequest = change;
        host.Reader.Source = Source(answer, "", WhatsAppAssistantSourceState.Alone, Sheet(answer.Id, Now(host).AddDays(20), loads: true));

        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        Assert.Equal(("", (Guid?)change), (work.Operation!.Text, work.Operation.PreviousRequestId));
    }

    // VC1-A (task 29): without a message, the turn that only loads says what arrived, as a document alone does, or it would be
    // submitted without text and without a conversation to continue.
    [Fact]
    public async Task A_spreadsheet_to_load_alone_goes_to_an_interpretation_that_only_loads_it_named_by_the_server()
    {
        var host = await HostAsync();
        var alone = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        host.Reader.Source = Source(alone, "", WhatsAppAssistantSourceState.Alone, Sheet(alone.Id, Now(host).AddDays(20), loads: true));

        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        Assert.Equal(("(Mandó la planilla «clientes.csv» sin mensaje)", (Guid?)null), (work.Operation!.Text, work.Operation.PreviousRequestId));
        Assert.True(WhatsAppAssistantAccessPolicy.LoadsSpreadsheetOnly(work.Operation.Context));
        Assert.Equal($"whatsapp/documents/{alone.Id:N}.csv", work.Operation.Attachment!.StorageKey);
        Assert.Equal((alone.Id, (Guid?)alone.Id), (Assert.Single(host.Requests.Rows).SourceMessageId, host.Requests.Rows[0].AttachmentMessageId));
    }

    [Fact]
    public async Task A_text_waits_for_its_spreadsheet_and_is_not_interpreted_when_the_rejection_answered()
    {
        var host = await HostAsync();
        var waiting = Message(host, WhatsAppMessageKind.Text, "Armame un catálogo con esta planilla");
        host.Reader.Source = Source(waiting, waiting.Body!, WhatsAppAssistantSourceState.Waiting);

        Assert.Null((await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value);
        Assert.Empty(host.Requests.Rows);
        Assert.Null(waiting.AssistantProcessedAtUtc);

        host.Reader.Source = Source(waiting, waiting.Body!, WhatsAppAssistantSourceState.Answered);
        Assert.Null((await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value);
        Assert.Empty(host.Requests.Rows);
        Assert.NotNull(waiting.AssistantProcessedAtUtc);
        Assert.Equal(0, host.Assistant.Submits);
    }

    // After «Cambiar algo» the text goes first and its answer is in progress when its spreadsheet arrives: the pair replaces it and
    // continues the same operation, since the replaced one never answered (the reader then finds what it continued).
    [Fact]
    public async Task An_interpretation_in_progress_is_replaced_when_its_spreadsheet_arrives_after_the_text()
    {
        var host = await HostAsync();
        var change = Guid.NewGuid();
        host.Reader.ChangeRequest = change;
        var text = Message(host, WhatsAppMessageKind.Text, "Armame un catálogo de clientes");
        host.Reader.Source = Source(text, "Armame un catálogo de clientes");
        var first = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        Assert.Equal((Guid?)change, first.Operation!.PreviousRequestId);
        Assert.Null(first.Operation.Attachment);

        var spreadsheet = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        host.Reader.Source = Source(spreadsheet, "Armame un catálogo de clientes", spreadsheet: Sheet(spreadsheet.Id, Now(host).AddDays(20)));
        Assert.Null((await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value);
        var replaced = host.Requests.Rows.Single(row => row.RequestId == first.RequestId);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)change), (replaced.State, replaced.ChangeRequestId));
        Assert.Equal(first.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);

        host.Reader.ChangeRequest = replaced.ChangeRequestId;
        var second = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        Assert.Equal(("Armame un catálogo de clientes", (Guid?)change, $"whatsapp/documents/{spreadsheet.Id:N}.csv"),
            (second.Operation!.Text, second.Operation.PreviousRequestId, second.Operation.Attachment!.StorageKey));
        Assert.Equal((Guid?)spreadsheet.Id, host.Requests.Rows.Single(row => row.RequestId == second.RequestId).AttachmentMessageId);
    }

    // The spreadsheet alone answered «Cambiar algo» and its text arrives while that answer is in progress: the pair replaces it and
    // continues the same operation.
    [Fact]
    public async Task An_answer_in_progress_is_replaced_when_its_text_arrives_after_the_spreadsheet()
    {
        var host = await HostAsync();
        var change = Guid.NewGuid();
        host.Reader.ChangeRequest = change;
        var spreadsheet = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        var sheet = Sheet(spreadsheet.Id, Now(host).AddDays(20));
        host.Reader.Source = Source(spreadsheet, "", WhatsAppAssistantSourceState.Alone, sheet);
        var first = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        Assert.Equal(("", (Guid?)change), (first.Operation!.Text, first.Operation.PreviousRequestId));

        var text = Message(host, WhatsAppMessageKind.Text, "Agregá el campo Rubro");
        host.Reader.Source = Source(text, "Agregá el campo Rubro", spreadsheet: sheet);
        Assert.Null((await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value);
        var replaced = host.Requests.Rows.Single(row => row.RequestId == first.RequestId);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)change), (replaced.State, replaced.ChangeRequestId));

        host.Reader.ChangeRequest = replaced.ChangeRequestId;
        var second = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        Assert.Equal(("Agregá el campo Rubro", (Guid?)change, sheet.StorageKey),
            (second.Operation!.Text, second.Operation.PreviousRequestId, second.Operation.Attachment!.StorageKey));
    }

    [Fact]
    public async Task A_result_is_not_answered_when_the_latest_source_no_longer_carries_its_spreadsheet()
    {
        var host = await HostAsync();
        var change = Guid.NewGuid();
        host.Reader.ChangeRequest = change;
        var text = Message(host, WhatsAppMessageKind.Text, "Armame un catálogo de clientes");
        host.Reader.Source = Source(text, "Armame un catálogo de clientes", spreadsheet: Sheet(Guid.NewGuid(), Now(host).AddDays(20)));
        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;
        host.Reader.Source = Source(text, "Armame un catálogo de clientes");
        host.Assistant.Outcome = host.Assistant.Outcome.Value with { RequestId = work.RequestId,
            Provenance = host.Assistant.Outcome.Value.Provenance! with { ChannelId = "whatsapp-assistant" } };

        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id, work.RequestId, host.Assistant.Outcome, Ct)).IsSuccess);

        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)change), (row.State, row.ChangeRequestId));
        Assert.Empty(host.Conversation.Outgoing);
    }

    // A continuation that failed on its own (not replaced by a newer message) leaves nothing to continue: the next message starts anew.
    [Fact]
    public async Task A_failed_continuation_leaves_nothing_for_the_next_message_to_continue()
    {
        var host = await HostAsync();
        host.Reader.ChangeRequest = Guid.NewGuid();
        var text = Message(host, WhatsAppMessageKind.Text, "Agregá el campo Rubro");
        host.Reader.Source = Source(text, "Agregá el campo Rubro");
        var work = (await Service(host).PrepareAsync(host.Context.Contact.Id, Ct)).Value!;

        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id, work.RequestId,
            ArquitecturaBase.Domain.Results.Result.Failure<ArquitecturaBase.Application.Models.Assistant.AssistantOperationResponse>(WhatsAppAssistantErrors.InvalidProposal), Ct)).IsSuccess);

        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)null), (row.State, row.ChangeRequestId));
    }

    [Theory]
    [InlineData(WhatsAppAssistantSourceState.Alone)]
    [InlineData(WhatsAppAssistantSourceState.Waiting)]
    [InlineData(WhatsAppAssistantSourceState.Answered)]
    public async Task A_suggestion_for_the_operator_needs_a_request_and_takes_its_spreadsheet(WhatsAppAssistantSourceState state)
    {
        var host = new WhatsAppAssistantSuggestionFixture();
        var spreadsheet = Message(host, WhatsAppMessageKind.Spreadsheet, null);
        host.Reader.Source = Source(spreadsheet, "", state, Sheet(spreadsheet.Id, Now(host).AddDays(20)));
        var request = host.Request with { SourceMessageId = spreadsheet.Id };

        Assert.Equal(WhatsAppAssistantErrors.StateConflict, (await host.Service.RequestAsync(request, Ct)).Error);

        host.Reader.Source = host.Reader.Source with { Body = "Armame un catálogo de clientes", State = WhatsAppAssistantSourceState.Ready };
        Assert.True((await host.Service.RequestAsync(request, Ct)).IsSuccess);
        Assert.Equal((Guid?)spreadsheet.Id, Assert.Single(host.Requests.Rows).AttachmentMessageId);
    }
}
