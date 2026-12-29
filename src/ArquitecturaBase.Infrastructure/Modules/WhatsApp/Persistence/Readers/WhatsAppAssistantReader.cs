using ArquitecturaBase.Application.Models.StructuredData;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

internal sealed class WhatsAppAssistantReader(ApplicationDbContext db,IWhatsAppSettingsReader settings,TimeProvider clock) : IWhatsAppAssistantReader
{
    // RC3-A: the retention of Configuración › WhatsApp, read on every use (90 days until it is saved).
    private async Task<int> RetentionDaysAsync(CancellationToken ct)=>(await settings.FindAsync(ct)).MessageRetentionDays;
    private IQueryable<WhatsAppAssistantRequest> References()=>db.Set<WhatsAppAssistantRequest>().AsNoTracking();
    private IQueryable<WhatsAppMessage> BusinessInbound()=>db.Set<WhatsAppMessage>().AsNoTracking().Where(message=>message.Direction==WhatsAppMessageDirection.Inbound && message.Purpose!=WhatsAppMessagePurpose.Access);
    // Review of task 9 of the documents: a tap on a document question that was only answered (not a form chosen that continues the
    // operation) is no turn of the conversation, so the latest message is the one before it and an interpretation in course goes on.
    // AB-338: a tap on a load's summary is no turn either: it waits for the one in course and never replaces it.
    private IQueryable<WhatsAppMessage> ConversationInbound()=>BusinessInbound().Where(message=>!(message.Kind==WhatsAppMessageKind.ButtonReply
        && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantDocumentReplyCodec.Prefix+"%") && message.AssistantProcessedAtUtc!=null
        && !db.Set<WhatsAppAssistantRequest>().Any(reference=>reference.ContactId==message.ContactId && reference.SourceMessageId==message.Id
            && reference.PreviousRequestId!=null))
        && !(message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null
            && EF.Functions.Like(message.ReplyId,WhatsAppConversationalLoadReplyCodec.Prefix+"%")));
    // AB-338, E5: a load in course or paused of the account and link the conversation has now (never one confirming or of a former link).
    private IQueryable<WhatsAppConversationalLoad> ActiveLoads()=>
        from load in db.Set<WhatsAppConversationalLoad>().AsNoTracking()
        join contact in db.Set<WhatsAppContact>().AsNoTracking() on load.ContactId equals contact.Id
        where (load.State==WhatsAppConversationalLoadState.InProgress || load.State==WhatsAppConversationalLoadState.Paused)
            && contact.UserId!=null && load.ActorUserId==contact.UserId && load.LinkRevision==contact.LinkRevision
        select load;
    // A stored spreadsheet (IA, Stage 2) is a source with or without its caption while its copy and its prepared sheet last.
    private IQueryable<WhatsAppMessage> Sources(int days)=>BusinessInbound().Where(message=>message.ProcessedAtUtc!=null
        && message.OccurredAtUtc>clock.GetUtcNow().UtcDateTime.AddDays(-days)
        && ((message.Kind==WhatsAppMessageKind.Text || message.Kind==WhatsAppMessageKind.Audio && message.AudioState==WhatsAppAudioState.Completed
                && message.AudioContentExpiresAtUtc>clock.GetUtcNow().UtcDateTime
                // Casos del asistente: a tap on a case's button reads as its title; a fixed text or a handoff is answered before.
                || message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantCaseButtonCodec.Prefix+"%")
                // AB-338, E4: a tap on an option of a load's missing question reads as its title, a message for the load.
                || message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppConversationalLoadReplyCodec.AnswerPrefix+"%")
                // Fase 7: a tap on a missing-kind support question reads as its title and continues that operation.
                || message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantSupportReplyCodec.KindPrefix+"%")
                // Task 9 of the documents: a form chosen for a document that was not recognized, once its continuation carries the document; a
                // tap that was only answered is no source, so it never replaces an interpretation in course.
                || message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantDocumentReplyCodec.Prefix+"%")
                    && db.Set<WhatsAppAssistantRequest>().Any(reference=>reference.ContactId==message.ContactId && reference.SourceMessageId==message.Id
                        && reference.AttachmentMessageId!=null && reference.PreviousRequestId!=null)
                // AB-338, CC-D6: a file with a caption whose load was cancelled and is reinterpreted by the general turn keeps its caption as source.
                || message.Kind==WhatsAppMessageKind.ReceivedDocument
                    && db.Set<WhatsAppAssistantRequest>().Any(reference=>reference.ContactId==message.ContactId && reference.SourceMessageId==message.Id
                        && reference.Kind==WhatsAppAssistantRequestKind.Automatic && reference.State==WhatsAppAssistantRequestState.Pending))
                // H16: the body is encrypted, so only whether there is one; a blank one is stored as none.
                && message.Body!=null
            || message.Kind==WhatsAppMessageKind.FlowReply && message.FlowCaptureState==WhatsAppFlowCaptureState.Completed && message.FlowRecordId!=null
            || message.Kind==WhatsAppMessageKind.Spreadsheet && message.SpreadsheetState==WhatsAppSpreadsheetState.Stored && message.SpreadsheetStorageKey!=null
                && message.SpreadsheetSize!=null && message.SpreadsheetCopySha256!=null && message.SpreadsheetPreparedJson!=null
            // Task 9 of the documents: a read document, with its copy and its reading, like a stored spreadsheet.
            || message.Kind==WhatsAppMessageKind.ReceivedDocument && message.DocumentState==WhatsAppDocumentState.Read && message.DocumentStorageKey!=null
                && message.DocumentSize!=null && message.DocumentCopySha256!=null && message.DocumentReadingJson!=null
            // AB-338, E5: a stored photo or document (or one whose reading failed while its copy was kept), while a load in course takes it.
            || message.Kind==WhatsAppMessageKind.ReceivedDocument
                && (message.DocumentState==WhatsAppDocumentState.Stored || message.DocumentState==WhatsAppDocumentState.Failed
                    || message.DocumentState==WhatsAppDocumentState.Uncertain || message.DocumentState==WhatsAppDocumentState.Unavailable)
                && message.DocumentStorageKey!=null && message.DocumentSize!=null && message.DocumentCopySha256!=null
                && ActiveLoads().Any(load=>load.ContactId==message.ContactId)
            // Fase 7: a stored JPEG/PNG screenshot when the installation does not read documents.
            || message.Kind==WhatsAppMessageKind.ReceivedDocument && message.DocumentState==WhatsAppDocumentState.Stored && message.DocumentStorageKey!=null
                && (EF.Functions.Like(message.DocumentStorageKey,"%.jpg") || EF.Functions.Like(message.DocumentStorageKey,"%.png"))
                && message.DocumentSize!=null && message.DocumentCopySha256!=null));
    private static IQueryable<WhatsAppAssistantSourceRow> SourceRows(IQueryable<WhatsAppMessage> messages,int days)=>
        messages.Select(message=>new WhatsAppAssistantSourceRow(
        message.Id,message.ContactId!.Value,SourceBody(message.Kind,message.Body),message.OccurredAtUtc,
        message.Kind==WhatsAppMessageKind.Audio && message.AudioContentExpiresAtUtc<message.OccurredAtUtc.AddDays(days)
            ? message.AudioContentExpiresAtUtc!.Value : message.OccurredAtUtc.AddDays(days))
        {CapturedRecordId=message.Kind==WhatsAppMessageKind.FlowReply?message.FlowRecordId:null,WaMessageId=message.WaMessageId,AssistantProcessedAtUtc=message.AssistantProcessedAtUtc,
            Kind=message.Kind,InboundSequence=message.InboundSequence,ReplyId=message.Kind==WhatsAppMessageKind.ButtonReply?message.ReplyId:null,
            Spreadsheet=message.Kind==WhatsAppMessageKind.Spreadsheet && message.SpreadsheetState==WhatsAppSpreadsheetState.Stored && message.SpreadsheetStorageKey!=null
                && message.SpreadsheetSize!=null && message.SpreadsheetCopySha256!=null && message.SpreadsheetPreparedJson!=null
                ? new WhatsAppAssistantSpreadsheetRow(message.Id,message.SpreadsheetStorageKey,OrEmpty(message.SpreadsheetFileName),message.SpreadsheetSize.Value,
                    message.SpreadsheetCopySha256,message.OccurredAtUtc.AddDays(days),OrEmpty(message.SpreadsheetPreparedJson)) : null,
            Document=message.Kind==WhatsAppMessageKind.ReceivedDocument && message.DocumentStorageKey!=null && message.DocumentSize!=null && message.DocumentCopySha256!=null
                && message.DocumentState==WhatsAppDocumentState.Read && message.DocumentReadingJson!=null
                ? new WhatsAppAssistantDocumentRow(message.Id,message.DocumentStorageKey,OrEmpty(message.DocumentFileName),message.DocumentSize.Value,
                    message.DocumentCopySha256,message.DocumentPages,message.OccurredAtUtc.AddDays(days),OrEmpty(message.DocumentReadingJson))
                    {ReceivedAtUtc=message.OccurredAtUtc} : null});
    // AB-338, E5: a stored photo or document carries its copy while a load of the current link is in course or paused; only a read one carries its reading.
    private IQueryable<WhatsAppAssistantSourceRow> LoadSourceRows(IQueryable<WhatsAppMessage> messages,int days)=>
        messages.Select(message=>new WhatsAppAssistantSourceRow(
        message.Id,message.ContactId!.Value,SourceBody(message.Kind,message.Body),message.OccurredAtUtc,
        message.Kind==WhatsAppMessageKind.Audio && message.AudioContentExpiresAtUtc<message.OccurredAtUtc.AddDays(days)
            ? message.AudioContentExpiresAtUtc!.Value : message.OccurredAtUtc.AddDays(days))
        {CapturedRecordId=message.Kind==WhatsAppMessageKind.FlowReply?message.FlowRecordId:null,WaMessageId=message.WaMessageId,AssistantProcessedAtUtc=message.AssistantProcessedAtUtc,
            Kind=message.Kind,InboundSequence=message.InboundSequence,ReplyId=message.Kind==WhatsAppMessageKind.ButtonReply?message.ReplyId:null,
            Spreadsheet=message.Kind==WhatsAppMessageKind.Spreadsheet && message.SpreadsheetState==WhatsAppSpreadsheetState.Stored && message.SpreadsheetStorageKey!=null
                && message.SpreadsheetSize!=null && message.SpreadsheetCopySha256!=null && message.SpreadsheetPreparedJson!=null
                ? new WhatsAppAssistantSpreadsheetRow(message.Id,message.SpreadsheetStorageKey,OrEmpty(message.SpreadsheetFileName),message.SpreadsheetSize.Value,
                    message.SpreadsheetCopySha256,message.OccurredAtUtc.AddDays(days),OrEmpty(message.SpreadsheetPreparedJson)) : null,
            Document=message.Kind==WhatsAppMessageKind.ReceivedDocument && message.DocumentStorageKey!=null && message.DocumentSize!=null && message.DocumentCopySha256!=null
                && (message.DocumentState==WhatsAppDocumentState.Read && message.DocumentReadingJson!=null
                    || (message.DocumentState==WhatsAppDocumentState.Stored || message.DocumentState==WhatsAppDocumentState.Failed
                        || message.DocumentState==WhatsAppDocumentState.Uncertain || message.DocumentState==WhatsAppDocumentState.Unavailable)
                        && ActiveLoads().Any(load=>load.ContactId==message.ContactId))
                ? new WhatsAppAssistantDocumentRow(message.Id,message.DocumentStorageKey,OrEmpty(message.DocumentFileName),message.DocumentSize.Value,
                    message.DocumentCopySha256,message.DocumentPages,message.OccurredAtUtc.AddDays(days),
                    OrEmpty(message.DocumentState==WhatsAppDocumentState.Read?message.DocumentReadingJson:null))
                    {ReceivedAtUtc=message.OccurredAtUtc} : null});
    // H16 (ADR 0030): what a message says is encrypted, so nothing goes next to it in SQL (a constant there would go through its converter):
    // these run on what was read. What the key ring no longer opens reads as null while SQL still sees it, so a prepared sheet or a reading
    // comes back empty and the engine takes it as a damaged one.
    private static string SourceBody(WhatsAppMessageKind kind,string? body)=>kind==WhatsAppMessageKind.FlowReply?string.Empty:body??string.Empty;
    private static string OrEmpty(string? text)=>text??string.Empty;
    // IA, Stage 2: the business message just before a source, for a spreadsheet to pair with its contiguous text or audio: a text's body,
    // a completed audio's transcription while it lasts, a spreadsheet's caption, state and copy, and whether an assistant reply (one
    // that did not fail) was requested after it and before the source. Meta stamps the messages and the server the replies.
    private IQueryable<PreviousRow> PreviousRows(WhatsAppAssistantSourceRow source)=>
        BusinessInbound().Where(message=>message.ContactId==source.ContactId && message.InboundSequence<source.InboundSequence)
            .OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id)
            .Select(message=>new PreviousRow(message.Id,message.Kind,message.OccurredAtUtc,message.Body,message.AudioState,message.AudioContentExpiresAtUtc,
                message.SpreadsheetState,message.SpreadsheetStorageKey,message.SpreadsheetFileName,message.SpreadsheetSize,message.SpreadsheetCopySha256,
                message.SpreadsheetPreparedJson,
                db.Set<WhatsAppOutgoingMessage>().Any(outgoing=>outgoing.ContactId==source.ContactId && outgoing.Origin==WhatsAppMessageOrigin.Assistant
                    && outgoing.State!=WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc>message.OccurredAtUtc && outgoing.RequestedAtUtc<source.OccurredAtUtc)
                || ActiveLoads().Any(load=>load.ContactId==source.ContactId)
                    && References().Any(reference=>reference.ContactId==source.ContactId
                        && reference.Kind==WhatsAppAssistantRequestKind.Automatic && reference.State!=WhatsAppAssistantRequestState.Pending
                        && BusinessInbound().Any(answered=>answered.ContactId==source.ContactId
                            && answered.InboundSequence>=message.InboundSequence && answered.InboundSequence<source.InboundSequence
                            && answered.DocumentState!=WhatsAppDocumentState.Rejected && answered.SpreadsheetState!=WhatsAppSpreadsheetState.Rejected
                            && (reference.SourceMessageId==answered.Id || reference.AttachmentMessageId==answered.Id))))
            {
                DocumentState=message.DocumentState,DocumentFailureCode=message.DocumentFailureCode,DocumentStorageKey=message.DocumentStorageKey,DocumentFileName=message.DocumentFileName,
                DocumentSize=message.DocumentSize,DocumentCopySha256=message.DocumentCopySha256,DocumentPages=message.DocumentPages,DocumentReadingJson=message.DocumentReadingJson,
                LoadTakes=message.Kind==WhatsAppMessageKind.ReceivedDocument
                    && (message.DocumentState==WhatsAppDocumentState.Stored || message.DocumentState==WhatsAppDocumentState.Failed
                        || message.DocumentState==WhatsAppDocumentState.Uncertain || message.DocumentState==WhatsAppDocumentState.Unavailable)
                    && ActiveLoads().Any(load=>load.ContactId==message.ContactId),
                // H11: the download failures of its file, the one its kind has.
                AcquisitionFailures=message.Kind==WhatsAppMessageKind.Audio?message.AudioFailureCount:message.Kind==WhatsAppMessageKind.Spreadsheet?message.SpreadsheetFailureCount
                    :message.Kind==WhatsAppMessageKind.ReceivedDocument?message.DocumentFailureCount:0,
                FirstAcquisitionFailureAtUtc=message.Kind==WhatsAppMessageKind.Audio?message.AudioFirstFailureAtUtc:message.Kind==WhatsAppMessageKind.Spreadsheet?message.SpreadsheetFirstFailureAtUtc
                    :message.Kind==WhatsAppMessageKind.ReceivedDocument?message.DocumentFirstFailureAtUtc:null,
            });
    private sealed record PreviousRow(Guid Id,WhatsAppMessageKind Kind,DateTime OccurredAtUtc,string? Body,WhatsAppAudioState? AudioState,
        DateTime? AudioContentExpiresAtUtc,WhatsAppSpreadsheetState? SpreadsheetState,string? SpreadsheetStorageKey,string? SpreadsheetFileName,
        long? SpreadsheetSize,string? SpreadsheetCopySha256,string? SpreadsheetPreparedJson,bool AnsweredSince)
    {
        // Task 9 of the documents: a received document's state (and why it is unavailable) and, read, its copy and its reading.
        public WhatsAppDocumentState? DocumentState {get;init;}
        public string? DocumentFailureCode {get;init;}
        public string? DocumentStorageKey {get;init;}
        public string? DocumentFileName {get;init;}
        public long? DocumentSize {get;init;}
        public string? DocumentCopySha256 {get;init;}
        public int? DocumentPages {get;init;}
        public string? DocumentReadingJson {get;init;}
        // AB-338, E5: a stored one, not read, that a load in course takes.
        public bool LoadTakes {get;init;}
        public int AcquisitionFailures {get;init;}
        public DateTime? FirstAcquisitionFailureAtUtc {get;init;}
        public override string ToString()=>"PreviousRow { Content = [REDACTED] }";
    }
    private async Task<WhatsAppAssistantNeighborRow?> FindPreviousAsync(WhatsAppAssistantSourceRow source,CancellationToken ct)
    {
        var nowUtc=clock.GetUtcNow().UtcDateTime;var days=await RetentionDaysAsync(ct);
        var candidates=await PreviousRows(source).Take(6).ToListAsync(ct);
        if(candidates.Count==0)return null;
        var previous=SelectNeighbor(source,candidates,nowUtc);
        var expiresAtUtc=previous.OccurredAtUtc.AddDays(days);
        var audible=previous.Kind==WhatsAppMessageKind.Audio && previous.AudioState==WhatsAppAudioState.Completed && previous.AudioContentExpiresAtUtc>nowUtc;
        if(audible && previous.AudioContentExpiresAtUtc<expiresAtUtc)expiresAtUtc=previous.AudioContentExpiresAtUtc!.Value;
        var live=expiresAtUtc>nowUtc;
        return new(previous.Id,previous.Kind,previous.OccurredAtUtc,expiresAtUtc)
        {
            Body=live && (previous.Kind is WhatsAppMessageKind.Text or WhatsAppMessageKind.Spreadsheet or WhatsAppMessageKind.ReceivedDocument || audible) ? previous.Body : null,
            AudioState=previous.AudioState,SpreadsheetState=previous.SpreadsheetState,AnsweredSince=previous.AnsweredSince,DocumentState=previous.DocumentState,
            DocumentFailureCode=previous.DocumentFailureCode,
            AcquisitionStalled=WhatsAppAcquisitionRetry.StopsHolding(previous.AcquisitionFailures,previous.FirstAcquisitionFailureAtUtc,nowUtc),
            Document=live && previous.Kind==WhatsAppMessageKind.ReceivedDocument
                && previous.DocumentStorageKey is {} documentKey && previous.DocumentSize is {} documentSize && previous.DocumentCopySha256 is {} documentSha256
                && (previous.DocumentState==WhatsAppDocumentState.Read && previous.DocumentReadingJson is not null
                    || previous.LoadTakes)
                ? new(previous.Id,documentKey,previous.DocumentFileName??string.Empty,documentSize,documentSha256,previous.DocumentPages,previous.OccurredAtUtc.AddDays(days),
                    previous.DocumentState==WhatsAppDocumentState.Read?previous.DocumentReadingJson??string.Empty:string.Empty)
                    {ReceivedAtUtc=previous.OccurredAtUtc} : null,
            Spreadsheet=live && previous.Kind==WhatsAppMessageKind.Spreadsheet && previous.SpreadsheetState==WhatsAppSpreadsheetState.Stored
                && previous.SpreadsheetStorageKey is {} key && previous.SpreadsheetSize is {} size && previous.SpreadsheetCopySha256 is {} sha256
                && previous.SpreadsheetPreparedJson is {} prepared
                ? new(previous.Id,key,previous.SpreadsheetFileName??string.Empty,size,sha256,previous.OccurredAtUtc.AddDays(days),prepared) : null,
        };
    }

    private static PreviousRow SelectNeighbor(WhatsAppAssistantSourceRow source,IReadOnlyList<PreviousRow> candidates,DateTime nowUtc)
    {
        if(source.Kind==WhatsAppMessageKind.ReceivedDocument && string.IsNullOrWhiteSpace(source.Body))
        {
            foreach(var row in candidates)
            {
                if(row.AnsweredSince || source.OccurredAtUtc-row.OccurredAtUtc>=WhatsAppAssistantSourcePolicy.PairingWindow) break;
                if(row.Kind==WhatsAppMessageKind.ReceivedDocument && string.IsNullOrWhiteSpace(row.Body)) continue;
                return row;
            }
        }
        else if(source.Kind is WhatsAppMessageKind.Text or WhatsAppMessageKind.Audio)
        {
            foreach(var row in candidates)
            {
                if(row.AnsweredSince || source.OccurredAtUtc-row.OccurredAtUtc>=WhatsAppAssistantSourcePolicy.PairingWindow) break;
                if(row.Kind!=WhatsAppMessageKind.ReceivedDocument || !string.IsNullOrWhiteSpace(row.Body)) break;
                if(row.DocumentState==WhatsAppDocumentState.Reading
                    || row.DocumentState==WhatsAppDocumentState.Pending && !WhatsAppAcquisitionRetry.StopsHolding(row.AcquisitionFailures,row.FirstAcquisitionFailureAtUtc,nowUtc))
                    return row;
            }
        }

        return candidates[0];
    }
    private async Task<WhatsAppAssistantSourceRow?> ResolveAsync(WhatsAppAssistantSourceRow? source,CancellationToken ct)
    {
        if(source is null || source.CapturedRecordId is not null) return source;
        // Task 9 of the documents: a form chosen for a document that was not recognized continues with the document its reference carries.
        if(source.Kind==WhatsAppMessageKind.ButtonReply && await References().Where(reference=>reference.ContactId==source.ContactId
                && reference.SourceMessageId==source.Id && reference.AttachmentMessageId!=null && reference.PreviousRequestId!=null)
                .Select(reference=>reference.AttachmentMessageId).FirstOrDefaultAsync(ct) is {} attachment)
        {
            if(await FindDocumentAsync(source.ContactId,attachment,ct) is {} document)
                return source with {Document=document,ContentExpiresAtUtc=document.ExpiresAtUtc<source.ContentExpiresAtUtc?document.ExpiresAtUtc:source.ContentExpiresAtUtc};
            // VC1-A: and one chosen for a spreadsheet none of whose rows fit, with the stored spreadsheet it carries.
            var days=await RetentionDaysAsync(ct);
            var sheet=(await SourceRows(Sources(days).Where(message=>message.ContactId==source.ContactId && message.Id==attachment
                && message.Kind==WhatsAppMessageKind.Spreadsheet),days).SingleOrDefaultAsync(ct))?.Spreadsheet;
            return sheet is null ? source
                : source with {Spreadsheet=sheet,ContentExpiresAtUtc=sheet.ExpiresAtUtc<source.ContentExpiresAtUtc?sheet.ExpiresAtUtc:source.ContentExpiresAtUtc};
        }
        return WhatsAppAssistantSourcePolicy.Resolve(source,await FindPreviousAsync(source,ct));
    }
    // W1-A: a later message of the same send (its skip button, the Flow after the location) has another RequestId: the outgoing
    // messages of its session, found first by their index, name the reference's own.
    public async Task<WhatsAppAssistantReferenceRow?> FindByOutgoingAsync(Guid outgoingId,CancellationToken ct)
    {
        var sessionId=await db.Set<WhatsAppOutgoingMessage>().AsNoTracking().Where(item=>item.Id==outgoingId).Select(item=>item.FlowSessionId).FirstOrDefaultAsync(ct);
        List<Guid> ids=sessionId is {} session
            ? await db.Set<WhatsAppOutgoingMessage>().AsNoTracking().Where(item=>item.FlowSessionId==session).Select(item=>item.Id).ToListAsync(ct)
            : [outgoingId];
        return await ReferenceRows(References().Where(row=>row.OutgoingId!=null && ids.Contains(row.OutgoingId.Value) || row.QuestionOutgoingId==outgoingId)).SingleOrDefaultAsync(ct);
    }
    private static IQueryable<WhatsAppAssistantReferenceRow> ReferenceRows(IQueryable<WhatsAppAssistantRequest> rows)=>rows.Select(row=>new WhatsAppAssistantReferenceRow(row.RequestId,row.ContactId,row.SourceMessageId,
        row.ActorUserId,row.SubjectUserId,row.Kind,row.ModeRevision,row.LinkRevision,row.ContextJson,row.ContentExpiresAtUtc,row.State,row.ProposalId,row.DefinitionId,row.OutgoingId)
        {QuestionOutgoingId=row.QuestionOutgoingId,SourceRecordId=row.SourceRecordId,SuggestionSetId=row.SuggestionSetId,SuggestionId=row.SuggestionId,CapturedCulture=row.CapturedCulture,IsAlways=row.IsAlways,
            PreviousRequestId=row.PreviousRequestId,AttachmentMessageId=row.AttachmentMessageId});
    public Task<WhatsAppAssistantReferenceRow?> FindAsync(Guid contactId,Guid requestId,CancellationToken ct)=>
        ReferenceRows(References().Where(row=>row.ContactId==contactId && row.RequestId==requestId)).SingleOrDefaultAsync(ct);
    public Task<WhatsAppAssistantSuggestionPointerResponse?> FindCurrentAsync(Guid contactId,CancellationToken ct)=>CurrentReferenceRows(contactId)
        .Select(row=>new WhatsAppAssistantSuggestionPointerResponse(row.RequestId,row.SourceMessageId,row.State)).SingleOrDefaultAsync(ct);
    private IQueryable<WhatsAppAssistantRequest> CurrentReferenceRows(Guid contactId)=>
        from row in References()
         join contact in db.Set<WhatsAppContact>().AsNoTracking() on row.ContactId equals contact.Id
         where row.ContactId==contactId && row.Kind==WhatsAppAssistantRequestKind.Manual && contact.Mode==WhatsAppConversationMode.Manual
            && row.ModeRevision==contact.ModeRevision && row.LinkRevision==contact.LinkRevision && row.SubjectUserId==contact.UserId
            && row.ContentExpiresAtUtc>clock.GetUtcNow().UtcDateTime
            && (row.SourceMessageId==BusinessInbound().Where(message=>message.ContactId==contactId).OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).FirstOrDefault()
                || row.SourceRecordId!=null && BusinessInbound().Any(message=>message.ContactId==contactId
                    && message.Id==BusinessInbound().Where(latest=>latest.ContactId==contactId).OrderByDescending(latest=>latest.InboundSequence).ThenByDescending(latest=>latest.Id).Select(latest=>(Guid?)latest.Id).FirstOrDefault()
                    && message.Kind==WhatsAppMessageKind.FlowReply && message.ProcessedAtUtc!=null && message.FlowCaptureState==WhatsAppFlowCaptureState.Completed && message.FlowRecordId==row.SourceRecordId))
         select row;
    public async Task<WhatsAppAssistantSourceRow?> FindSourceAsync(Guid contactId,Guid sourceMessageId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        return await ResolveAsync(await LoadSourceRows(Sources(days).Where(message=>message.ContactId==contactId && message.Id==sourceMessageId),days).SingleOrDefaultAsync(ct),ct);
    }
    public async Task<WhatsAppAssistantChoiceRow?> FindLatestChoiceAsync(Guid contactId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var latest=BusinessInbound().Where(message=>message.ContactId==contactId).OrderByDescending(message=>message.InboundSequence)
            .ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).Take(1);
        return await BusinessInbound().Where(message=>message.ContactId==contactId && latest.Contains(message.Id)
                && message.Kind==WhatsAppMessageKind.ButtonReply && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null
                && message.OccurredAtUtc>clock.GetUtcNow().UtcDateTime.AddDays(-days)
                && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantReplyCodec.Prefix+"%"))
            .Select(message=>new WhatsAppAssistantChoiceRow(message.Id,message.WaMessageId,message.ReplyId!,message.OccurredAtUtc)).SingleOrDefaultAsync(ct);
    }
    // AB-350: the taps that ask to create (or to review an import) keep their turn when a later message arrives, for a day, while
    // the reply can still go out. Its predicate fits IX_WhatsAppMessages_PendingTaps. AB-338 (rule 4): so do the three buttons of a
    // load's summary, which is resolved and marked before the message that follows it.
    private IQueryable<WhatsAppMessage> CreationTaps(DateTime nowUtc)=>BusinessInbound().Where(message=>message.Kind==WhatsAppMessageKind.ButtonReply
        && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null && message.OccurredAtUtc>nowUtc.AddDays(-1) && message.ReplyId!=null
        && (EF.Functions.Like(message.ReplyId,WhatsAppAssistantAuthoringReplyCodec.Prefix+"%:"+WhatsAppAssistantAuthoringReplyCodec.Create)
            || EF.Functions.Like(message.ReplyId,WhatsAppAssistantAuthoringReplyCodec.Prefix+"%:"+WhatsAppAssistantAuthoringReplyCodec.Review)
            || EF.Functions.Like(message.ReplyId,WhatsAppAssistantSupportReplyCodec.Prefix+"%:"+WhatsAppAssistantSupportReplyCodec.Create)
            || EF.Functions.Like(message.ReplyId,WhatsAppConversationalLoadReplyCodec.Prefix+"%")));
    public Task<WhatsAppAssistantChoiceRow?> FindPendingAuthoringTapAsync(Guid contactId,CancellationToken ct)=>
        FindPendingTapAsync(contactId,WhatsAppAssistantAuthoringReplyCodec.Prefix,null,ct);
    public Task<WhatsAppAssistantChoiceRow?> FindPendingSupportTapAsync(Guid contactId,CancellationToken ct)=>
        FindPendingTapAsync(contactId,WhatsAppAssistantSupportReplyCodec.Prefix,WhatsAppAssistantSupportReplyCodec.KindPrefix,ct);
    // AB-338: with the assistant, a tap on a load's summary waits for the turn before it: an interpretation in course, or the latest
    // message before the tap still unattended and not taken by any turn (a burst can take it with a later one). What that turn changes
    // makes the tap an old one; what follows the tap waits for it.
    public async Task<WhatsAppAssistantChoiceRow?> FindPendingConversationalLoadTapAsync(Guid contactId,CancellationToken ct)
    {
        if(await FindPendingTapAsync(contactId,WhatsAppConversationalLoadReplyCodec.Prefix,null,ct) is not {} tap) return null;
        var days=await RetentionDaysAsync(ct);
        var nowUtc=clock.GetUtcNow().UtcDateTime;
        var sequence=await BusinessInbound().Where(message=>message.Id==tap.Id).Select(message=>message.InboundSequence).SingleAsync(ct);
        var before=ConversationInbound().Where(message=>message.ContactId==contactId && message.InboundSequence<sequence);
        var latest=before.OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).Take(1);
        var waits=await db.Set<WhatsAppContact>().AsNoTracking().AnyAsync(contact=>contact.Id==contactId && contact.Mode==WhatsAppConversationMode.Assistant
            && (PendingReferences(nowUtc).Any(row=>row.ContactId==contactId && row.Kind==WhatsAppAssistantRequestKind.Automatic
                    && before.Any(source=>source.Id==row.SourceMessageId))
                || UnattendedLoadFiles(days).Any(file=>file.ContactId==contactId && file.InboundSequence<sequence)
                || Sources(days).Any(source=>source.ContactId==contactId && latest.Contains(source.Id) && source.Kind!=WhatsAppMessageKind.FlowReply
                    && source.AssistantProcessedAtUtc==null
                    && !References().Any(row=>row.ContactId==contactId && row.Kind==WhatsAppAssistantRequestKind.Automatic
                        && BusinessInbound().Any(taken=>taken.Id==row.SourceMessageId && taken.InboundSequence>=source.InboundSequence)))),ct);
        return waits?null:tap;
    }
    // The oldest first: the newest business inbound, or one of the creation taps a later message left behind. A creation tap of
    // either kind still waiting goes before anything after it, so authoring and support keep one order.
    private async Task<WhatsAppAssistantChoiceRow?> FindPendingTapAsync(Guid contactId,string prefix,string? otherPrefix,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var nowUtc=clock.GetUtcNow().UtcDateTime;
        var latest=BusinessInbound().Where(message=>message.ContactId==contactId).OrderByDescending(message=>message.InboundSequence)
            .ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).Take(1);
        var pattern=prefix+"%";
        var otherPattern=(otherPrefix??prefix)+"%";
        return await BusinessInbound().Where(message=>message.ContactId==contactId
                && message.Kind==WhatsAppMessageKind.ButtonReply && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null
                && message.OccurredAtUtc>nowUtc.AddDays(-days)
                && message.ReplyId!=null && (EF.Functions.Like(message.ReplyId,pattern) || EF.Functions.Like(message.ReplyId,otherPattern))
                && (latest.Contains(message.Id) || CreationTaps(nowUtc).Any(tap=>tap.Id==message.Id))
                && !CreationTaps(nowUtc).Any(older=>older.ContactId==contactId && older.InboundSequence<message.InboundSequence))
            .OrderBy(message=>message.InboundSequence).ThenBy(message=>message.Id)
            .Select(message=>new WhatsAppAssistantChoiceRow(message.Id,message.WaMessageId,message.ReplyId!,message.OccurredAtUtc)).FirstOrDefaultAsync(ct);
    }
    // Task 9 of the documents: the read document a reference carries, by its message, whatever pairs with it now.
    public async Task<WhatsAppAssistantDocumentRow?> FindDocumentAsync(Guid contactId,Guid messageId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        return await BusinessInbound().Where(message=>message.ContactId==contactId && message.Id==messageId && message.Kind==WhatsAppMessageKind.ReceivedDocument
                && message.DocumentState==WhatsAppDocumentState.Read && message.DocumentStorageKey!=null && message.DocumentSize!=null
                && message.DocumentCopySha256!=null && message.DocumentReadingJson!=null
                && message.OccurredAtUtc>clock.GetUtcNow().UtcDateTime.AddDays(-days))
            .Select(message=>new WhatsAppAssistantDocumentRow(message.Id,message.DocumentStorageKey!,OrEmpty(message.DocumentFileName),message.DocumentSize!.Value,
                message.DocumentCopySha256!,message.DocumentPages,message.OccurredAtUtc.AddDays(days),OrEmpty(message.DocumentReadingJson))
                {ReceivedAtUtc=message.OccurredAtUtc}).SingleOrDefaultAsync(ct);
    }
    // Review of task 9: a tap on a document question changes something only in the person's automatic conversation with the question's
    // link, before its content expires, and once: another tap on the same question that got its own reference already answered it.
    public async Task<WhatsAppAssistantDocumentTapState> FindDocumentTapStateAsync(WhatsAppAssistantReferenceRow question,Guid tapId,DateTime nowUtc,CancellationToken ct)
    {
        var open=question.ContentExpiresAtUtc>nowUtc && await db.Set<WhatsAppContact>().AsNoTracking().AnyAsync(contact=>contact.Id==question.ContactId
            && contact.Mode==WhatsAppConversationMode.Assistant && contact.WaId!=null && contact.UserId==question.SubjectUserId
            && contact.LinkRevision==question.LinkRevision,ct);
        if(!open) return WhatsAppAssistantDocumentTapState.Closed;
        var prefix=WhatsAppAssistantDocumentReplyCodec.Prefix+question.RequestId.ToString("N")+":";
        // Closing task 9: only a tap whose choice was applied answered it: one that continues the operation, or one whose reply went out
        // naming the question's proposal. What could not be applied («ya cambió», the team has it, it could not be prepared) names its own
        // reference as the proposal, and a reply that could not be accepted is Blocked: neither closes the question.
        var answered=await (from reference in References()
                join tap in BusinessInbound() on reference.SourceMessageId equals tap.Id
                where reference.ContactId==question.ContactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic && tap.Id!=tapId
                    && tap.Kind==WhatsAppMessageKind.ButtonReply && tap.ReplyId!=null && tap.ReplyId.StartsWith(prefix)
                    && (reference.PreviousRequestId!=null || reference.State==WhatsAppAssistantRequestState.Sent && reference.ProposalId!=reference.RequestId)
                select reference.Id).AnyAsync(ct);
        return answered?WhatsAppAssistantDocumentTapState.Answered:WhatsAppAssistantDocumentTapState.Open;
    }
    // Task 9: the latest inbound, only if it is a tap on an option of a document question not yet attended.
    public async Task<WhatsAppAssistantChoiceRow?> FindLatestDocumentTapAsync(Guid contactId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var latest=BusinessInbound().Where(message=>message.ContactId==contactId).OrderByDescending(message=>message.InboundSequence)
            .ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).Take(1);
        return await BusinessInbound().Where(message=>message.ContactId==contactId && latest.Contains(message.Id)
                && message.Kind==WhatsAppMessageKind.ButtonReply && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null
                && message.OccurredAtUtc>clock.GetUtcNow().UtcDateTime.AddDays(-days)
                && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantDocumentReplyCodec.Prefix+"%"))
            .Select(message=>new WhatsAppAssistantChoiceRow(message.Id,message.WaMessageId,message.ReplyId!,message.OccurredAtUtc)).SingleOrDefaultAsync(ct);
    }
    // Task 9: the operation of the latest document question (its own outgoing with options of a document), the only one whose options count.
    // The options are JSON, read here: of the latest questions that carry a document, the first whose options are a document's.
    public async Task<Guid?> FindLatestDocumentRequestAsync(Guid contactId,CancellationToken ct)
    {
        var questions=await (from reference in References()
             join outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking() on reference.OutgoingId equals outgoing.Id
             where reference.ContactId==contactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic && reference.AttachmentMessageId!=null
                && (outgoing.Kind==WhatsAppOutgoingMessageKind.QuickReplies || outgoing.Kind==WhatsAppOutgoingMessageKind.List)
                && outgoing.Origin==WhatsAppMessageOrigin.Assistant && outgoing.QuickRepliesJson!=null
             orderby reference.CreatedAtUtc descending,reference.Id descending
             select new { reference.RequestId, outgoing.QuickRepliesJson }).Take(20).ToListAsync(ct);
        // H16: what the key ring no longer opens reads as null.
        return questions.FirstOrDefault(question=>question.QuickRepliesJson?.Contains(WhatsAppAssistantDocumentReplyCodec.Prefix,StringComparison.Ordinal)==true)?.RequestId;
    }
    public async Task<WhatsAppAssistantChoiceRow?> FindLatestCaseTapAsync(Guid contactId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var latest=BusinessInbound().Where(message=>message.ContactId==contactId).OrderByDescending(message=>message.InboundSequence)
            .ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).Take(1);
        return await BusinessInbound().Where(message=>message.ContactId==contactId && latest.Contains(message.Id)
                && message.Kind==WhatsAppMessageKind.ButtonReply && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null
                && message.OccurredAtUtc>clock.GetUtcNow().UtcDateTime.AddDays(-days)
                && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppAssistantCaseButtonCodec.Prefix+"%"))
            .Select(message=>new WhatsAppAssistantChoiceRow(message.Id,message.WaMessageId,message.ReplyId!,message.OccurredAtUtc)).SingleOrDefaultAsync(ct);
    }
    // Only authoring buttons name a summary. Include the operation in the prefix so an option title cannot match it.
    public async Task<Guid?> FindLatestAuthoringRequestAsync(Guid contactId,CancellationToken ct)
    {
        // Buttons are encrypted. Keep reading bounded batches until the first authoring summary, even across tied timestamps.
        const int batchSize = 20;
        var candidates = from reference in References()
             join outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking() on reference.OutgoingId equals outgoing.Id
             where reference.ContactId==contactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic
                && outgoing.Kind==WhatsAppOutgoingMessageKind.QuickReplies && outgoing.Origin==WhatsAppMessageOrigin.Assistant
                && outgoing.AssistantReplyJson==null
             select new { reference.CreatedAtUtc, reference.Id, reference.RequestId, outgoing.QuickRepliesJson };
        var remaining = candidates;
        while (true)
        {
            var batch = await remaining.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
                .Take(batchSize).ToListAsync(ct);
            foreach (var row in batch)
            {
                // Unreadable buttons (ADR 0030) may belong to a newer summary. Never fall back to an older one.
                if (row.QuickRepliesJson is null) return null;
                if (row.QuickRepliesJson.Contains(WhatsAppAssistantAuthoringReplyCodec.Prefix + row.RequestId.ToString("N") + ":",
                    StringComparison.Ordinal)) return row.RequestId;
            }
            if (batch.Count < batchSize) return null;

            var last = batch[^1];
            remaining = candidates.Where(row => row.CreatedAtUtc < last.CreatedAtUtc
                || (row.CreatedAtUtc == last.CreatedAtUtc && row.Id.CompareTo(last.Id) < 0));
        }
    }
    public async Task<Guid?> FindLatestSupportRequestAsync(Guid contactId,CancellationToken ct)
    {
        var latest=await (from reference in References()
             join outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking() on reference.OutgoingId equals outgoing.Id
             where reference.ContactId==contactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic
                && outgoing.Kind==WhatsAppOutgoingMessageKind.QuickReplies && outgoing.Origin==WhatsAppMessageOrigin.Assistant
                && outgoing.QuickRepliesJson!=null
             orderby reference.CreatedAtUtc descending,reference.Id descending
             select new {reference.RequestId,outgoing.QuickRepliesJson}).Take(20).ToListAsync(ct);
        return latest.FirstOrDefault(row=>row.QuickRepliesJson?.Contains(WhatsAppAssistantSupportReplyCodec.Prefix,StringComparison.Ordinal)==true)?.RequestId;
    }

    public async Task<IReadOnlyList<WhatsAppSupportPhotoRow>> ListSupportPhotosAsync(
        Guid contactId,
        Guid requestId,
        Guid sourceMessageId,
        Guid? previousRequestId,
        CancellationToken ct)
    {
        var anchorIds=new List<Guid> { sourceMessageId };
        var visited=new HashSet<Guid> { requestId };
        var cursor=previousRequestId;
        while(cursor is {} prior && visited.Add(prior) && visited.Count<=20)
        {
            var step=await References()
                .Where(row=>row.ContactId==contactId && row.RequestId==prior)
                .Select(row=>new { row.SourceMessageId, row.PreviousRequestId })
                .SingleOrDefaultAsync(ct);
            if(step is null) break;
            anchorIds.Add(step.SourceMessageId);
            cursor=step.PreviousRequestId;
        }
        anchorIds.Reverse();

        var anchors=await BusinessInbound()
            .Where(message=>message.ContactId==contactId && anchorIds.Contains(message.Id))
            .Select(message=>new { message.Id, message.InboundSequence, message.OccurredAtUtc })
            .ToListAsync(ct);
        if(anchors.Count==0) return [];

        var cutoffUtc=clock.GetUtcNow().UtcDateTime.AddDays(-await RetentionDaysAsync(ct));
        var minUtc=anchors.Min(anchor=>anchor.OccurredAtUtc)-WhatsAppAssistantSourcePolicy.PairingWindow;
        var maxUtc=anchors.Max(anchor=>anchor.OccurredAtUtc)+WhatsAppAssistantSourcePolicy.PairingWindow;
        var windowMessages=await BusinessInbound()
            .Where(message=>message.ContactId==contactId && message.OccurredAtUtc>=minUtc && message.OccurredAtUtc<=maxUtc)
            .OrderBy(message=>message.InboundSequence).ThenBy(message=>message.Id)
            .Select(message=>new
            {
                message.Id,
                message.InboundSequence,
                message.OccurredAtUtc,
                message.Kind,
                HasBody=message.Body!=null,
                message.DocumentState,
                message.DocumentStorageKey,
                message.DocumentSize,
                message.DocumentCopySha256,
            })
            .ToListAsync(ct);
        var assistantOutgoingUtc=await db.Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(outgoing=>outgoing.ContactId==contactId && outgoing.Origin==WhatsAppMessageOrigin.Assistant
                && outgoing.State!=WhatsAppOutgoingMessageState.Failed
                && outgoing.RequestedAtUtc>=minUtc && outgoing.RequestedAtUtc<=maxUtc)
            .Select(outgoing=>outgoing.RequestedAtUtc)
            .ToListAsync(ct);

        bool HasReplyBetween(DateTime a, DateTime b)
        {
            var start=a<b?a:b;
            var end=a<b?b:a;
            return assistantOutgoingUtc.Any(at=>at>start && at<end);
        }

        var collected=new List<(long Sequence, WhatsAppSupportPhotoRow Row)>();
        var seenIds=new HashSet<Guid>();
        foreach(var anchorId in anchorIds)
        {
            var anchorIndex=windowMessages.FindIndex(item=>item.Id==anchorId);
            if(anchorIndex<0) continue;
            var anchor=windowMessages[anchorIndex];

            void TryCollect(int index)
            {
                var candidate=windowMessages[index];
                if(candidate.OccurredAtUtc<=cutoffUtc
                    || candidate.Kind!=WhatsAppMessageKind.ReceivedDocument
                    || candidate.DocumentState is not (WhatsAppDocumentState.Stored or WhatsAppDocumentState.Read)
                    || candidate.DocumentStorageKey is not {} key
                    || !(key.EndsWith(".jpg",StringComparison.Ordinal) || key.EndsWith(".png",StringComparison.Ordinal))
                    || candidate.DocumentSize is not {} size
                    || candidate.DocumentCopySha256 is not {} sha)
                    return;
                if(seenIds.Add(candidate.Id))
                    collected.Add((candidate.InboundSequence, new(candidate.Id, key, size, sha)));
            }

            TryCollect(anchorIndex);
            for(var back=anchorIndex-1;back>=0;back--)
            {
                var item=windowMessages[back];
                if(anchor.OccurredAtUtc-item.OccurredAtUtc>=WhatsAppAssistantSourcePolicy.PairingWindow
                    || item.Kind!=WhatsAppMessageKind.ReceivedDocument
                    || item.HasBody
                    || HasReplyBetween(item.OccurredAtUtc,anchor.OccurredAtUtc))
                    break;
                TryCollect(back);
            }
            for(var forward=anchorIndex+1;forward<windowMessages.Count;forward++)
            {
                var item=windowMessages[forward];
                if(item.OccurredAtUtc-anchor.OccurredAtUtc>=WhatsAppAssistantSourcePolicy.PairingWindow
                    || item.Kind!=WhatsAppMessageKind.ReceivedDocument
                    || item.HasBody
                    || HasReplyBetween(anchor.OccurredAtUtc,item.OccurredAtUtc))
                    break;
                TryCollect(forward);
            }
        }

        return [.. collected.OrderBy(item=>item.Sequence).Select(item=>item.Row)];
    }
    // A spreadsheet's rejection answers with a fixed text that names its own request as the proposal: it is no turn of the conversation.
    public Task<Guid?> FindChangeRequestAsync(Guid contactId,CancellationToken ct)=>
        References().Where(reference=>reference.ContactId==contactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic
                && reference.ProposalId!=reference.RequestId)
            .OrderByDescending(reference=>reference.CreatedAtUtc).ThenByDescending(reference=>reference.Id)
            .Select(reference=>reference.ChangeRequestId).FirstOrDefaultAsync(ct);
    private static IQueryable<WhatsAppMessage> CurrentSourceMessages(IQueryable<WhatsAppMessage> messages)
    {
        var latest=messages.OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Take(1);
        return from recent in latest
            from source in messages
            where recent.Kind==WhatsAppMessageKind.FlowReply && recent.ProcessedAtUtc!=null && recent.FlowCaptureState==WhatsAppFlowCaptureState.Completed && recent.FlowRecordId!=null
                ? source.Id==messages.Where(first=>first.Kind==WhatsAppMessageKind.FlowReply && first.ProcessedAtUtc!=null
                    && first.FlowCaptureState==WhatsAppFlowCaptureState.Completed && first.FlowRecordId==recent.FlowRecordId)
                    .OrderBy(first=>first.InboundSequence).ThenBy(first=>first.Id).Select(first=>(Guid?)first.Id).FirstOrDefault()
                : source.Id==recent.Id
            select source;
    }
    // AB-338, E5: the files of an active load that arrived for it and still wait for the assistant (or whose own turn is in course),
    // oldest first by InboundSequence, so a burst of photos or a photo followed by another message never loses an earlier file.
    private IQueryable<WhatsAppMessage> UnattendedLoadFiles(int days)=>
        from message in Sources(days)
        join load in ActiveLoads() on message.ContactId equals load.ContactId
        where message.Kind==WhatsAppMessageKind.ReceivedDocument && message.AssistantProcessedAtUtc==null
            && message.OccurredAtUtc>=load.CreatedAtUtc.AddSeconds(-1)
            && !References().Any(started=>started.ContactId==message.ContactId && started.Kind==WhatsAppAssistantRequestKind.Automatic
                && started.DefinitionId!=null
                && BusinessInbound().Any(trigger=>trigger.Id==started.SourceMessageId && trigger.InboundSequence>=message.InboundSequence))
            && !References().Any(done=>done.ContactId==message.ContactId && done.Kind==WhatsAppAssistantRequestKind.Automatic
                && done.State!=WhatsAppAssistantRequestState.Pending
                && (done.SourceMessageId==message.Id || done.AttachmentMessageId==message.Id))
        orderby message.InboundSequence,message.Id
        select message;
    // AB-338, E4: a tap on an option of a load's missing question waits behind any earlier unanswered non-tap source message (such as a
    // burst of text waiting for quiet or an interpretation in course), so the earlier text is interpreted first and never lost.
    private IQueryable<WhatsAppMessage> UnattendedNonAnswerSources(int days)=>
        from message in Sources(days)
        where !(message.Kind==WhatsAppMessageKind.ButtonReply && message.ReplyId!=null
                && EF.Functions.Like(message.ReplyId,WhatsAppConversationalLoadReplyCodec.AnswerPrefix+"%"))
            && message.Kind!=WhatsAppMessageKind.FlowReply && message.AssistantProcessedAtUtc==null
            && !db.Set<WhatsAppOutgoingMessage>().AsNoTracking().Any(outgoing=>outgoing.ContactId==message.ContactId
                && outgoing.State!=WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc>=message.OccurredAtUtc)
            && !References().Any(done=>done.ContactId==message.ContactId && done.Kind==WhatsAppAssistantRequestKind.Automatic
                && done.State!=WhatsAppAssistantRequestState.Pending
                && (done.SourceMessageId==message.Id
                    || BusinessInbound().Any(later=>later.ContactId==message.ContactId && later.Id==done.SourceMessageId
                        && !(later.Kind==WhatsAppMessageKind.ButtonReply && later.ReplyId!=null
                            && EF.Functions.Like(later.ReplyId,WhatsAppConversationalLoadReplyCodec.AnswerPrefix+"%"))
                        && later.InboundSequence>=message.InboundSequence)))
        select message;
    private IQueryable<WhatsAppMessage> EffectiveConversationInbound(int days)=>
        ConversationInbound().Where(message=>!(message.Kind==WhatsAppMessageKind.ButtonReply
            && message.ReplyId!=null && EF.Functions.Like(message.ReplyId,WhatsAppConversationalLoadReplyCodec.AnswerPrefix+"%")
            && UnattendedNonAnswerSources(days).Any(earlier=>earlier.ContactId==message.ContactId
                && earlier.InboundSequence<message.InboundSequence)));
    public async Task<WhatsAppAssistantSourceRow?> FindLatestSourceAsync(Guid contactId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var loadFileId=await UnattendedLoadFiles(days).Where(message=>message.ContactId==contactId)
            .Select(message=>(Guid?)message.Id).FirstOrDefaultAsync(ct);
        if(loadFileId is {} fileId)
            return await ResolveAsync(await LoadSourceRows(Sources(days).Where(message=>message.ContactId==contactId && message.Id==fileId),days).SingleOrDefaultAsync(ct),ct);
        // H5: a message that is never a source (a sticker or a video, a place, a contact, a reaction or a notice of WhatsApp) is no turn,
        // so it neither replaces the request in course nor keeps it from handing off.
        var latest=CurrentSourceMessages(EffectiveConversationInbound(days).Where(message=>message.ContactId==contactId && message.Kind!=WhatsAppMessageKind.Media
            && message.Kind!=WhatsAppMessageKind.Location && message.Kind!=WhatsAppMessageKind.Contact && message.Kind!=WhatsAppMessageKind.Other
            && message.Kind!=WhatsAppMessageKind.System)).Select(message=>message.Id);
        return await ResolveAsync(await LoadSourceRows(Sources(days).Where(message=>message.ContactId==contactId && latest.Contains(message.Id)),days).SingleOrDefaultAsync(ct),ct);
    }
    public async Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded,int limit,DateTime nowUtc,CancellationToken ct)=>
        await PendingContactRows(excluded,limit,nowUtc,await RetentionDaysAsync(ct)).ToListAsync(ct);
    // ADR 0039: the contact of an engine operation of the channel: a reference by its request, or the normalization of an audio or the
    // reading of a document by theirs (each one a unique filtered index).
    public async Task<Guid?> FindOperationContactAsync(Guid requestId,CancellationToken ct)=>
        await References().Where(row=>row.RequestId==requestId).Select(row=>(Guid?)row.ContactId).FirstOrDefaultAsync(ct)
        ?? await db.Set<WhatsAppMessage>().AsNoTracking().Where(message=>message.AudioRequestId==requestId || message.DocumentRequestId==requestId)
            .Select(message=>message.ContactId).FirstOrDefaultAsync(ct);
    // ADR 0039: the latest source of an Assistant chat that waits for its turn, as the scan finds it (PendingContactRows): unprocessed and
    // without its automatic reference. Taps and captures are answered in the round that finds them, so they do not count here.
    public async Task<DateTime?> FindWaitingSourceAsync(Guid contactId,CancellationToken ct)
    {
        var days=await RetentionDaysAsync(ct);
        var loadFileUtc=await (from contact in db.Set<WhatsAppContact>().AsNoTracking()
            from file in UnattendedLoadFiles(days)
            where contact.Id==contactId && contact.Mode==WhatsAppConversationMode.Assistant && file.ContactId==contactId
                && !References().Any(row=>row.ContactId==contactId && row.SourceMessageId==file.Id && row.Kind==WhatsAppAssistantRequestKind.Automatic)
            orderby file.InboundSequence,file.Id
            select (DateTime?)file.OccurredAtUtc).FirstOrDefaultAsync(ct);
        if(loadFileUtc is not null) return loadFileUtc;
        var latest=EffectiveConversationInbound(days).Where(message=>message.ContactId==contactId)
            .OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id);
        return await (from contact in db.Set<WhatsAppContact>().AsNoTracking()
            from source in Sources(days)
            where contact.Id==contactId && contact.Mode==WhatsAppConversationMode.Assistant && source.ContactId==contactId
                && source.Id==latest.FirstOrDefault() && source.Kind!=WhatsAppMessageKind.FlowReply && source.AssistantProcessedAtUtc==null
                && !References().Any(row=>row.ContactId==contactId && row.SourceMessageId==source.Id && row.Kind==WhatsAppAssistantRequestKind.Automatic)
            select (DateTime?)source.OccurredAtUtc).FirstOrDefaultAsync(ct);
    }
    private IQueryable<WhatsAppAssistantRequest> PendingReferences(DateTime nowUtc)=>
        References().Where(row=>row.State==WhatsAppAssistantRequestState.Pending && row.ContentExpiresAtUtc>nowUtc);
    private IQueryable<Guid> PendingContactRows(IReadOnlyCollection<Guid> excluded,int limit,DateTime nowUtc,int days)
    {
        var pending=PendingReferences(nowUtc).Select(row=>row.ContactId);
        // Closing task 9: the latest message of the conversation, as FindLatestSourceAsync takes it: a tap on a document question that was only
        // answered is no turn, so a text sent before it (whose burst still waited when the tap was answered) is found again. Unlike it, a
        // message that is never a source still ends the turn here: a text with a sticker after it is not listed as new work, so it is
        // interpreted in the round of the sticker, or not at all while the agent's burst still waits, as before.
        var automatic=from contact in db.Set<WhatsAppContact>().AsNoTracking()
            let latest=EffectiveConversationInbound(days).Where(message=>message.ContactId==contact.Id).OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).FirstOrDefault()
            where contact.Mode==WhatsAppConversationMode.Assistant && latest!=null
                && (Sources(days).Any(message=>message.Id==latest && message.Kind!=WhatsAppMessageKind.FlowReply && message.AssistantProcessedAtUtc==null)
                    || BusinessInbound().Any(message=>message.Id==latest && message.Kind==WhatsAppMessageKind.ButtonReply
                        && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null && message.ReplyId!=null
                        && EF.Functions.Like(message.ReplyId,WhatsAppAssistantReplyCodec.Prefix+"%")
                        && message.OccurredAtUtc>nowUtc.AddDays(-days))
                        && References().Any(row=>row.ContactId==contact.Id && row.Kind==WhatsAppAssistantRequestKind.Automatic
                            && row.State==WhatsAppAssistantRequestState.Ready && row.QuestionOutgoingId!=null)
                    || BusinessInbound().Any(message=>message.Id==latest && message.Kind==WhatsAppMessageKind.ButtonReply
                        && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null && message.ReplyId!=null
                        && EF.Functions.Like(message.ReplyId,WhatsAppAssistantAuthoringReplyCodec.Prefix+"%")
                        && message.OccurredAtUtc>nowUtc.AddDays(-days))
                    // Fase 7: a tap on a button of a proposed support request («Crear pedido» or «Cambiar algo»).
                    || BusinessInbound().Any(message=>message.Id==latest && message.Kind==WhatsAppMessageKind.ButtonReply
                        && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null && message.ReplyId!=null
                        && EF.Functions.Like(message.ReplyId,WhatsAppAssistantSupportReplyCodec.Prefix+"%")
                        && message.OccurredAtUtc>nowUtc.AddDays(-days))
                    // Task 9 of the documents: a tap on an option of a document question.
                    || BusinessInbound().Any(message=>message.Id==latest && message.Kind==WhatsAppMessageKind.ButtonReply
                        && message.ProcessedAtUtc!=null && message.AssistantProcessedAtUtc==null && message.ReplyId!=null
                        && EF.Functions.Like(message.ReplyId,WhatsAppAssistantDocumentReplyCodec.Prefix+"%")
                        && message.OccurredAtUtc>nowUtc.AddDays(-days)))
                && !References().Any(row=>row.ContactId==contact.Id && row.SourceMessageId==latest && row.Kind==WhatsAppAssistantRequestKind.Automatic)
            select contact.Id;
        var captured=from contact in db.Set<WhatsAppContact>().AsNoTracking()
            let latest=ConversationInbound().Where(receipt=>receipt.ContactId==contact.Id)
                .OrderByDescending(receipt=>receipt.InboundSequence).ThenByDescending(receipt=>receipt.Id).FirstOrDefault()
            from message in Sources(days)
            where latest!=null && latest.Kind==WhatsAppMessageKind.FlowReply && latest.ProcessedAtUtc!=null
                && latest.FlowCaptureState==WhatsAppFlowCaptureState.Completed && latest.FlowRecordId!=null
                && message.ContactId==contact.Id && message.Id==BusinessInbound().Where(first=>first.ContactId==contact.Id
                    && first.Kind==WhatsAppMessageKind.FlowReply && first.ProcessedAtUtc!=null
                    && first.FlowCaptureState==WhatsAppFlowCaptureState.Completed && first.FlowRecordId==latest.FlowRecordId)
                    .OrderBy(first=>first.InboundSequence).ThenBy(first=>first.Id).Select(first=>(Guid?)first.Id).FirstOrDefault()
                && message.AssistantProcessedAtUtc==null && message.FlowRecordId!=null
                && !References().Any(reference=>reference.ContactId==contact.Id && reference.SourceRecordId==message.FlowRecordId)
            select contact.Id;
        // AB-350: a creation tap that a later message left behind is still attended, also when that message is no work of its own.
        var behind=from contact in db.Set<WhatsAppContact>().AsNoTracking()
            from tap in CreationTaps(nowUtc)
            where contact.Mode==WhatsAppConversationMode.Assistant && tap.ContactId==contact.Id
            select contact.Id;
        // AB-338, E5: an earlier file of an active load still waiting behind a later message.
        var loadFiles=from contact in db.Set<WhatsAppContact>().AsNoTracking()
            from file in UnattendedLoadFiles(days)
            where contact.Mode==WhatsAppConversationMode.Assistant && file.ContactId==contact.Id
                && !References().Any(row=>row.ContactId==contact.Id && row.SourceMessageId==file.Id && row.Kind==WhatsAppAssistantRequestKind.Automatic)
            select contact.Id;
        return pending.Union(automatic).Union(captured).Union(behind).Union(loadFiles).Where(id=>!excluded.Contains(id)).OrderBy(id=>id).Take(limit);
    }
    // A load that answers a file the person sent (a document or a spreadsheet, the reference carries it) is not an offer either.
    public Task<int> CountOffersAsync(Guid contactId,DateTime fromUtc,DateTime toUtc,CancellationToken ct,Guid? excludingRequestId=null)=>
        References().CountAsync(reference=>reference.ContactId==contactId && reference.Kind==WhatsAppAssistantRequestKind.Automatic
            // Task 9c: what answers a rejected capture names its own request as the proposal, and is no offer.
            && reference.RequestId!=excludingRequestId && reference.AttachmentMessageId==null && reference.ProposalId!=reference.RequestId
            && db.Set<WhatsAppOutgoingMessage>().Any(outgoing=>
                // A summary of a form or catalog to build (its own outgoing with buttons) is not an offer (IA3-A).
                // W1-A: a send with a location opens with its request, which is the offer; its later Flow is not another one.
                // AB-338, B1: a load that starts from the proposal of a form is the offer too, by the first message that names its form.
                (outgoing.Id==reference.OutgoingId && (outgoing.Kind==WhatsAppOutgoingMessageKind.Flow || outgoing.Kind==WhatsAppOutgoingMessageKind.LocationRequest
                        || reference.DefinitionId!=null)
                    || outgoing.Id==reference.QuestionOutgoingId && outgoing.Kind==WhatsAppOutgoingMessageKind.QuickReplies)
                && outgoing.Origin==WhatsAppMessageOrigin.Assistant
                && outgoing.State!=WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc>=fromUtc && outgoing.RequestedAtUtc<toUtc),ct);
    public Task<bool> ExistsCurrentContextAsync(WhatsAppAssistantReferenceRow reference,DateTime nowUtc,CancellationToken ct)=>
        (from row in References()
         join contact in db.Set<WhatsAppContact>().AsNoTracking() on row.ContactId equals contact.Id
         where row.RequestId==reference.RequestId && row.ContactId==reference.ContactId && row.SourceMessageId==reference.SourceMessageId
            && row.State==WhatsAppAssistantRequestState.Pending && row.ContentExpiresAtUtc>nowUtc
            && row.ActorUserId==reference.ActorUserId && row.SubjectUserId==reference.SubjectUserId
            && contact.UserId==row.SubjectUserId && contact.LinkRevision==row.LinkRevision && contact.ModeRevision==row.ModeRevision
            && contact.Mode==(row.Kind==WhatsAppAssistantRequestKind.Automatic?WhatsAppConversationMode.Assistant:WhatsAppConversationMode.Manual)
            && contact.WaId!=null && contact.LastInboundAtUtc>nowUtc.AddHours(-24)
            && row.SourceMessageId==ConversationInbound().Where(message=>message.ContactId==contact.Id)
                .OrderByDescending(message=>message.InboundSequence).ThenByDescending(message=>message.Id).Select(message=>(Guid?)message.Id).FirstOrDefault()
         select row.Id).AnyAsync(ct);
    public Task<bool> ExistsCurrentLinkAsync(WhatsAppAssistantReferenceRow reference,CancellationToken ct)=>
        db.Set<WhatsAppContact>().AsNoTracking().AnyAsync(contact=>contact.Id==reference.ContactId && contact.Mode==WhatsAppConversationMode.Assistant
            && contact.WaId!=null && contact.UserId==reference.SubjectUserId && contact.LinkRevision==reference.LinkRevision,ct);
    // A spreadsheet's rejection (its fixed text names its own request as the proposal) is no offer.
    public Task<bool> ExistsUnresolvedOfferAsync(Guid contactId,Guid excludingRequestId,CancellationToken ct)=>
        db.Set<WhatsAppOutgoingMessage>().AsNoTracking().AnyAsync(outgoing=>outgoing.ContactId==contactId
            && outgoing.Origin==WhatsAppMessageOrigin.Assistant
            && (outgoing.State==WhatsAppOutgoingMessageState.Pending || outgoing.State==WhatsAppOutgoingMessageState.Sending || outgoing.State==WhatsAppOutgoingMessageState.Uncertain)
            && !References().Any(reference=>reference.RequestId==excludingRequestId
                && (reference.OutgoingId==outgoing.Id || reference.QuestionOutgoingId==outgoing.Id
                    || outgoing.FlowSessionId!=null && db.Set<WhatsAppOutgoingMessage>().Any(first=>first.Id==reference.OutgoingId && first.FlowSessionId==outgoing.FlowSessionId)))
            && !References().Any(reference=>reference.OutgoingId==outgoing.Id && reference.ProposalId==reference.RequestId),ct);
    public Task<bool> ExistsAttachmentAnswerAsync(Guid contactId,Guid attachmentMessageId,CancellationToken ct,Guid? continuing=null)=>
        References().AnyAsync(row=>row.ContactId==contactId && row.AttachmentMessageId==attachmentMessageId && row.ActionOrdinal==0
            && (continuing==null || row.PreviousRequestId==continuing) && (row.OutgoingId!=null || row.QuestionOutgoingId!=null),ct);

    // RC2-B: a decline keeps the form from going again forever, as before, or only for the last days of «Volver a ofrecer un formulario
    // rechazado» of the saved agent.
    private async Task<DateTime?> DeclinedSinceAsync(CancellationToken ct)=>
        (await db.Set<WhatsAppAssistantAgent>().AsNoTracking().Where(agent=>agent.IsMain).Select(agent=>agent.Limits).SingleOrDefaultAsync(ct))
            ?.DeclinedSinceUtc(clock.GetUtcNow().UtcDateTime);
    public async Task<bool> ExistsDeclinedAsync(Guid contactId,Guid definitionId,CancellationToken ct)
    {
        var sinceUtc=await DeclinedSinceAsync(ct);
        return await (from row in References() join contact in db.Set<WhatsAppContact>().AsNoTracking() on row.ContactId equals contact.Id
         where row.ContactId==contactId && row.SubjectUserId==contact.UserId && row.LinkRevision==contact.LinkRevision && row.DeclinedDefinitionId==definitionId
            && (sinceUtc==null || row.DecidedAtUtc>=sinceUtc)
         select row.Id).AnyAsync(ct);
    }
    public async Task<IReadOnlyList<StructuredFormOfferReference>> ListOffersAsync(Guid subjectUserId, CancellationToken ct)
    {
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-24);
        var flows = await (from outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking()
            join session in db.Set<WhatsAppFlowSession>().AsNoTracking() on outgoing.FlowSessionId equals session.Id
            join contact in db.Set<WhatsAppContact>().AsNoTracking() on session.ContactId equals contact.Id
            where contact.UserId == subjectUserId && session.UserId == subjectUserId && session.LinkRevision == contact.LinkRevision
                // W1-A: one per send: its location request, or the Flow of a send without one; its resend (W3) is not another offer.
                && (outgoing.Kind == WhatsAppOutgoingMessageKind.Flow && session.LocationState == WhatsAppFlowLocationState.None && !outgoing.IsResend
                    || outgoing.Kind == WhatsAppOutgoingMessageKind.LocationRequest) && outgoing.State != WhatsAppOutgoingMessageState.Failed
                && outgoing.RequestedAtUtc >= sinceUtc
            orderby outgoing.RequestedAtUtc descending, outgoing.Id descending
            select new { OutgoingId = outgoing.Id, outgoing.RequestedAtUtc, outgoing.RequestId, session.DefinitionId,
                session.VersionId, session.NameJson, session.Culture }).Take(20).ToListAsync(ct);
        var questions = await QuestionRows(subjectUserId, sinceUtc).Take(20).ToListAsync(ct);
        var flowOffers = flows.Select(row => (row.RequestedAtUtc, row.OutgoingId, Index: 0,
            Offer: new StructuredFormOfferReference(row.RequestId, row.DefinitionId, row.VersionId,
                JsonSerializer.Deserialize<Dictionary<string, string>>(row.NameJson, JsonSerializerOptions.Web)![row.Culture])));
        var quickOffers = questions.SelectMany(row => ReadQuickReplies(row.RequestId, row.QuickRepliesJson)
            .Select((offer, index) => (row.RequestedAtUtc, row.OutgoingId, Index: index, Offer: offer)));
        return flowOffers.Concat(quickOffers).OrderByDescending(row => row.RequestedAtUtc).ThenByDescending(row => row.OutgoingId)
            .ThenBy(row => row.Index).Take(20).Select(row => row.Offer).ToArray();
    }

    public async Task<IReadOnlyList<Guid>> ListDeclinedDefinitionIdsAsync(Guid subjectUserId,
        IReadOnlyCollection<Guid> definitionIds, CancellationToken ct)
    {
        if (definitionIds.Count == 0) return [];
        var sinceUtc = await DeclinedSinceAsync(ct);
        return await (from reference in References()
            join contact in db.Set<WhatsAppContact>().AsNoTracking() on reference.ContactId equals contact.Id
            where contact.UserId == subjectUserId && reference.SubjectUserId == subjectUserId
                && reference.LinkRevision == contact.LinkRevision && reference.DeclinedDefinitionId != null
                && definitionIds.Contains(reference.DeclinedDefinitionId.Value)
                && (sinceUtc == null || reference.DecidedAtUtc >= sinceUtc)
            select reference.DeclinedDefinitionId!.Value).Distinct().OrderBy(id => id).ToArrayAsync(ct);
    }
    private IQueryable<QuickOfferRow> QuestionRows(Guid subjectUserId, DateTime sinceUtc) =>
        from reference in References()
        join outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking() on reference.QuestionOutgoingId equals outgoing.Id
        join contact in db.Set<WhatsAppContact>().AsNoTracking() on reference.ContactId equals contact.Id
        where reference.SubjectUserId==subjectUserId && contact.UserId==subjectUserId && reference.LinkRevision==contact.LinkRevision
            && outgoing.ContactId==contact.Id && outgoing.Kind==WhatsAppOutgoingMessageKind.QuickReplies
            && outgoing.Origin==WhatsAppMessageOrigin.Assistant && outgoing.State!=WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc >= sinceUtc
            // H16: a question whose buttons the migration emptied is no offer.
            && outgoing.QuickRepliesJson!=null
        orderby outgoing.RequestedAtUtc descending,outgoing.Id descending
        select new QuickOfferRow(outgoing.Id,contact.Id,reference.RequestId,outgoing.RequestedAtUtc,outgoing.QuickRepliesJson!);

    internal static StructuredFormOfferReference[] ReadQuickReplies(Guid requestId,string? json)
    {
        // H16: buttons the key ring no longer opens read as null, as corrupt ones.
        if(json is null) throw new InvalidOperationException("The stored assistant question has no options.");
        WhatsAppOutgoingQuickReply[] replies;
        try { replies=JsonSerializer.Deserialize<WhatsAppOutgoingQuickReply[]>(json,JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("The stored assistant question has no options."); }
        catch(JsonException exception) { throw new InvalidOperationException("The stored assistant question is invalid.",exception); }
        if(replies.Length is <2 or >3) throw new InvalidOperationException("The stored assistant question has an invalid option count.");
        var offers=new StructuredFormOfferReference[replies.Length]; var definitions=new HashSet<Guid>();
        for(var index=0;index<replies.Length;index++)
        {
            var reply=replies[index];
            if(reply is null || !WhatsAppAssistantReplyCodec.TryParse(reply.Id,out var observedRequest,out var definitionId,out var versionId)
                || observedRequest!=requestId || string.IsNullOrWhiteSpace(reply.Title) || reply.Title.Length>20
                || reply.DefinitionRevision<=0 || !definitions.Add(definitionId))
                throw new InvalidOperationException("The stored assistant question contains an invalid option.");
            offers[index]=new(requestId,definitionId,versionId,reply.Title);
        }
        return offers;
    }

    private sealed record QuickOfferRow(Guid OutgoingId,Guid ContactId,Guid RequestId,DateTime RequestedAtUtc,string QuickRepliesJson);

    public Task<WhatsAppOutgoingMessageRow?> FindOutgoingAsync(Guid contactId,Guid requestId,CancellationToken ct)=>
        (from reference in References()
         join outgoing in db.Set<WhatsAppOutgoingMessage>().AsNoTracking() on reference.OutgoingId equals outgoing.Id
         where reference.ContactId==contactId && reference.RequestId==requestId
         select new WhatsAppOutgoingMessageRow(outgoing.Id,outgoing.RequestId,outgoing.OperatorUserId,outgoing.Body,outgoing.RequestedAtUtc,outgoing.State,outgoing.WaMessageId,outgoing.Kind,
            outgoing.FlowSession==null?null:new WhatsAppFormPresentationRow(outgoing.FlowSession.DefinitionId,outgoing.FlowSession.VersionId,outgoing.FlowSession.VersionNumber,outgoing.FlowSession.NameJson,outgoing.FlowSession.Culture),outgoing.Origin)
         { Assistant = outgoing.FlowSession != null && outgoing.FlowSession.ProtectedAssistantContent != null && outgoing.FlowSession.AssistantContentExpiresAtUtc != null
                    ? new WhatsAppAssistantPresentationRow(outgoing.FlowSession.Id,outgoing.FlowSession.ContactId,outgoing.FlowSession.UserId,outgoing.FlowSession.VersionId,outgoing.FlowSession.ProtectedAssistantContent,outgoing.FlowSession.AssistantContentExpiresAtUtc.Value) : null, QuickRepliesJson = outgoing.QuickRepliesJson }).SingleOrDefaultAsync(ct);
}
