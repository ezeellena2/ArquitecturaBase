using System.Text.Json;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppAssistantDispatchService(WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals,
    IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations,
    IUnitOfWork unitOfWork, WhatsAppAssistantAutomaticPolicy automatic, ILogger<WhatsAppAssistantDispatchService> logger) : IWhatsAppAssistantDispatchService
{
    public Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(Guid contactId, CancellationToken ct) =>
        OperationLog.RunAsync<Result<WhatsAppAssistantWorkResponse?>>(logger, "PrepareWhatsAppAssistant", async () =>
        {
            WhatsAppAssistantReferenceRow? superseded = null;
            var result = await unitOfWork.ExecuteInTransactionAsync(token => PrepareCoreAsync(contactId, row => superseded = row, token), CommitPolicy.OnSuccess, ct);
            if (result.IsSuccess && superseded is not null) await proposals.CancelAsync(superseded, ct);
            return result;
        });

    private async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareCoreAsync(Guid contactId, Action<WhatsAppAssistantReferenceRow> supersede, CancellationToken ct)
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
    private static bool IsLoadFile(WhatsAppAssistantSourceRow? source) =>
        source?.Document is { ReadingJson.Length: 0 } && string.IsNullOrWhiteSpace(source.Body);

    private static bool IsLoadAnswer(WhatsAppAssistantSourceRow? source) =>
        source?.ReplyId?.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, StringComparison.Ordinal) == true;

    // What the person wrote for a load's turn: the burst it read, or the message alone.
    private async Task<string?> SaidAsync(Guid contactId, Guid sourceMessageId, CancellationToken ct) =>
        await reader.FindSourceAsync(contactId, sourceMessageId, ct) is { } source
            ? await automatic.BurstTextAsync(contactId, source.OccurredAtUtc, ct) ?? source.Body : null;

    // AB-338, E4: the answer to a load's proposal is queued under the lock of the contact, in the caller's unit of work, while the
    // reference still makes the request of the latest message, as any other turn.
    private async Task<Result> ApplyLoadAsync(Guid contactId, Guid requestId, Result<WhatsAppConversationalLoadTurnPlan> plan,
        WhatsAppConversationalLoadTurnPolicy turns, CancellationToken token)
    {
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(requestId, token);
        if (contact is null || row?.ContactId != contactId) return WhatsAppChatErrors.NotFound;
        if (row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        var nowUtc = proposals.NowUtc;
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null)
            row.FinishWithoutReply(true, nowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !MakesRequest(row, latest)) row.Replace(nowUtc);
        // The owner could not read the form: nobody answers the message, so a person does (H5).
        else if (plan.IsFailure && plan.Error == WhatsAppAssistantErrors.Unavailable) await automatic.HandOffFailureAsync(contact, row, token);
        else if (plan.IsFailure) row.FinishWithoutReply(true, nowUtc);
        else switch (await turns.ApplyAsync(contact, row, plan.Value, token))
        {
            case WhatsAppConversationalLoadTurnResult.Answered:
                if (await reader.FindLatestSourceAsync(contactId, token) is { AssistantProcessedAtUtc: null } next && next.Id != row.SourceMessageId
                    && await requests.GetBySourceAsync(contactId, next.Id, WhatsAppAssistantRequestKind.Automatic, token) is null)
                    turns.Wake(contactId);
                break;
            case WhatsAppConversationalLoadTurnResult.Stale:
                row.FinishWithoutReply(true, nowUtc);
                break;
            case WhatsAppConversationalLoadTurnResult.HandOff:
                await automatic.HandOffLoadAsync(contact, row, WhatsAppConversationalLoadTurnPolicy.PersonCode, token);
                break;
            case WhatsAppConversationalLoadTurnResult.TooLong:
                // Nothing of the answer goes: a person answers it, with the load paused as it was (H5).
                LogLoadAnswerTooLong(logger, WhatsAppAssistantRequest.MaxLoadMessages);
                await automatic.HandOffFailureAsync(contact, row, token);
                break;
            case WhatsAppConversationalLoadTurnResult.Reinterpret:
                // CC-D6: the load is cancelled and the same message goes to the general turn, by another operation of the same reference.
                var general = await access.CaptureAsync(contact, null, token);
                if (general.IsFailure || !row.Reinterpret(Guid.CreateVersion7(), JsonSerializer.Serialize(general.Value.Context, JsonSerializerOptions.Web), nowUtc))
                    row.FinishWithoutReply(true, nowUtc);
                break;
        }
        return Result.Success();
    }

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

    private static bool MatchesSource(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow? source)=>source is not null
        && (MakesRequest(row,source) || row.SourceRecordId.HasValue && source.CapturedRecordId==row.SourceRecordId);

    // The latest source still makes this reference's request: the same message, with the same spreadsheet (IA, Stage 2) or read
    // document (task 9), interpreted now or, without a request, as the answer the reference continues or a document to load.
    private static bool MakesRequest(WhatsAppAssistantRequest row,WhatsAppAssistantSourceRow source)=>
        MakesRequest(row.SourceMessageId,row.AttachmentMessageId,row.PreviousRequestId.HasValue,source);

    private static bool MakesRequest(Guid sourceMessageId,Guid? attachmentMessageId,bool continues,WhatsAppAssistantSourceRow source)=>source.Id==sourceMessageId
        && CarriedAttachment(source)==attachmentMessageId
        && (source.State==WhatsAppAssistantSourceState.Ready
            || source.State==WhatsAppAssistantSourceState.Alone && (continues || source.Document is not null
                || WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet)));

    private static Guid? CarriedAttachment(WhatsAppAssistantSourceRow source)=>
        source.Spreadsheet?.MessageId ?? (source.Document is { ReadingJson.Length: > 0 } document ? document.MessageId : null);

    private static bool LoadsConversation(WhatsAppAssistantReferenceRow reference)=>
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

    public Task<Result> CompleteConfiguredAsync(Guid contactId,Guid requestId,CancellationToken ct)=>
        OperationLog.RunAsync<Result>(logger,"CompleteConfiguredWhatsAppSuggestion",()=>CompleteConfiguredCoreAsync(contactId,requestId,ct));

    private async Task<Result> CompleteConfiguredCoreAsync(Guid contactId,Guid requestId,CancellationToken ct)
    {
        var original=await reader.FindAsync(contactId,requestId,ct);
        if(original is null || original.State!=WhatsAppAssistantRequestState.Pending)return Result.Success();
        // AB-338, E4: a tap on an option of a load's missing question is decoded by the server, outside the unit of work.
        Result<WhatsAppConversationalLoadTurnPlan>? answer=null;
        WhatsAppConversationalLoadReplacedAnswer? replacedAnswer=null;
        Result<WhatsAppConversationalLoadTurnPlan>? filed=null;
        var loadPermissionRevoked = false;
        var tap=!original.IsAlways && proposals.LoadTurns is not null ? await reader.FindSourceAsync(contactId,original.SourceMessageId,ct) : null;
        if (!original.IsAlways && proposals.LoadTurns is not null && LoadsConversation(original)
            && !await proposals.LoadTurns.CanCreateAsync(original.SubjectUserId, ct))
        {
            loadPermissionRevoked = true;
        }
        else if(tap is not null && IsLoadAnswer(tap))
        {
            answer=await proposals.LoadTurns!.PrepareAnswerAsync(original,tap.ReplyId,tap.Body,ct);
            if (answer is { IsFailure: true } && answer.Error == WhatsAppAssistantErrors.StateConflict)
                replacedAnswer = await proposals.LoadTurns.PrepareReplacedAnswerAsync(original, tap.ReplyId, ct);
        }
        // AB-338, E5: a photo or a document that came alone and was not read is attached by the server, without the model.
        else if(tap is not null && IsLoadFile(tap) && LoadsConversation(original))
            filed=await proposals.LoadTurns!.PrepareFileAsync(original,tap.Document!,ct);
        else if(!original.IsAlways)return Result.Success();
        var view=!loadPermissionRevoked && answer is null && filed is null?await proposals.ReadConfiguredAsync(original,null,ct):null;
        Result<WhatsAppFormSendContext?>? prepared=null;
        if(original.Kind==WhatsAppAssistantRequestKind.Automatic && view is {IsSuccess:true})
            prepared=await automatic.ResolveAsync(contactId,view.Value,ct);
        return await unitOfWork.ExecuteInTransactionAsync(async token=>
        {
            if (loadPermissionRevoked) return await CompleteLoadUnavailableAsync(contactId, original, token);
            if(answer is {} planned)return await CompleteLoadAnswerAsync(contactId,original,planned,replacedAnswer,token);
            if(filed is {} attached)return await ApplyLoadAsync(contactId,original.RequestId,attached,proposals.LoadTurns!,token);
            var configured=view!;
            var contact=await conversations.GetForUpdateAsync(contactId,token);
            var row=await requests.GetByRequestAsync(requestId,token);
            if(contact is null || row?.ContactId!=contactId || !row.IsAlways || row.State!=WhatsAppAssistantRequestState.Pending)return Result.Success();
            if(configured.IsFailure || configured.Value.Prefill is null || await access.RevalidateAsync(contact,WhatsAppAssistantSuggestionPolicy.Reference(row),token) is not null
                || !MatchesSource(row,await reader.FindLatestSourceAsync(contactId,token)))
            {
                row.FinishWithoutReply(true,proposals.NowUtc);return Result.Success();
            }
            if(row.Kind==WhatsAppAssistantRequestKind.Manual)
                return row.Ready(null,configured.Value.Prefill.Form.DefinitionId,proposals.NowUtc)?Result.Success():WhatsAppAssistantErrors.StateConflict;
            if(prepared is not {IsSuccess:true} context || (await automatic.AcceptAsync(contact,row,configured.Value,context.Value,token)).IsFailure)
                row.FinishWithoutReply(true,proposals.NowUtc);
            return Result.Success();
        },CommitPolicy.OnSuccess,ct);
    }

    // AB-338, E4 (review of 2026-12-14): the option a tap chose is taken as a change of the load, as a turn, in the caller's unit of work;
    // an old one is answered as an old button, without the model.
    private async Task<Result> CompleteLoadAnswerAsync(Guid contactId, WhatsAppAssistantReferenceRow original, Result<WhatsAppConversationalLoadTurnPlan> plan,
        WhatsAppConversationalLoadReplacedAnswer? replaced, CancellationToken token)
    {
        var turns = proposals.LoadTurns!;
        if (plan.IsSuccess || plan.Error != WhatsAppAssistantErrors.StateConflict)
            return await ApplyLoadAsync(contactId, original.RequestId, plan, turns, token);
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(original.RequestId, token);
        if (contact is null || row?.ContactId != contactId || row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null)
            row.FinishWithoutReply(true, proposals.NowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !MakesRequest(row, latest)) row.Replace(proposals.NowUtc);
        else if (await turns.AnswerReplacedAsync(contact, row, WhatsAppAssistantSuggestionPolicy.Context(original).Culture, token, replaced)
            != WhatsAppConversationalLoadTurnResult.Answered) row.FinishWithoutReply(true, proposals.NowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is { AssistantProcessedAtUtc: null } next && next.Id != row.SourceMessageId
            && await requests.GetBySourceAsync(contactId, next.Id, WhatsAppAssistantRequestKind.Automatic, token) is null)
            turns.Wake(contactId);
        return Result.Success();
    }

    private async Task<Result> CompleteLoadUnavailableAsync(Guid contactId, WhatsAppAssistantReferenceRow original, CancellationToken token)
    {
        var turns = proposals.LoadTurns!;
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(original.RequestId, token);
        if (contact is null || row?.ContactId != contactId || row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null)
            row.FinishWithoutReply(true, proposals.NowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !MakesRequest(row, latest)) row.Replace(proposals.NowUtc);
        else if (await turns.AnswerUnavailableAsync(contact, row, WhatsAppAssistantSuggestionPolicy.Context(original).Culture, token)
            != WhatsAppConversationalLoadTurnResult.Answered) row.FinishWithoutReply(true, proposals.NowUtc);
        return Result.Success();
    }

    public Task<Result> CompleteAsync(Guid contactId, Guid requestId, Result<AssistantOperationResponse> outcome, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "CompleteWhatsAppAssistant", async () =>
        {
            var result = await CompleteCoreAsync(contactId, requestId, await automatic.SettleAsync(outcome, ct), ct);
            if (result.IsSuccess && await reader.FindAsync(contactId, requestId, ct) is { State: WhatsAppAssistantRequestState.Blocked } blocked)
                await proposals.CancelAsync(blocked, ct);
            return result;
        });

    private async Task<Result> CompleteCoreAsync(Guid contactId, Guid requestId, Result<AssistantOperationResponse> outcome, CancellationToken ct)
    {
        var original = await reader.FindAsync(contactId, requestId, ct);
        if (original is null) return WhatsAppChatErrors.NotFound;
        var choice = original.State == WhatsAppAssistantRequestState.Ready && original.QuestionOutgoingId.HasValue
            ? await reader.FindLatestChoiceAsync(contactId, ct) : null;
        Guid? selectedDefinition = null;
        Guid? selectedVersion = null;
        if (choice is not null && WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var chosenRequest, out var definition, out var version)
            && chosenRequest == requestId) { selectedDefinition = definition; selectedVersion = version; }
        if (original.State != WhatsAppAssistantRequestState.Pending && selectedDefinition is null) return Result.Success();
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
                && MakesRequest(original.SourceMessageId, original.AttachmentMessageId, original.PreviousRequestId.HasValue, newest);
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
        return await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            if (loadPlan is { } planned) return await ApplyLoadAsync(contactId, requestId, planned, proposals.LoadTurns!, token);
            var contact = await conversations.GetForUpdateAsync(contactId, token);
            var row = await requests.GetByRequestAsync(requestId, token);
            if (contact is null || row?.ContactId != contactId) return WhatsAppChatErrors.NotFound;
            if (row.State != WhatsAppAssistantRequestState.Pending && !(selectedDefinition.HasValue && row.State == WhatsAppAssistantRequestState.Ready))
                return Result.Success();
            if (selectedDefinition.HasValue)
            {
                var currentChoice = await reader.FindLatestChoiceAsync(contactId, token);
                if (choice is null || currentChoice?.Id != choice.Id || currentChoice.ReplyId != choice.ReplyId) return Result.Success();
                await automatic.MarkChoiceAsync(choice, contactId, token);
                var offeredQuestion = row.QuestionOutgoingId is {} questionId ? await conversations.GetOutgoingAsync(questionId, token) : null;
                if (offeredQuestion?.ContactId != contactId || offeredQuestion.Origin != WhatsAppMessageOrigin.Assistant
                    || offeredQuestion.Kind != WhatsAppOutgoingMessageKind.QuickReplies || !offeredQuestion.QuickReplies.Any(reply => reply.Id == choice.ReplyId))
                    return Result.Success();
                if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null
                    || observed.IsFailure || observed.Value.Prefill is null)
                {
                    row.FinishWithoutReply(true, proposals.NowUtc);
                    return Result.Success();
                }
            }
            else if (failed && WhatsAppAssistantAccessPolicy.InSameConversation(contact, WhatsAppAssistantSuggestionPolicy.Reference(row))
                && await reader.FindLatestSourceAsync(contactId, token) is {} unanswered && MakesRequest(row, unanswered))
            {
                // H5: in the conversation it was made in and while it is still the last message. Since AB-432, with an agent the
                // conversation stays with the assistant and the person is told to ask again; without one, a person answers.
                await automatic.AnswerEngineFailureAsync(contact, row, outcome.IsFailure ? outcome.Error.Code : outcome.Value.FailureCode, token);
                return Result.Success();
            }
            else if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token,
                reply is { IsSuccess: true, Value.Steps: [var step] } ? step.Record.PersonalRead : null) is not null)
            {
                row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
            else if (await reader.FindLatestSourceAsync(contactId, token) is not {} latest || !MakesRequest(row, latest))
            {
                // Its result came after a newer message replaced it: that message continues what this one continued.
                row.Replace(proposals.NowUtc);
                return Result.Success();
            }
            else if (observed.IsFailure && !(quota && terminal is {IsSuccess:true,Value:not null}))
            {
                row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
            if (reply is { } plan)
            {
                if (plan.IsFailure || (await automatic.AcceptReplyAsync(contact, row, plan.Value, token)).IsFailure)
                    row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
            if (terminal is {IsSuccess:true,Value: {} effect})
            {
                if (effect.Send is not null || effect.HandOff is not null || effect.List is not null || effect.Loads is not null)
                {
                    if (!await automatic.AcceptTerminalAsync(contact,row,effect,token)) row.FinishWithoutReply(true, proposals.NowUtc);
                }
                else automatic.AcceptTerminal(contact,row,effect);
                return Result.Success();
            }
            // What the inbox did not register, or a file already answered when it arrived, is not said.
            if (document && terminal is {IsSuccess:true,Value:null})
            {
                row.FinishWithoutReply(false, proposals.NowUtc);
                return Result.Success();
            }
            var view = observed.Value;
            if(view.Suggestion is {} suggested && row.SourceRecordId is {} capturedRecord
                && !row.SetCapturedSuggestion(capturedRecord,suggested.OriginSuggestion.SuggestionSetId,suggested.OriginSuggestion.OriginSuggestionId,
                    WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)).Culture,false,proposals.NowUtc))
            {row.FinishWithoutReply(true,proposals.NowUtc);return Result.Success();}
            if (view.Response.State == WhatsAppAssistantRequestState.Ready && view.Operation?.Proposal is {} proposal
                && (view.Prefill is not null || view.Clarification is not null || view.Response.TextProposal is not null))
            {
                if (row.Kind == WhatsAppAssistantRequestKind.Automatic)
                {
                    if (row.SourceRecordId is null && failedConversationOnlyStart)
                    {
                        await automatic.HandOffFailureAsync(contact, row, token);
                        return Result.Success();
                    }
                    if (row.SourceRecordId is null && start is { } starting && view.Prefill?.Form.VersionId == starting.VersionId)
                        return await StartLoadAsync(contact, row, view, starting, prepared, token);
                    var accepted = prepared is { IsSuccess: true } context ? await automatic.AcceptAsync(contact, row, view, context.Value, token) : null;
                    // O36: over the day's offers a person answers the person's message, with the reason; a suggestion after a capture,
                    // which nobody asked for, just stops.
                    if (accepted is { IsFailure: true } && accepted.Error == WhatsAppAssistantErrors.OfferLimitReached && row.SourceRecordId is null)
                        await automatic.HandOffOfferLimitAsync(contact, row, token);
                    else if (accepted is not { IsSuccess: true }) row.FinishWithoutReply(true, proposals.NowUtc);
                    return Result.Success();
                }
                return row.Ready(proposal.Id, view.Prefill?.Form.DefinitionId, proposals.NowUtc) ? Result.Success() : WhatsAppAssistantErrors.StateConflict;
            }
            if(view.DeclinedDefinitionId.HasValue)
            {
                if(!await automatic.RecordDeclineAsync(row,view,token)) row.FinishWithoutReply(true,proposals.NowUtc);
                return Result.Success();
            }
            if (view.Response.State is WhatsAppAssistantRequestState.NoReply or WhatsAppAssistantRequestState.Blocked)
                row.FinishWithoutReply(view.Response.State == WhatsAppAssistantRequestState.Blocked, proposals.NowUtc);
            return Result.Success();
        }, CommitPolicy.OnSuccess, ct);
    }

    // AB-352: a reply that hands the conversation to a person leaves its file in the inbox for the team, whatever the model proposed with it.
    // Before the unit of work, like any registration of the inbox: an attempt that does not commit registers it again, which adds nothing.
    // What the inbox could not take does not stop the handoff: it leaves a trace.
    private async Task KeepForTeamAsync(WhatsAppAssistantReferenceRow original, Result<AssistantOperationResponse> outcome,
        Result<WhatsAppAssistantReplyPlan>? reply, CancellationToken ct)
    {
        if (original.AttachmentMessageId is not { } attached || reply is not { IsSuccess: true } plan
            || plan.Value.Steps.All(step => step.Record.Kind != WhatsAppAssistantActionKind.Handoff)
            || await reader.FindLatestSourceAsync(original.ContactId, ct) is not { } source
            || !MakesRequest(original.SourceMessageId, attached, original.PreviousRequestId.HasValue, source)) return;
        if (await automatic.KeepForTeamAsync(original, source, outcome.Value, ct) == StructuredDocumentReplyKind.Unavailable) LogFileNotKept(logger);
    }

    // B1 and CC-D7: a load spends an offer of the day when it starts, unless the question that chose its form already spent it; over the
    // day's offers a person answers the message (O36), and so does an answer longer than its six messages (H5).
    private async Task<Result> StartLoadAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantSuggestionView view,
        WhatsAppConversationalLoadStart start, Result<WhatsAppFormSendContext?>? prepared, CancellationToken ct)
    {
        var active = await conversations.GetActiveLoadAsync(contact.Id, ct);
        var hasActiveForPerson = active is not null && active.ActorUserId == contact.UserId && active.LinkRevision == contact.LinkRevision
            && (active.ReceiptUncertain || proposals.NowUtc < active.ExpiresAtUtc);
        if (!hasActiveForPerson)
        {
            if (!await automatic.CanOfferAutomaticFormAsync(contact.Id, row.RequestId, start.DefinitionId,
                    view.Suggestion?.CreatesAutomaticLoop == true, ct))
            {
                row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
            if (row.QuestionOutgoingId is null && !await automatic.HasOfferCapacityAsync(contact.Id,
                    WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)), ct, row.RequestId))
            {
                if (row.SourceRecordId is null) await automatic.HandOffOfferLimitAsync(contact, row, ct);
                else row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
            if (row.QuestionOutgoingId.HasValue && row.DefinitionId is null && !row.SelectDefinition(start.DefinitionId, proposals.NowUtc))
            {
                row.FinishWithoutReply(true, proposals.NowUtc);
                return Result.Success();
            }
        }
        switch (await proposals.LoadTurns!.StartAsync(contact, row, start, ct))
        {
            case WhatsAppConversationalLoadTurnResult.Answered:
                break;
            case WhatsAppConversationalLoadTurnResult.TooLong:
                if (prepared is { IsSuccess: true, Value: not null })
                {
                    var fallback = await automatic.AcceptAsync(contact, row, view, prepared.Value, ct);
                    if (fallback.IsSuccess) break;
                    if (fallback.Error == WhatsAppAssistantErrors.OfferLimitReached && row.SourceRecordId is null)
                    {
                        await automatic.HandOffOfferLimitAsync(contact, row, ct);
                        break;
                    }
                }
                LogLoadAnswerTooLong(logger, WhatsAppAssistantRequest.MaxLoadMessages);
                await automatic.HandOffFailureAsync(contact, row, ct);
                break;
            default:
                row.FinishWithoutReply(true, proposals.NowUtc);
                break;
        }
        return Result.Success();
    }

    // Neither values nor numbers: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer of a WhatsApp conversational load took more than {MaxMessages} messages; a person follows")]
    private static partial void LogLoadAnswerTooLong(ILogger logger, int maxMessages);

    // Neither the person nor the file's name: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The file of a WhatsApp conversation handed to a person could not be kept in the inbox")]
    private static partial void LogFileNotKept(ILogger logger);
}
