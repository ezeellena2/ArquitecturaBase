using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantWaitingTurnPolicy(WhatsAppAssistantTurnGuardPolicy guard, WhatsAppAssistantReplyPolicy replies,
    WhatsAppConversationalLoadOpeningPolicy loads, WhatsAppAssistantOfferCapacityPolicy capacity, TimeProvider clock,
    WhatsAppAssistantTerminalTurnPolicy terminals)
{
    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(WhatsAppContact contact, WhatsAppAssistantRequest row,
        WhatsAppAssistantSourceRow? latest, bool recovering, string? typing, Action<WhatsAppAssistantReferenceRow> supersede, CancellationToken ct)
    {
        var (revoked, lostPersonalQuery) = await guard.CheckPendingAsync(contact, row, ct);
        if (revoked || !WhatsAppAssistantTurnGuardPolicy.MatchesSource(row, latest))
        {
            supersede(WhatsAppAssistantSuggestionPolicy.Reference(row));
            // H5: it stopped being valid while waiting and its message is still the last one.
            if (revoked && latest is not null && WhatsAppAssistantTurnGuardPolicy.MakesRequest(row, latest)
                && WhatsAppAssistantReplyPolicy.WaitedInVain(contact, WhatsAppAssistantSuggestionPolicy.Reference(row)))
                await replies.HandOffFailureAsync(contact, row, ct);
            else if (revoked) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            else if (!await terminals.ReplaceAsync(row, null, ct)) return WhatsAppAssistantErrors.StateConflict;
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }

        var reference = WhatsAppAssistantSuggestionPolicy.Reference(row);
        if (await loads.AnswerOnServerAsync(reference, latest!, ct))
            return Result.Success<WhatsAppAssistantWorkResponse?>(new(row.RequestId, null) { ShouldSubmit = false });
        var work = Work(row, latest!, true);
        // With an agent the load reads the whole burst, which the general turn reads in its history.
        if (WhatsAppConversationalLoadOpeningPolicy.LoadsConversation(reference)
            && work.Operation is { } operation && await replies.BurstTextAsync(contact.Id, latest!.OccurredAtUtc, ct) is { } burst)
            work = work with { Operation = operation with { Text = burst } };
        // A sealed offer may still yield another tool's result, but must not start a query that is no longer offered.
        if (lostPersonalQuery || recovering && row.Kind == WhatsAppAssistantRequestKind.Automatic && row.SourceRecordId.HasValue && !row.IsAlways
            && !await capacity.HasOfferCapacityAsync(contact.Id, WhatsAppAssistantSuggestionPolicy.Context(reference), ct))
            work = work with { RecoverOnly = true };
        else if (typing is not null && work.ShouldSubmit && work.Operation is not null) work = work with { TypingMessageId = typing };
        return Result.Success<WhatsAppAssistantWorkResponse?>(work);
    }

    internal static WhatsAppAssistantWorkResponse Work(WhatsAppAssistantRequest row, WhatsAppAssistantSourceRow source, bool submit)
    {
        if (row.IsAlways) return new(row.RequestId, null) { ShouldSubmit = false };
        var context = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row));
        // A file without a request is named by the server when it is not continuing a conversation.
        var named = string.IsNullOrWhiteSpace(source.Body) && row.PreviousRequestId is null;
        var text = row.SourceRecordId is { } recordId
            ? "A form response was captured. Evaluate only its configured next-form suggestions. Source record: " + recordId.ToString("D") + "."
            : named && source.Document is { } alone ? WhatsAppAssistantDocumentPolicy.Text("DocumentAlone", context.Culture, alone.FileName)
            : named && source.Spreadsheet is { } sheet && WhatsAppAssistantSpreadsheetPolicy.Loads(sheet)
                ? WhatsAppAssistantDocumentPolicy.Text("SpreadsheetAlone", context.Culture, sheet.FileName) : source.Body;
        var attachment = row.AttachmentMessageId is not { } attached ? null
            : source.Spreadsheet is { } spreadsheet && spreadsheet.MessageId == attached ? WhatsAppAssistantSourcePolicy.Attachment(spreadsheet)
            : source.Document is { } document && document.MessageId == attached ? WhatsAppAssistantSourcePolicy.Attachment(document) : null;
        return new(row.RequestId, new(row.RequestId, context, text, source.OccurredAtUtc, row.ContentExpiresAtUtc)
            { PreviousRequestId = row.PreviousRequestId, Attachment = attachment }) { ShouldSubmit = submit };
    }
}
