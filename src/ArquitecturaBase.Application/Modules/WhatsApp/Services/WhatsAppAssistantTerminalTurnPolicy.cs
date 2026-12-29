using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppAssistantTerminalTurnPolicy(WhatsAppAssistantTerminalPolicy terminals,
    WhatsAppAssistantSpreadsheetPolicy spreadsheets, WhatsAppAssistantAutomaticPolicy automatic,
    IWhatsAppAssistantReader reader, TimeProvider clock, ILogger<WhatsAppAssistantTerminalTurnPolicy> logger, IWhatsAppAssistantAgentReader agents,
    IStructuredDocumentDecisionSource decisions)
{
    // AB-352: a reply that hands the conversation to a person leaves its file in the inbox for the team, whatever the model proposed with it.
    // Before the unit of work, like any registration of the inbox: an attempt that does not commit registers it again, which adds nothing.
    // What the inbox could not take does not stop the handoff: it leaves a trace.
    public async Task KeepForTeamAsync(WhatsAppAssistantReferenceRow original, Result<AssistantOperationResponse> outcome,
        Result<WhatsAppAssistantReplyPlan>? reply, CancellationToken ct)
    {
        if (original.AttachmentMessageId is not { } attached || reply is not { IsSuccess: true } plan
            || plan.Value.Steps.All(step => step.Record.Kind != WhatsAppAssistantActionKind.Handoff)
            || await reader.FindLatestSourceAsync(original.ContactId, ct) is not { } source
            || !WhatsAppAssistantTurnGuardPolicy.MakesRequest(original.SourceMessageId, attached, original.PreviousRequestId.HasValue, source)) return;
        if (await IsCurrentAsync(original, source, ct)
            && await terminals.KeepForTeamAsync(original, source, outcome.Value, ct) == StructuredDocumentReplyKind.Unavailable) LogFileNotKept(logger);
    }

    public async Task<(Result<WhatsAppAssistantTerminalResponse?>? Terminal, bool Document, bool Quota)> PrepareAsync(
        Guid contactId, WhatsAppAssistantReferenceRow original, Result<AssistantOperationResponse> outcome, bool hasReply, CancellationToken ct)
    {
        Result<WhatsAppAssistantTerminalResponse?>? terminal = null;
        var document = outcome.IsSuccess && IsDocument(original, outcome.Value);
        // VC1-A (task 29): over the day's quota a spreadsheet to load goes to the inbox unclassified and its person is told (rule B7).
        var quota = WhatsAppReceivedDocumentReadingPolicy.IsQuota(outcome) && original.Kind == WhatsAppAssistantRequestKind.Automatic && original.AttachmentMessageId is not null;
        // Review of task 29: the rows of a spreadsheet are registered only while this reference still makes the request; after a newer message
        // it is replaced below and that message answers them, also from what the inbox kept when it registered them in between.
        var current = !(quota || outcome.IsSuccess && WhatsAppAssistantTerminalPolicy.RegistersRows(original, outcome.Value))
            || await reader.FindLatestSourceAsync(contactId, ct) is { } newest
                && WhatsAppAssistantTurnGuardPolicy.MakesRequest(original.SourceMessageId, original.AttachmentMessageId, original.PreviousRequestId.HasValue, newest);
        // AB-352: with several proposals the reply says what goes out, so none of them is registered here as if it had come alone.
        if (!hasReply && current && outcome.IsSuccess && (outcome.Value.Proposal?.Capability is { } capability && WhatsAppAssistantTerminalPolicy.Handles(capability)
                || WhatsAppAssistantSupportPolicy.Handles(outcome.Value.Proposal)
                || document)
            && await reader.FindSourceAsync(contactId, original.SourceMessageId, ct) is { } terminalSource)
            terminal = await IsCurrentAsync(original, terminalSource, ct)
                ? await terminals.ApplyAsync(original, terminalSource, outcome.Value, ct)
                : WhatsAppAssistantErrors.StateConflict;
        if (current && quota && await reader.FindSourceAsync(contactId, original.SourceMessageId, ct) is { Spreadsheet: { } quotaSheet } quotaSource
            && WhatsAppAssistantSpreadsheetPolicy.Loads(quotaSheet))
            terminal = await IsCurrentAsync(original, quotaSource, ct)
                ? await spreadsheets.RegisterOverQuotaAsync(original, quotaSource, ct)
                : WhatsAppAssistantErrors.StateConflict;
        return (terminal, document, quota);
    }

    private static bool IsDocument(WhatsAppAssistantReferenceRow original, AssistantOperationResponse operation)
    {
        // Task 9 of the documents: a read document's proposal, or a document alone that closed without one, goes to the inbox.
        // VC1-A (task 29): and so do the rows of a spreadsheet; what the inbox did not register, or registered before, is not said.
        return operation.Proposal?.Capability is { } documentCapability
                && (WhatsAppAssistantDocumentPolicy.Handles(documentCapability) || WhatsAppAssistantSpreadsheetPolicy.Handles(documentCapability))
            || WhatsAppAssistantTerminalPolicy.HandlesDocumentWithoutProposal(original, operation);
    }

    private async Task<bool> IsCurrentAsync(WhatsAppAssistantReferenceRow reference, WhatsAppAssistantSourceRow source, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        return reference.State == WhatsAppAssistantRequestState.Pending && reference.ContentExpiresAtUtc > nowUtc
            && source.ContentExpiresAtUtc > nowUtc && await reader.ExistsCurrentContextAsync(reference, nowUtc, ct);
    }

    // The window may have closed or a newer message may have replaced this turn while the inbox registered the document.
    public async Task<bool> RecordBlockedAsync(WhatsAppAssistantRequest row, WhatsAppAssistantPreparedOutcome outcome, CancellationToken ct)
    {
        if (outcome.Terminal is not { IsSuccess: true, Value: { HandOff.ReasonCode: WhatsAppAssistantDocumentPolicy.NotSendableCode } document }
            || WhatsAppAssistantHandoffPolicy.Allowed(await agents.FindMainAsync(ct))) return true;
        return row.RecordOutcome(WhatsAppAssistantDocumentPolicy.NotLoadedRecord(document.Culture, notify: false));
    }

    // Both callers hold the contact and pending request and have revalidated the conversation.
    public async Task<bool> ReplaceAsync(WhatsAppAssistantRequest row, WhatsAppAssistantPreparedOutcome? outcome, CancellationToken ct)
    {
        if (outcome is null or { Document: true, Terminal.IsFailure: true })
        {
            // The inbox may have committed before a previous close rolled back. Never register the displaced file again.
            if (!await RecoverReasonAsync(row, ct)) return false;
        }
        else if (!await RecordBlockedAsync(row, outcome, ct)) return false;
        return row.Replace(clock.GetUtcNow().UtcDateTime);
    }

    private async Task<bool> RecoverReasonAsync(WhatsAppAssistantRequest row, CancellationToken ct)
    {
        if (row.Kind != WhatsAppAssistantRequestKind.Automatic || row.ActorUserId != row.SubjectUserId
            || row.AttachmentMessageId is not { } attachment || row.OutcomeJson is not null) return true;
        var context = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row));
        if (!context.AllowedCapabilities.Contains(WhatsAppAssistantDocumentPolicy.ProposeEntry)
            || WhatsAppAssistantHandoffPolicy.Allowed(await agents.FindMainAsync(ct))
            || await reader.FindSourceAsync(row.ContactId, row.SourceMessageId, ct) is not { Document: { } document } source
            || source.ContactId != row.ContactId || !WhatsAppAssistantTurnGuardPolicy.MakesRequest(row, source)
            || document.MessageId != attachment || source.ContentExpiresAtUtc <= clock.GetUtcNow().UtcDateTime
            || !await decisions.WasNotSendableAsync(WhatsAppReceivedDocumentPreparationPolicy.ChannelId,
                WhatsAppAssistantDocumentPolicy.SourceId(document), row.SubjectUserId, row.RequestId, ct)) return true;
        return row.RecordOutcome(WhatsAppAssistantDocumentPolicy.NotLoadedRecord(context.Culture, notify: false));
    }

    public async Task<bool> TryCloseAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantPreparedOutcome outcome,
        CancellationToken ct)
    {
        if (outcome.Terminal is { IsSuccess: true, Value: { } effect })
        {
            if (effect.Send is not null || effect.HandOff is not null || effect.List is not null || effect.Loads is not null)
            {
                if (!await automatic.AcceptTerminalAsync(contact, row, effect, ct)) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            }
            else automatic.AcceptTerminal(contact, row, effect);
            return true;
        }
        // What the inbox did not register, or a file already answered when it arrived, is not said.
        if (outcome.Document && outcome.Terminal is { IsSuccess: true, Value: null })
        {
            row.FinishWithoutReply(false, clock.GetUtcNow().UtcDateTime);
            return true;
        }
        return false;
    }

    // Neither the person nor the file's name: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The file of a WhatsApp conversation handed to a person could not be kept in the inbox")]
    private static partial void LogFileNotKept(ILogger logger);
}
