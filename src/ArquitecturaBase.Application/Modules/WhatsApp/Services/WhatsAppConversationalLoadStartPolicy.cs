using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppConversationalLoadStartPolicy(
    WhatsAppConversationalLoadOpeningPolicy opening, WhatsAppConversationalLoadTurnPolicy turns,
    IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantOfferCapacityPolicy capacity, WhatsAppAssistantReplyPolicy replies, TimeProvider clock,
    ILogger<WhatsAppConversationalLoadStartPolicy> logger)
{
    public async Task<(WhatsAppConversationalLoadStart? Start, bool FailedConversationOnly)> PrepareAsync(Guid contactId,
        WhatsAppAssistantReferenceRow original, Result<WhatsAppAssistantSuggestionView> observed, CancellationToken ct)
    {
        // B1 (AB-338, E4): a form conversed starts a load with what Formularios makes of the proposal's values instead of sending its form,
        // also with both modes; the form of WhatsApp stays for when the load cannot be read. Suggestions after a capture keep sending the Flow.
        WhatsAppConversationalLoadStart? start = null;
        var failedConversationOnlyStart = false;
        if (original.Kind == WhatsAppAssistantRequestKind.Automatic && original.SourceRecordId is null && opening.CanStart
            && observed.IsSuccess && observed.Value.Response.State == WhatsAppAssistantRequestState.Ready
            && observed.Value.Prefill is { Form.Converses: true } prefill && observed.Value.Operation?.Proposal is { } offered)
        {
            var culture = WhatsAppAssistantSuggestionPolicy.Context(original).Culture;
            var made = await turns.ReadAsync(new(Guid.Empty, contactId, prefill.Form.DefinitionId, prefill.Form.VersionId, original.SubjectUserId,
                    original.LinkRevision, culture, WhatsAppConversationalLoadState.InProgress, 1, false, false, new Dictionary<string, string>(), []),
                [.. prefill.Fields.Select(field => new StructuredConversationChange(field.FieldId, field.Value))], ct);
            if (made is not null)
            {
                var existingActive = await turns.PrepareExistingActiveAsync(contactId, original, offered.Id, ct);
                start = new(prefill.Form.DefinitionId, prefill.Form.VersionId, culture, offered.Id, made,
                    await opening.SaidAsync(contactId, original.SourceMessageId, ct))
                {
                    ExistingActive = existingActive,
                };
            }
            else if (!prefill.Form.SendsChannelForm)
            {
                failedConversationOnlyStart = true;
            }
        }
        return (start, failedConversationOnlyStart);
    }

    // B1 and CC-D7: a load spends an offer of the day when it starts, unless the question that chose its form already spent it; over the
    // day's offers a person answers the message (O36), and so does an answer longer than its six messages (H5).
    public async Task<Result> StartAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantSuggestionView view,
        WhatsAppConversationalLoadStart start, Result<WhatsAppFormSendContext?>? prepared, CancellationToken ct)
    {
        var active = await conversations.GetActiveLoadAsync(contact.Id, ct);
        var hasActiveForPerson = active is not null && active.ActorUserId == contact.UserId && active.LinkRevision == contact.LinkRevision
            && (active.ReceiptUncertain || clock.GetUtcNow().UtcDateTime < active.ExpiresAtUtc);
        if (!hasActiveForPerson)
        {
            if (!await automatic.CanOfferAutomaticFormAsync(contact.Id, row.RequestId, start.DefinitionId,
                    view.Suggestion?.CreatesAutomaticLoop == true, ct))
            {
                row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
                return Result.Success();
            }
            if (row.QuestionOutgoingId is null && !await capacity.HasOfferCapacityAsync(contact.Id,
                    WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)), ct, row.RequestId))
            {
                if (row.SourceRecordId is null) await replies.HandOffOfferLimitAsync(contact, row, ct);
                else row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
                return Result.Success();
            }
            if (row.QuestionOutgoingId.HasValue && row.DefinitionId is null && !row.SelectDefinition(start.DefinitionId, clock.GetUtcNow().UtcDateTime))
            {
                row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
                return Result.Success();
            }
        }
        switch (await turns.StartAsync(contact, row, start, ct))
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
                        await replies.HandOffOfferLimitAsync(contact, row, ct);
                        break;
                    }
                }
                WhatsAppConversationalLoadApplyPolicy.LogLoadAnswerTooLong(logger, WhatsAppAssistantRequest.MaxLoadMessages);
                await replies.HandOffFailureAsync(contact, row, ct);
                break;
            default:
                row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
                break;
        }
        return Result.Success();
    }
}
