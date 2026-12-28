using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppConversationalLoadApplyPolicy(
    WhatsAppAssistantTurnGuardPolicy guard, WhatsAppConversationalLoadTurnPolicy turns, WhatsAppAssistantReplyPolicy replies,
    IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests, WhatsAppAssistantAccessPolicy access, TimeProvider clock,
    ILogger<WhatsAppConversationalLoadApplyPolicy> logger)
{
    // The proposal is applied under the contact lock in the caller's unit of work.
    public async Task<Result> ApplyLoadAsync(Guid contactId, Guid requestId, Result<WhatsAppConversationalLoadTurnPlan> plan, CancellationToken ct)
    {
        if (await guard.LockAsync(contactId, requestId, ct) is not { } turn) return WhatsAppChatErrors.NotFound;
        var (contact, row) = turn;
        if (row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (await guard.RevokedAsync(contact, row, ct)) row.FinishWithoutReply(true, nowUtc);
        else if (!await guard.StillLatestAsync(row, ct)) row.Replace(nowUtc);
        // The owner could not read the form: a person answers the message (H5).
        else if (plan.IsFailure && plan.Error == WhatsAppAssistantErrors.Unavailable) await replies.HandOffFailureAsync(contact, row, ct);
        else if (plan.IsFailure) row.FinishWithoutReply(true, nowUtc);
        else await ApplyPlanAsync(contact, row, plan.Value, nowUtc, ct);
        return Result.Success();
    }

    private async Task ApplyPlanAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppConversationalLoadTurnPlan plan,
        DateTime nowUtc, CancellationToken ct)
    {
        switch (await turns.ApplyAsync(contact, row, plan, ct))
        {
            case WhatsAppConversationalLoadTurnResult.Answered:
                await WakeNextAsync(row, ct);
                break;
            case WhatsAppConversationalLoadTurnResult.Stale:
                row.FinishWithoutReply(true, nowUtc);
                break;
            case WhatsAppConversationalLoadTurnResult.HandOff:
                await replies.HandOffLoadAsync(contact, row, WhatsAppConversationalLoadTurnPolicy.PersonCode, ct);
                break;
            case WhatsAppConversationalLoadTurnResult.TooLong:
                // Nothing of the answer goes: a person answers it, with the load paused as it was (H5).
                LogAnswerTooLong();
                await replies.HandOffFailureAsync(contact, row, ct);
                break;
            case WhatsAppConversationalLoadTurnResult.Reinterpret:
                await ReinterpretAsync(contact, row, nowUtc, ct);
                break;
        }
    }

    // CC-D6: after cancellation the same message goes to the general turn with another operation on the same reference.
    private async Task ReinterpretAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, DateTime nowUtc, CancellationToken ct)
    {
        var general = await access.CaptureAsync(contact, null, ct);
        if (general.IsFailure || !row.Reinterpret(Guid.CreateVersion7(), JsonSerializer.Serialize(general.Value.Context, JsonSerializerOptions.Web), nowUtc))
            row.FinishWithoutReply(true, nowUtc);
    }

    public async Task<Result> CompleteLoadAnswerAsync(Guid contactId, WhatsAppAssistantReferenceRow original, Result<WhatsAppConversationalLoadTurnPlan> plan,
        WhatsAppConversationalLoadReplacedAnswer? replaced, CancellationToken ct)
    {
        if (plan.IsSuccess || plan.Error != WhatsAppAssistantErrors.StateConflict)
            return await ApplyLoadAsync(contactId, original.RequestId, plan, ct);

        if (await LockForNoticeAsync(contactId, original.RequestId, ct) is not { } turn) return Result.Success();
        var (contact, row) = turn;
        var culture = WhatsAppAssistantSuggestionPolicy.Context(original).Culture;
        if (await turns.AnswerReplacedAsync(contact, row, culture, ct, replaced) == WhatsAppConversationalLoadTurnResult.Answered)
            await WakeNextAsync(row, ct);
        else row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }

    public async Task<Result> CompleteLoadUnavailableAsync(Guid contactId, WhatsAppAssistantReferenceRow original, CancellationToken ct)
    {
        if (await LockForNoticeAsync(contactId, original.RequestId, ct) is not { } turn) return Result.Success();
        var (contact, row) = turn;
        var culture = WhatsAppAssistantSuggestionPolicy.Context(original).Culture;
        if (await turns.AnswerUnavailableAsync(contact, row, culture, ct) != WhatsAppConversationalLoadTurnResult.Answered)
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }

    // A missing reference leaves no notice to send for an old option or a revoked permission.
    private async Task<(WhatsAppContact Contact, WhatsAppAssistantRequest Request)?> LockForNoticeAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        if (await guard.LockAsync(contactId, requestId, ct) is not { } turn) return null;
        var (contact, row) = turn;
        if (row.State != WhatsAppAssistantRequestState.Pending) return null;
        if (await guard.RevokedAsync(contact, row, ct)) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        else if (!await guard.StillLatestAsync(row, ct)) row.Replace(clock.GetUtcNow().UtcDateTime);
        else return turn;
        return null;
    }

    private async Task WakeNextAsync(WhatsAppAssistantRequest row, CancellationToken ct)
    {
        if (await reader.FindLatestSourceAsync(row.ContactId, ct) is { AssistantProcessedAtUtc: null } next && next.Id != row.SourceMessageId
            && await requests.GetBySourceAsync(row.ContactId, next.Id, WhatsAppAssistantRequestKind.Automatic, ct) is null)
            turns.Wake(row.ContactId);
    }

    public void LogAnswerTooLong() => LogLoadAnswerTooLong(logger, WhatsAppAssistantRequest.MaxLoadMessages);

    // Neither values nor numbers: only that it happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer of a WhatsApp conversational load took more than {MaxMessages} messages; a person follows")]
    private static partial void LogLoadAnswerTooLong(ILogger logger, int maxMessages);
}
