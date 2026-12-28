using System.Text.Json;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantService(WhatsAppAssistantAccessPolicy access,WhatsAppAssistantSuggestionPolicy policy,
    IWhatsAppAssistantRepository requests,IWhatsAppConversationRepository conversations,IUnitOfWork unitOfWork,
    IMessageOutbox outbox,WhatsAppAssistantAcceptancePolicy acceptance,ILogger<WhatsAppAssistantService> logger) : IWhatsAppAssistantService
{
    public Task<Result<WhatsAppAssistantSuggestionResponse>> RequestAsync(RequestWhatsAppAssistantSuggestionRequest request,CancellationToken ct)=>
        OperationLog.RunAsync<Result<WhatsAppAssistantSuggestionResponse>>(logger,"RequestWhatsAppAssistantSuggestion",()=>RequestCoreAsync(request,ct));

    private async Task<Result<WhatsAppAssistantSuggestionResponse>> RequestCoreAsync(RequestWhatsAppAssistantSuggestionRequest request, CancellationToken ct)
    {
        var actor = await access.RequireOperatorAsync(ct);
        if (actor.IsFailure) return actor.Error;
        if (request.ContactId == Guid.Empty || request.RequestId == Guid.Empty || request.SourceMessageId == Guid.Empty || request.ExpectedModeRevision < 0)
            return WhatsAppAssistantErrors.InvalidRequest;

        WhatsAppAssistantReferenceRow? superseded = null;
        var accepted = await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var contact = await conversations.GetForUpdateAsync(request.ContactId, token);
            if (contact is null) return Result.Failure<WhatsAppAssistantReferenceRow>(WhatsAppChatErrors.NotFound);
            if (contact.Mode != WhatsAppConversationMode.Manual || contact.ModeRevision != request.ExpectedModeRevision)
                return Result.Failure<WhatsAppAssistantReferenceRow>(WhatsAppAssistantErrors.StateConflict);
            // ADR 0039: the notice is saved with the reference, and a failure discards it.
            outbox.Publish(new WhatsAppInboundPending(contact.Id));
            var source = await CurrentSourceAsync(contact.Id, request.SourceMessageId, token);
            if (source is null) return Result.Failure<WhatsAppAssistantReferenceRow>(WhatsAppAssistantErrors.StateConflict);

            var existing = source.CapturedRecordId is { } recordId
                ? await requests.GetByCapturedRecordAsync(contact.Id, recordId, token)
                : await requests.GetBySourceAsync(contact.Id, source.Id, WhatsAppAssistantRequestKind.Manual, token);
            if (existing is not null) return await ReplayAsync(contact, existing, token);
            if (await requests.GetByRequestAsync(request.RequestId, token) is not null)
                return Result.Failure<WhatsAppAssistantReferenceRow>(WhatsAppAssistantErrors.StateConflict);
            if (await requests.GetPendingAsync(contact.Id, token) is { } previous && previous.SourceMessageId != source.Id)
            {
                superseded = WhatsAppAssistantSuggestionPolicy.Reference(previous);
                previous.FinishWithoutReply(true, policy.NowUtc);
            }
            return await CreateRequestAsync(contact, source, request.RequestId, actor.Value.Id, token);
        }, CommitPolicy.OnSuccess, ct);
        if (accepted.IsFailure) return accepted.Error;
        if (superseded is not null) await policy.CancelAsync(superseded, ct);
        var view = await policy.ReadAsync(accepted.Value, ct, actor.Value.Id);
        return view.IsFailure ? view.Error : view.Value.Response;
    }

    private async Task<WhatsAppAssistantSourceRow?> CurrentSourceAsync(Guid contactId, Guid sourceMessageId, CancellationToken ct)
    {
        var source = await policy.FindLatestSourceAsync(contactId, ct);
        // A spreadsheet without a request, or a text waiting for or answered by its spreadsheet, is no source for a suggestion.
        if (source is null || source.ContentExpiresAtUtc <= policy.NowUtc || source.State != WhatsAppAssistantSourceState.Ready) return null;
        if (source.Id == sourceMessageId) return source;
        var requested = await policy.FindSourceAsync(contactId, sourceMessageId, ct);
        return source.CapturedRecordId is not null && requested?.CapturedRecordId == source.CapturedRecordId ? source : null;
    }

    private async Task<Result<WhatsAppAssistantReferenceRow>> ReplayAsync(WhatsAppContact contact, WhatsAppAssistantRequest existing, CancellationToken ct)
    {
        if (existing.Kind != WhatsAppAssistantRequestKind.Manual) return WhatsAppAssistantErrors.StateConflict;
        var reference = WhatsAppAssistantSuggestionPolicy.Reference(existing);
        return await access.RevalidateAsync(contact, reference, ct) is { } error ? Result.Failure<WhatsAppAssistantReferenceRow>(error) : Result.Success(reference);
    }

    private async Task<Result<WhatsAppAssistantReferenceRow>> CreateRequestAsync(WhatsAppContact contact, WhatsAppAssistantSourceRow source,
        Guid requestId, Guid actor, CancellationToken ct)
    {
        var captured = await access.CaptureAsync(contact, actor, ct);
        if (captured.IsFailure) return captured.Error;
        var context = captured.Value.Context;
        var hasConfiguredAssistant = true;
        if (source.CapturedRecordId is { } capturedRecord)
        {
            var configured = await policy.ListConfiguredAsync(context.SubjectUserId!.Value, context.Culture, capturedRecord, ct);
            if (configured.IsFailure) return configured.Error;
            var always = configured.Value.Candidates.FirstOrDefault(candidate => candidate.Mode == "Always");
            if (always is not null && configured.Value.SuggestionSetId is { } setId)
            {
                var configuredRow = WhatsAppAssistantRequest.CreateConfiguredManual(requestId, contact.Id, source.Id, context.SubjectUserId.Value,
                    capturedRecord, setId, always.SuggestionId, context.Culture, contact.ModeRevision, contact.LinkRevision, policy.NowUtc, source.ContentExpiresAtUtc);
                requests.Add(configuredRow);
                return WhatsAppAssistantSuggestionPolicy.Reference(configuredRow);
            }
            hasConfiguredAssistant = configured.Value.Candidates.Any(candidate => candidate.Mode == "Assistant");
            context = WhatsAppAssistantAccessPolicy.ForCapturedRecord(context, capturedRecord);
        }
        if (hasConfiguredAssistant && (await policy.GetAvailabilityAsync(ct)).State != "available")
            return WhatsAppAssistantErrors.Unavailable;
        var row = WhatsAppAssistantRequest.Create(requestId, contact.Id, source.Id, context.ActorUserId, context.SubjectUserId!.Value,
            WhatsAppAssistantRequestKind.Manual, contact.ModeRevision, contact.LinkRevision, JsonSerializer.Serialize(context, JsonSerializerOptions.Web),
            policy.NowUtc, source.ContentExpiresAtUtc);
        if (source.CapturedRecordId is { } originRecord && !row.SetCapturedSuggestion(originRecord, null, null, context.Culture, false, policy.NowUtc))
            return WhatsAppAssistantErrors.StateConflict;
        // The same request the latest source makes, with its spreadsheet when it carries one (IA, Stage 2).
        if (source.Spreadsheet is { } spreadsheet) row.CarryAttachment(spreadsheet.MessageId);
        if (!hasConfiguredAssistant) row.FinishWithoutReply(false, policy.NowUtc);
        requests.Add(row);
        return WhatsAppAssistantSuggestionPolicy.Reference(row);
    }

    public Task<Result<WhatsAppAssistantSuggestionResponse>> GetAsync(Guid contactId,Guid requestId,CancellationToken ct)=>
        OperationLog.RunAsync<Result<WhatsAppAssistantSuggestionResponse>>(logger,"GetWhatsAppAssistantSuggestion",async()=>
        {
            var actor=await access.RequireOperatorAsync(ct);if(actor.IsFailure)return actor.Error;
            var reference=await policy.FindAsync(contactId,requestId,ct);
            if(reference is null || reference.Kind!=WhatsAppAssistantRequestKind.Manual)return WhatsAppChatErrors.NotFound;
            var view=await policy.ReadAsync(reference,ct,actor.Value.Id);
            return view.IsFailure?view.Error:view.Value.Response;
        });

    public Task<Result<WhatsAppAssistantSuggestionResponse>> DiscardAsync(Guid contactId,Guid requestId,CancellationToken ct)=>
        OperationLog.RunAsync<Result<WhatsAppAssistantSuggestionResponse>>(logger,"DiscardWhatsAppAssistantSuggestion",async()=>
        {
            var actor=await access.RequireOperatorAsync(ct);if(actor.IsFailure)return actor.Error;
            var reference=await policy.FindAsync(contactId,requestId,ct);
            if(reference is null || reference.Kind!=WhatsAppAssistantRequestKind.Manual)return WhatsAppChatErrors.NotFound;
            var view=await policy.ReadAsync(reference,ct,actor.Value.Id);if(view.IsFailure)return view.Error;
            return await unitOfWork.ExecuteInTransactionAsync(async token=>
            {
                var contact=await conversations.GetForUpdateAsync(contactId,token);
                if(contact is null)return Result.Failure<WhatsAppAssistantSuggestionResponse>(WhatsAppChatErrors.NotFound);
                var row=await requests.GetByRequestAsync(requestId,token);
                if(row is null || row.ContactId!=contactId || row.Kind!=WhatsAppAssistantRequestKind.Manual)return Result.Failure<WhatsAppAssistantSuggestionResponse>(WhatsAppChatErrors.NotFound);
                if(row.State==WhatsAppAssistantRequestState.Discarded)return Result.Success(new WhatsAppAssistantSuggestionResponse(row.RequestId,row.SourceMessageId,row.State,null,null));
                if(await access.RevalidateAsync(contact,WhatsAppAssistantSuggestionPolicy.Reference(row),token) is {} error)return Result.Failure<WhatsAppAssistantSuggestionResponse>(error);
                if(view.Value.Response.State==WhatsAppAssistantRequestState.Ready && view.Value.Prefill is {} prepared)
                    row.Ready(view.Value.Operation?.Proposal?.Id,prepared.Form.DefinitionId,policy.NowUtc);
                return row.Discard(actor.Value.Id,policy.NowUtc)?Result.Success(new WhatsAppAssistantSuggestionResponse(row.RequestId,row.SourceMessageId,row.State,null,null))
                    :Result.Failure<WhatsAppAssistantSuggestionResponse>(WhatsAppAssistantErrors.StateConflict);
            },CommitPolicy.OnSuccess,ct);
        });

    public Task<Result<WhatsAppOutgoingMessageResponse>> SendAsync(SendWhatsAppAssistantSuggestionRequest request,CancellationToken ct)=>
        OperationLog.RunAsync<Result<WhatsAppOutgoingMessageResponse>>(logger,"SendWhatsAppAssistantSuggestion",()=>SendCoreAsync(request,ct));

    private async Task<Result<WhatsAppOutgoingMessageResponse>> SendCoreAsync(SendWhatsAppAssistantSuggestionRequest request,CancellationToken ct)
    {
        var actor=await access.RequireOperatorAsync(ct);if(actor.IsFailure)return actor.Error;
        if(request.ContactId==Guid.Empty || request.SuggestionRequestId==Guid.Empty || request.RequestId==Guid.Empty || request.IncludedFieldIds is null
            || request.IncludedFieldIds.Distinct().Count()!=request.IncludedFieldIds.Count) return WhatsAppAssistantErrors.InvalidRequest;
        var reference=await policy.FindAsync(request.ContactId,request.SuggestionRequestId,ct);
        if(reference is null || reference.Kind!=WhatsAppAssistantRequestKind.Manual)return WhatsAppChatErrors.NotFound;
        var view=await policy.ReadAsync(reference,ct,actor.Value.Id);if(view.IsFailure)return view.Error;
        if(view.Value.Response is {State:WhatsAppAssistantRequestState.Sent,Outgoing:{} sent})return sent;
        if(view.Value.Response.State!=WhatsAppAssistantRequestState.Ready || view.Value.Prefill is not {} preview)return WhatsAppAssistantErrors.StateConflict;
        if(request.IncludedFieldIds.Any(id=>!preview.Fields.Any(field=>field.FieldId==id)))return WhatsAppAssistantErrors.InvalidRequest;
        var resolved=await acceptance.ResolveAsync(request.ContactId,view.Value,actor.Value.Id,ct);if(resolved.IsFailure)return resolved.Error;
        return await unitOfWork.ExecuteInTransactionAsync(async token=>
        {
            var contact=await conversations.GetForUpdateAsync(request.ContactId,token);
            if(contact is null)return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.NotFound);
            var row=await requests.GetByRequestAsync(request.SuggestionRequestId,token);
            if(row is null || row.ContactId!=contact.Id || row.Kind!=WhatsAppAssistantRequestKind.Manual)return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.NotFound);
            if(row.State==WhatsAppAssistantRequestState.Sent)
            {
                var replay=await policy.ReadAsync(WhatsAppAssistantSuggestionPolicy.Reference(row),token,actor.Value.Id);
                return replay.IsSuccess && replay.Value.Response.Outgoing is {} outgoing ? Result.Success(outgoing)
                    :Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppAssistantErrors.StateConflict);
            }
            var current=await access.RequireOperatorAsync(token);if(current.IsFailure)return Result.Failure<WhatsAppOutgoingMessageResponse>(current.Error);
            if(await access.RevalidateAsync(contact,WhatsAppAssistantSuggestionPolicy.Reference(row),token) is {} error)
                return Result.Failure<WhatsAppOutgoingMessageResponse>(error);
            return await acceptance.AcceptAsync(contact,row,request,view.Value,actor.Value.Id,resolved.Value,token);
        },CommitPolicy.OnSuccess,ct);
    }
}
