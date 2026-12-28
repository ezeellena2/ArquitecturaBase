using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnOpeningPolicy(
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals, IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantCapturedTurnPolicy captures, WhatsAppAssistantNewMessagePolicy messages)
{
    public Task<Result> CancelSupersededAsync(WhatsAppAssistantReferenceRow reference, CancellationToken ct) =>
        proposals.CancelAsync(reference, ct);

    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(Guid contactId, Action<WhatsAppAssistantReferenceRow> supersede, CancellationToken ct)
    {
        var contact = await conversations.GetForUpdateAsync(contactId, ct);
        if (contact is null) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        // Casos del asistente: a tap on a case's button with a fixed text or a handoff is answered before anything else.
        if (await reader.FindLatestCaseTapAsync(contactId, ct) is { } caseTap && await automatic.ApplyCaseTapAsync(contact, caseTap, ct))
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var choice = await reader.FindLatestChoiceAsync(contactId, ct);
        if (choice is not null)
        {
            var requestId = WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var parsedRequest, out _, out _) ? parsedRequest : Guid.Empty;
            var question = requestId == Guid.Empty ? null : await requests.GetByRequestAsync(requestId, ct);
            if (question?.ContactId == contactId && question.Kind == WhatsAppAssistantRequestKind.Automatic
                && question.State == WhatsAppAssistantRequestState.Ready && question.QuestionOutgoingId.HasValue && question.DefinitionId is null
                && await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(question), ct) is null
                && await reader.FindSourceAsync(contactId, question.SourceMessageId, ct) is {} original)
                return Result.Success<WhatsAppAssistantWorkResponse?>(Work(question, original, false));
            await automatic.MarkChoiceAsync(choice, contactId, ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        var row=await requests.GetPendingAsync(contactId,ct);
        var recovering = row is not null;
        // AB-437: «escribiendo…» on the person's message, only for a turn that starts now and that the saved agent answers.
        string? typing = null;
        var latest=await reader.FindLatestSourceAsync(contactId,ct);
        if(row is null && latest?.CapturedRecordId is {} recordId)
            return await captures.PrepareAsync(contact, latest, recordId, ct);
        if (row is null && contact.Mode == WhatsAppConversationMode.Assistant)
            (row, typing) = await messages.PrepareAsync(contact, latest, ct);
        if(row is null)return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var revoked=await access.RevalidateAsync(contact,WhatsAppAssistantSuggestionPolicy.Reference(row),ct) is not null;
        if(revoked || !MatchesSource(row,latest))
        {
            supersede(WhatsAppAssistantSuggestionPolicy.Reference(row));
            // H5: it stopped being valid while it waited for the engine and its message is still the last one: a person answers.
            if(revoked && latest is not null && MakesRequest(row,latest) && WhatsAppAssistantReplyPolicy.WaitedInVain(contact,WhatsAppAssistantSuggestionPolicy.Reference(row)))
                await automatic.HandOffFailureAsync(contact,row,ct);
            // A newer message replaced it before it answered: the message that replaces it continues what it continued.
            else if(revoked) row.FinishWithoutReply(true,proposals.NowUtc); else row.Replace(proposals.NowUtc);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        // AB-338, E4: a tap on an option of a load's missing question is decoded by the server, like a configured suggestion: no operation.
        if (proposals.LoadTurns is not null && (WhatsAppConversationalLoadOpeningPolicy.IsLoadAnswer(latest)
                || LoadsConversation(WhatsAppAssistantSuggestionPolicy.Reference(row))
                    && (WhatsAppConversationalLoadOpeningPolicy.IsLoadFile(latest) || !await proposals.LoadTurns.CanCreateAsync(row.SubjectUserId, ct))))
            return Result.Success<WhatsAppAssistantWorkResponse?>(new(row.RequestId, null) { ShouldSubmit = false });
        var work = Work(row, latest!, true);
        // AB-338, E4: with an agent, the load's turn reads the whole burst, which the general turn reads in its history.
        if (LoadsConversation(WhatsAppAssistantSuggestionPolicy.Reference(row))
            && work.Operation is { } operation && await automatic.BurstTextAsync(contactId, latest!.OccurredAtUtc, ct) is { } burst)
            work = work with { Operation = operation with { Text = burst } };
        if (recovering && row.Kind == WhatsAppAssistantRequestKind.Automatic && row.SourceRecordId.HasValue && !row.IsAlways
            && !await automatic.HasOfferCapacityAsync(contact.Id, WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)), ct))
            work = work with { RecoverOnly = true };
        // Only while it goes to the engine: what the server answers by itself (a load's tap or file) answers at once.
        if (typing is not null && work.ShouldSubmit && work.Operation is not null) work = work with { TypingMessageId = typing };
        return Result.Success<WhatsAppAssistantWorkResponse?>(work);
    }

    internal static bool MatchesSource(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow? source)=>source is not null
        && (MakesRequest(row,source) || row.SourceRecordId.HasValue && source.CapturedRecordId==row.SourceRecordId);

    // The latest source still makes this reference's request: the same message, with the same spreadsheet (IA, Stage 2) or read
    // document (task 9), interpreted now or, without a request, as the answer the reference continues or a document to load.
    internal static bool MakesRequest(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow source)=>
        MakesRequest(row.SourceMessageId,row.AttachmentMessageId,row.PreviousRequestId.HasValue,source);

    internal static bool MakesRequest(Guid sourceMessageId,Guid? attachmentMessageId,bool continues,WhatsAppAssistantSourceRow source)=>source.Id==sourceMessageId
        && WhatsAppAssistantNewMessagePolicy.CarriedAttachment(source)==attachmentMessageId
        && (source.State==WhatsAppAssistantSourceState.Ready
            || source.State==WhatsAppAssistantSourceState.Alone && (continues || source.Document is not null
                || WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet)));

    internal static bool LoadsConversation(WhatsAppAssistantReferenceRow reference)=>
        reference.ContextJson is not null && WhatsAppAssistantAccessPolicy.LoadsConversation(WhatsAppAssistantSuggestionPolicy.Context(reference));

    internal static WhatsAppAssistantWorkResponse Work(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow source,bool submit)
    {
        if(row.IsAlways) return new(row.RequestId,null){ShouldSubmit=false};
        var context=WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row));
        // A read document (task 9) or a spreadsheet to load (VC1-A, task 29) without a request is named by the server, under the
        // condition that seals its context to only load it: a channel turn always says something.
        var named=string.IsNullOrWhiteSpace(source.Body) && row.PreviousRequestId is null;
        var text=row.SourceRecordId is {} recordId
            ? "A form response was captured. Evaluate only its configured next-form suggestions. Source record: "+recordId.ToString("D")+"."
            : named && source.Document is {} alone ? WhatsAppAssistantDocumentPolicy.Text("DocumentAlone",context.Culture,alone.FileName)
            : named && source.Spreadsheet is {} sheet && WhatsAppAssistantSpreadsheetPolicy.Loads(sheet)
                ? WhatsAppAssistantDocumentPolicy.Text("SpreadsheetAlone",context.Culture,sheet.FileName) : source.Body;
        var attachment=row.AttachmentMessageId is not {} attached ? null
            : source.Spreadsheet is {} spreadsheet && spreadsheet.MessageId==attached ? WhatsAppAssistantSourcePolicy.Attachment(spreadsheet)
            : source.Document is {} document && document.MessageId==attached ? WhatsAppAssistantSourcePolicy.Attachment(document) : null;
        return new(row.RequestId,new(row.RequestId,context,text,source.OccurredAtUtc,row.ContentExpiresAtUtc)
            {PreviousRequestId=row.PreviousRequestId,Attachment=attachment}){ShouldSubmit=submit};
    }
}
