using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppConversationalLoadApplyPolicy(
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals, IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic,
    ILogger<WhatsAppConversationalLoadApplyPolicy> logger)
{
    // AB-338, E4: the answer to a load's proposal is queued under the lock of the contact, in the caller's unit of work, while the
    // reference still makes the request of the latest message, as any other turn.
    public async Task<Result> ApplyLoadAsync(Guid contactId, Guid requestId, Result<WhatsAppConversationalLoadTurnPlan> plan,
        WhatsAppConversationalLoadTurnPolicy turns, CancellationToken token)
    {
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(requestId, token);
        if (contact is null || row?.ContactId != contactId) return WhatsAppChatErrors.NotFound;
        if (row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        var nowUtc = proposals.NowUtc;
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null)
            row.FinishWithoutReply(true, nowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !WhatsAppAssistantTurnOpeningPolicy.MakesRequest(row, latest)) row.Replace(nowUtc);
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
                LogAnswerTooLong();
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

    // AB-338, E4 (review of 2026-12-14): the option a tap chose is taken as a change of the load, as a turn, in the caller's unit of work;
    // an old one is answered as an old button, without the model.
    public async Task<Result> CompleteLoadAnswerAsync(Guid contactId, WhatsAppAssistantReferenceRow original, Result<WhatsAppConversationalLoadTurnPlan> plan,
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
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !WhatsAppAssistantTurnOpeningPolicy.MakesRequest(row, latest)) row.Replace(proposals.NowUtc);
        else if (await turns.AnswerReplacedAsync(contact, row, WhatsAppAssistantSuggestionPolicy.Context(original).Culture, token, replaced)
            != WhatsAppConversationalLoadTurnResult.Answered) row.FinishWithoutReply(true, proposals.NowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is { AssistantProcessedAtUtc: null } next && next.Id != row.SourceMessageId
            && await requests.GetBySourceAsync(contactId, next.Id, WhatsAppAssistantRequestKind.Automatic, token) is null)
            turns.Wake(contactId);
        return Result.Success();
    }

    public async Task<Result> CompleteLoadUnavailableAsync(Guid contactId, WhatsAppAssistantReferenceRow original, CancellationToken token)
    {
        var turns = proposals.LoadTurns!;
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(original.RequestId, token);
        if (contact is null || row?.ContactId != contactId || row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token) is not null)
            row.FinishWithoutReply(true, proposals.NowUtc);
        else if (await reader.FindLatestSourceAsync(contactId, token) is not { } latest || !WhatsAppAssistantTurnOpeningPolicy.MakesRequest(row, latest)) row.Replace(proposals.NowUtc);
        else if (await turns.AnswerUnavailableAsync(contact, row, WhatsAppAssistantSuggestionPolicy.Context(original).Culture, token)
            != WhatsAppConversationalLoadTurnResult.Answered) row.FinishWithoutReply(true, proposals.NowUtc);
        return Result.Success();
    }

    public void LogAnswerTooLong() => LogLoadAnswerTooLong(logger, WhatsAppAssistantRequest.MaxLoadMessages);

    // Neither values nor numbers: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer of a WhatsApp conversational load took more than {MaxMessages} messages; a person follows")]
    private static partial void LogLoadAnswerTooLong(ILogger logger, int maxMessages);
}
