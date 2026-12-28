using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnOpeningPolicy(
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals, IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic)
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
            return await PrepareCapturedAsync(contact,latest,recordId,ct);
        if(row is null && contact.Mode==WhatsAppConversationMode.Assistant)
        {
            // A text whose spreadsheet is still downloading waits for it (IA, Stage 2).
            if(latest is null || latest.AssistantProcessedAtUtc is not null || latest.State==WhatsAppAssistantSourceState.Waiting
                || await requests.GetBySourceAsync(contactId,latest.Id,WhatsAppAssistantRequestKind.Automatic,ct) is not null)
                return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            // Casos del asistente (ráfagas): with an agent the turn waits until the person stops writing.
            if(await automatic.WaitsForBurstAsync(contactId,latest.OccurredAtUtc,ct))
                return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            // After «Cambiar algo» or a question this message is the answer: the engine continues that operation (IA3-A).
            var previous=await reader.FindChangeRequestAsync(contactId,ct);
            // A spreadsheet without a request is only that answer, and a text whose spreadsheet was rejected was already answered. A read
            // document without a request is also loaded (task 9 of the documents), with only the documents' capabilities.
            var alone=latest.State==WhatsAppAssistantSourceState.Alone;
            // VC1-A (task 29): a spreadsheet prepared to load its rows without a request is also loaded, with only the loading capabilities.
            var loads=WhatsAppAssistantSpreadsheetPolicy.Loads(latest.Spreadsheet);
            var interpretable=latest.State==WhatsAppAssistantSourceState.Ready || alone && (previous is not null || latest.Document is not null || loads);
            var carriesSpreadsheet=latest.Spreadsheet is not null || previous is {} continued && await automatic.HasSpreadsheetInChainAsync(contactId,continued,ct);
            var captured=interpretable?await access.CaptureAsync(contact,null,ct,spreadsheet:carriesSpreadsheet):null;
            if(captured is not {IsSuccess:true} || latest.ContentExpiresAtUtc<=proposals.NowUtc)
            {
                await automatic.MarkSourceAsync(latest,ct);
                return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            }
            // AB-338, rule 7: a text with a load in course goes to the load's own turn; back with the assistant, a paused load goes on from
            // its latest summary (CC-D9). E5: so do a photo and a document, with or without their request; a spreadsheet keeps today's turn.
            var loadTurns=proposals.LoadTurns;
            var load=loadTurns is null ? null : await conversations.GetActiveLoadAsync(contactId,ct);
            if(load is not null && (load.ActorUserId!=contact.UserId || load.LinkRevision!=contact.LinkRevision))
            {
                load.EndForLink(proposals.NowUtc);
                load=null;
            }
            if(latest.Spreadsheet is not null) load=null;
            if(load?.State==WhatsAppConversationalLoadState.Paused) load.Resume();
            var loading=load?.State==WhatsAppConversationalLoadState.InProgress;
            // A read document goes with the documents' capabilities: only them (plus support on a photo) when it comes alone, or with the whole conversation.
            var context=loading ? WhatsAppAssistantAccessPolicy.ForConversationalLoad(captured.Value.Context)
                : latest.Document is not null
                ? alone && previous is null
                    ? access.Installed(WhatsAppAssistantAccessPolicy.ForDocument(
                        captured.Value.Context,
                        photo:WhatsAppAssistantAccessPolicy.IsPhotoKey(latest.Document.StorageKey),
                        canLoadDocument:await automatic.CanLoadDocumentsAsync(contact.UserId!.Value,ct)))
                    : access.Installed(WhatsAppAssistantAccessPolicy.WithDocument(captured.Value.Context))
                : loads ? alone && previous is null ? WhatsAppAssistantAccessPolicy.ForSpreadsheet(captured.Value.Context) : WhatsAppAssistantAccessPolicy.WithSpreadsheet(captured.Value.Context)
                : captured.Value.Context;
            row=WhatsAppAssistantRequest.Create(Guid.CreateVersion7(),contactId,latest.Id,context.ActorUserId,
                context.SubjectUserId!.Value,WhatsAppAssistantRequestKind.Automatic,contact.ModeRevision,contact.LinkRevision,
                JsonSerializer.Serialize(context,JsonSerializerOptions.Web),proposals.NowUtc,latest.ContentExpiresAtUtc);
            if(previous is {} change && !loading) row.ContinueFrom(change);
            // E5: a file the load attaches without reading it carries nothing for the engine; one that was read carries its reading.
            if(CarriedAttachment(latest) is {} attachment)
                row.CarryAttachment(attachment);
            requests.Add(row);
            if(WhatsAppAssistantAccessPolicy.WithSavedAgent(captured.Value.Context)) typing=latest.WaMessageId;
            // CC-D7: the load's messages count against its own cap, not the replies of the day; past it a person follows, with the load in view.
            // A tap on an option is no interpreted message: the server reads it; without formrecords.create, the server answers directly too.
            var loadCanCreate = !loading || await loadTurns!.CanCreateAsync(contact.UserId!.Value, ct);
            if(loading && loadCanCreate && !IsLoadAnswer(latest) && !IsLoadFile(latest) && !await loadTurns!.CountAsync(load!,ct))
            {
                await automatic.HandOffLoadAsync(contact,row,WhatsAppConversationalLoadTurnPolicy.LimitCode,ct);
                return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            }
        }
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
        if (proposals.LoadTurns is not null && (IsLoadAnswer(latest)
                || LoadsConversation(WhatsAppAssistantSuggestionPolicy.Reference(row))
                    && (IsLoadFile(latest) || !await proposals.LoadTurns.CanCreateAsync(row.SubjectUserId, ct))))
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

    // AB-338, E5: a photo or a document that came alone and was not read: the server attaches it, without the model.
    internal static bool IsLoadFile(WhatsAppAssistantSourceRow? source) =>
        source?.Document is { ReadingJson.Length: 0 } && string.IsNullOrWhiteSpace(source.Body);

    internal static bool IsLoadAnswer(WhatsAppAssistantSourceRow? source) =>
        source?.ReplyId?.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, StringComparison.Ordinal) == true;

    private async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareCapturedAsync(WhatsAppContact contact,WhatsAppAssistantSourceRow source,Guid recordId,CancellationToken ct)
    {
        if(source.AssistantProcessedAtUtc is not null || await requests.GetByCapturedRecordAsync(contact.Id,recordId,ct) is not null)return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var culture=await access.CaptureConfiguredCultureAsync(contact,ct);
        if(culture.IsFailure || source.ContentExpiresAtUtc<=proposals.NowUtc)
        {
            await automatic.MarkSourceAsync(source,ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        var configured=await proposals.ListConfiguredAsync(contact.UserId!.Value,culture.Value,recordId,ct);
        if(configured.IsFailure)
        {
            if(configured.Error.Type is ErrorType.Validation or ErrorType.Unauthorized or ErrorType.Forbidden or ErrorType.NotFound or ErrorType.Gone)
                await automatic.MarkSourceAsync(source,ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        await automatic.MarkSourceAsync(source,ct);
        StructuredFormSuggestionCandidate? always=null;
        foreach(var candidate in configured.Value.Candidates.Where(candidate=>candidate.Mode=="Always"))
        {
            if(contact.Mode!=WhatsAppConversationMode.Manual && (candidate.CreatesAutomaticLoop
                || await reader.ExistsDeclinedAsync(contact.Id,candidate.Form.DefinitionId,ct)))continue;
            always=candidate;
            break;
        }
        if(always is not null && configured.Value.SuggestionSetId is {} setId)
        {
            WhatsAppAssistantRequest row;
            if(contact.Mode==WhatsAppConversationMode.Manual)
                row=WhatsAppAssistantRequest.CreateConfiguredManual(Guid.CreateVersion7(),contact.Id,source.Id,contact.UserId.Value,
                    recordId,setId,always.SuggestionId,culture.Value,contact.ModeRevision,contact.LinkRevision,proposals.NowUtc,source.ContentExpiresAtUtc);
            else
            {
                var captured=await access.CaptureAsync(contact,null,ct);if(captured.IsFailure)return Result.Success<WhatsAppAssistantWorkResponse?>(null);
                row=CreateAutomatic(contact,source,WhatsAppAssistantAccessPolicy.ForCapturedRecord(captured.Value.Context, recordId));
                if(!row.SetCapturedSuggestion(recordId,setId,always.SuggestionId,culture.Value,true,proposals.NowUtc))return WhatsAppAssistantErrors.StateConflict;
            }
            requests.Add(row);
            if (row.Kind == WhatsAppAssistantRequestKind.Automatic && !await AllowNewAutomaticAsync(contact, row, ct))
                return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            return Result.Success<WhatsAppAssistantWorkResponse?>(Work(row,source,false));
        }
        if(contact.Mode==WhatsAppConversationMode.Manual)return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var context=await access.CaptureAsync(contact,null,ct);if(context.IsFailure)return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var interpreted=CreateAutomatic(contact,source,WhatsAppAssistantAccessPolicy.ForCapturedRecord(context.Value.Context, recordId));
        if(!interpreted.SetCapturedSuggestion(recordId,null,null,culture.Value,false,proposals.NowUtc))return WhatsAppAssistantErrors.StateConflict;
        requests.Add(interpreted);
        if (!await AllowNewAutomaticAsync(contact, interpreted, ct)) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        if(!configured.Value.Candidates.Any(candidate=>candidate.Mode=="Assistant"))
        {
            interpreted.FinishWithoutReply(false,proposals.NowUtc);return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        return Result.Success<WhatsAppAssistantWorkResponse?>(Work(interpreted,source,true));
    }

    private async Task<bool> AllowNewAutomaticAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct)
    {
        if (await automatic.HasOfferCapacityAsync(contact.Id, WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)), ct)) return true;
        row.FinishWithoutReply(true, proposals.NowUtc);
        return false;
    }

    private WhatsAppAssistantRequest CreateAutomatic(WhatsAppContact contact,WhatsAppAssistantSourceRow source,AssistantChannelContext context)=>
        WhatsAppAssistantRequest.Create(Guid.CreateVersion7(),contact.Id,source.Id,context.ActorUserId,context.SubjectUserId!.Value,
            WhatsAppAssistantRequestKind.Automatic,contact.ModeRevision,contact.LinkRevision,JsonSerializer.Serialize(context,JsonSerializerOptions.Web),
            proposals.NowUtc,source.ContentExpiresAtUtc);

    internal static bool MatchesSource(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow? source)=>source is not null
        && (MakesRequest(row,source) || row.SourceRecordId.HasValue && source.CapturedRecordId==row.SourceRecordId);

    // The latest source still makes this reference's request: the same message, with the same spreadsheet (IA, Stage 2) or read
    // document (task 9), interpreted now or, without a request, as the answer the reference continues or a document to load.
    internal static bool MakesRequest(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow source)=>
        MakesRequest(row.SourceMessageId,row.AttachmentMessageId,row.PreviousRequestId.HasValue,source);

    internal static bool MakesRequest(Guid sourceMessageId,Guid? attachmentMessageId,bool continues,WhatsAppAssistantSourceRow source)=>source.Id==sourceMessageId
        && CarriedAttachment(source)==attachmentMessageId
        && (source.State==WhatsAppAssistantSourceState.Ready
            || source.State==WhatsAppAssistantSourceState.Alone && (continues || source.Document is not null
                || WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet)));

    private static Guid? CarriedAttachment(WhatsAppAssistantSourceRow source)=>
        source.Spreadsheet?.MessageId ?? (source.Document is { ReadingJson.Length: > 0 } document ? document.MessageId : null);

    internal static bool LoadsConversation(WhatsAppAssistantReferenceRow reference)=>
        reference.ContextJson is not null && WhatsAppAssistantAccessPolicy.LoadsConversation(WhatsAppAssistantSuggestionPolicy.Context(reference));

    private static WhatsAppAssistantWorkResponse Work(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow source,bool submit)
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
