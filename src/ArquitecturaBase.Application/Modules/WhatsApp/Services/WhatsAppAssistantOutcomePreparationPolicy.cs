using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppAssistantOutcomePreparationPolicy(
    IWhatsAppAssistantReader reader, WhatsAppAssistantSuggestionPolicy proposals, WhatsAppAssistantAutomaticPolicy automatic,
    ILogger<WhatsAppAssistantOutcomePreparationPolicy> logger)
{
    public async Task<Result<WhatsAppAssistantPreparedOutcome?>> PrepareAsync(Guid contactId, Guid requestId,
        Result<AssistantOperationResponse> response, CancellationToken ct)
    {
        var outcome = await automatic.SettleAsync(response, ct);
        var original = await reader.FindAsync(contactId, requestId, ct);
        if (original is null) return WhatsAppChatErrors.NotFound;
        var choice = original.State == WhatsAppAssistantRequestState.Ready && original.QuestionOutgoingId.HasValue
            ? await reader.FindLatestChoiceAsync(contactId, ct) : null;
        Guid? selectedDefinition = null;
        Guid? selectedVersion = null;
        if (choice is not null && WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var chosenRequest, out var definition, out var version)
            && chosenRequest == requestId) { selectedDefinition = definition; selectedVersion = version; }
        if (original.State != WhatsAppAssistantRequestState.Pending && selectedDefinition is null) return Result.Success<WhatsAppAssistantPreparedOutcome?>(null);
        if (outcome.IsSuccess && outcome.Value.RequestId != requestId) return WhatsAppAssistantErrors.InvalidProposal;
        // AB-338, E4: a load's proposal is made of the load outside; it is applied in the one unit of work below.
        var loadPlan = proposals.LoadTurns is { } loadTurns && original.State == WhatsAppAssistantRequestState.Pending && selectedDefinition is null
            && outcome.IsSuccess && WhatsAppConversationalLoadTurnPolicy.Handles(outcome.Value)
            ? await loadTurns.PrepareAsync(original, outcome.Value, await SaidAsync(contactId, original.SourceMessageId, ct), ct,
                (await reader.FindSourceAsync(contactId, original.SourceMessageId, ct))?.Document)
            : null;
        // Casos del asistente: the agent's actions are checked against what is saved now, outside the contact/request transaction.
        Result<WhatsAppAssistantReplyPlan>? reply = null;
        if (outcome.IsSuccess && original.Kind == WhatsAppAssistantRequestKind.Automatic && selectedDefinition is null
            && WhatsAppAssistantReplyPolicy.Handles(outcome.Value))
            reply = await automatic.PrepareReplyAsync(original, outcome.Value, ct);
        await KeepForTeamAsync(original, outcome, reply, ct);
        Result<WhatsAppAssistantTerminalResponse?>? terminal = null;
        // Task 9 of the documents: a read document's proposal, or a document alone that closed without one, goes to the inbox.
        // VC1-A (task 29): and so do the rows of a spreadsheet; what the inbox did not register, or registered before, is not said.
        var document = outcome.IsSuccess && (outcome.Value.Proposal?.Capability is {} documentCapability
                && (WhatsAppAssistantDocumentPolicy.Handles(documentCapability) || WhatsAppAssistantSpreadsheetPolicy.Handles(documentCapability))
            || WhatsAppAssistantTerminalPolicy.HandlesDocumentWithoutProposal(original, outcome.Value));
        // VC1-A (task 29): over the day's quota a spreadsheet to load goes to the inbox unclassified and its person is told (rule B7).
        var quota = WhatsAppReceivedDocumentReadingPolicy.IsQuota(outcome) && original.Kind == WhatsAppAssistantRequestKind.Automatic && original.AttachmentMessageId is not null;
        // Review of task 29: the rows of a spreadsheet are registered only while this reference still makes the request; after a newer message
        // it is replaced below and that message answers them, also from what the inbox kept when it registered them in between.
        var current = !(quota || outcome.IsSuccess && WhatsAppAssistantTerminalPolicy.RegistersRows(original, outcome.Value))
            || await reader.FindLatestSourceAsync(contactId, ct) is {} newest
                && WhatsAppAssistantTurnOpeningPolicy.MakesRequest(original.SourceMessageId, original.AttachmentMessageId, original.PreviousRequestId.HasValue, newest);
        // AB-352: with several proposals the reply says what goes out, so none of them is registered here as if it had come alone.
        if (reply is null && current && outcome.IsSuccess && (outcome.Value.Proposal?.Capability is {} capability && WhatsAppAssistantTerminalPolicy.Handles(capability)
                || WhatsAppAssistantSupportPolicy.Handles(outcome.Value.Proposal)
                || document)
            && await reader.FindSourceAsync(contactId,original.SourceMessageId,ct) is {} terminalSource)
            terminal=await automatic.PrepareTerminalAsync(original,terminalSource,outcome.Value,ct);
        if (current && quota && await reader.FindSourceAsync(contactId, original.SourceMessageId, ct) is { Spreadsheet: {} quotaSheet } quotaSource
            && WhatsAppAssistantSpreadsheetPolicy.Loads(quotaSheet))
            terminal = await automatic.RegisterSpreadsheetOverQuotaAsync(original, quotaSource, ct);
        // Owner reads and account verification are outside the contact/request transaction.
        // A load's proposal is no form offer: it is not observed as one.
        Result<WhatsAppAssistantSuggestionView> observed = loadPlan is not null ? WhatsAppAssistantErrors.InvalidProposal
            : await proposals.ObserveAsync(original, outcome, ct, selectedDefinition);
        if (selectedDefinition.HasValue && (observed.IsSuccess && observed.Value.Prefill?.Form.VersionId != selectedVersion
            || outcome.IsSuccess && outcome.Value.Proposal?.Id != original.ProposalId)) observed = WhatsAppAssistantErrors.InvalidProposal;
        // B1 (AB-338, E4): a form conversed starts a load with what Formularios makes of the proposal's values instead of sending its form,
        // also with both modes; the form of WhatsApp stays for when the load cannot be read. Suggestions after a capture keep sending the Flow.
        WhatsAppConversationalLoadStart? start = null;
        var failedConversationOnlyStart = false;
        if (original.Kind == WhatsAppAssistantRequestKind.Automatic && original.SourceRecordId is null && proposals.CanStartConversationalLoad
            && observed.IsSuccess && observed.Value.Response.State == WhatsAppAssistantRequestState.Ready
            && proposals.LoadTurns is { } starter && observed.Value.Prefill is { Form.Converses: true } prefill && observed.Value.Operation?.Proposal is { } offered)
        {
            var culture = WhatsAppAssistantSuggestionPolicy.Context(original).Culture;
            var made = await starter.ReadAsync(new(Guid.Empty, contactId, prefill.Form.DefinitionId, prefill.Form.VersionId, original.SubjectUserId,
                    original.LinkRevision, culture, WhatsAppConversationalLoadState.InProgress, 1, false, false, new Dictionary<string, string>(), []),
                [.. prefill.Fields.Select(field => new StructuredConversationChange(field.FieldId, field.Value))], ct);
            if (made is not null)
            {
                var existingActive = await starter.PrepareExistingActiveAsync(contactId, original, offered.Id, ct);
                start = new(prefill.Form.DefinitionId, prefill.Form.VersionId, culture, offered.Id, made,
                    await SaidAsync(contactId, original.SourceMessageId, ct))
                {
                    ExistingActive = existingActive,
                };
            }
            else if (!prefill.Form.SendsChannelForm)
            {
                failedConversationOnlyStart = true;
            }
        }
        Result<WhatsAppFormSendContext?>? prepared = null;
        if ((start is null || observed is { IsSuccess: true, Value.Prefill.Form.SendsChannelForm: true })
            && original.Kind == WhatsAppAssistantRequestKind.Automatic && observed.IsSuccess
            && observed.Value.Response.State == WhatsAppAssistantRequestState.Ready
            && (observed.Value.Prefill is null || observed.Value.Prefill.Form.SendsChannelForm))
            prepared = await automatic.ResolveAsync(contactId, observed.Value, ct);
        // H5: the engine did not answer the person's message; a spreadsheet over the day's quota was already told so.
        var failed = selectedDefinition is null && WhatsAppAssistantReplyPolicy.EngineFailed(original, outcome)
            && !(quota && terminal is {IsSuccess:true,Value:not null});
        return new WhatsAppAssistantPreparedOutcome
        {
            Choice = choice,
            SelectedDefinition = selectedDefinition,
            LoadPlan = loadPlan,
            Reply = reply,
            Terminal = terminal,
            Document = document,
            Quota = quota,
            Observed = observed,
            Start = start,
            FailedConversationOnlyStart = failedConversationOnlyStart,
            Prepared = prepared,
            Failed = failed,
            FailureCode = outcome.IsFailure ? outcome.Error.Code : outcome.Value.FailureCode,
        };
    }

    public async Task CancelBlockedAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        if (await reader.FindAsync(contactId, requestId, ct) is { State: WhatsAppAssistantRequestState.Blocked } blocked)
            await proposals.CancelAsync(blocked, ct);
    }

    // What the person wrote for a load's turn: the burst it read, or the message alone.
    private async Task<string?> SaidAsync(Guid contactId, Guid sourceMessageId, CancellationToken ct) =>
        await reader.FindSourceAsync(contactId, sourceMessageId, ct) is { } source
            ? await automatic.BurstTextAsync(contactId, source.OccurredAtUtc, ct) ?? source.Body : null;

    // AB-352: a reply that hands the conversation to a person leaves its file in the inbox for the team, whatever the model proposed with it.
    // Before the unit of work, like any registration of the inbox: an attempt that does not commit registers it again, which adds nothing.
    // What the inbox could not take does not stop the handoff: it leaves a trace.
    private async Task KeepForTeamAsync(WhatsAppAssistantReferenceRow original, Result<AssistantOperationResponse> outcome,
        Result<WhatsAppAssistantReplyPlan>? reply, CancellationToken ct)
    {
        if (original.AttachmentMessageId is not { } attached || reply is not { IsSuccess: true } plan
            || plan.Value.Steps.All(step => step.Record.Kind != WhatsAppAssistantActionKind.Handoff)
            || await reader.FindLatestSourceAsync(original.ContactId, ct) is not { } source
            || !WhatsAppAssistantTurnOpeningPolicy.MakesRequest(original.SourceMessageId, attached, original.PreviousRequestId.HasValue, source)) return;
        if (await automatic.KeepForTeamAsync(original, source, outcome.Value, ct) == StructuredDocumentReplyKind.Unavailable) LogFileNotKept(logger);
    }

    // Neither the person nor the file's name: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The file of a WhatsApp conversation handed to a person could not be kept in the inbox")]
    private static partial void LogFileNotKept(ILogger logger);
}

internal sealed record WhatsAppAssistantPreparedOutcome
{
    public required WhatsAppAssistantChoiceRow? Choice { get; init; }
    public required Guid? SelectedDefinition { get; init; }
    public required Result<WhatsAppConversationalLoadTurnPlan>? LoadPlan { get; init; }
    public required Result<WhatsAppAssistantReplyPlan>? Reply { get; init; }
    public required Result<WhatsAppAssistantTerminalResponse?>? Terminal { get; init; }
    public required bool Document { get; init; }
    public required bool Quota { get; init; }
    public required Result<WhatsAppAssistantSuggestionView> Observed { get; init; }
    public required WhatsAppConversationalLoadStart? Start { get; init; }
    public required bool FailedConversationOnlyStart { get; init; }
    public required Result<WhatsAppFormSendContext?>? Prepared { get; init; }
    public required bool Failed { get; init; }
    public required string? FailureCode { get; init; }

    public override string ToString() => "WhatsAppAssistantPreparedOutcome { Content = [REDACTED] }";
}
