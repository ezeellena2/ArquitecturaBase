using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnClosingPolicy(
    WhatsAppAssistantTurnGuardPolicy guard, WhatsAppAssistantChoicePolicy choices, WhatsAppAssistantReplyPolicy replies,
    WhatsAppAssistantTerminalTurnPolicy terminals, WhatsAppAssistantOfferTurnPolicy offers,
    WhatsAppConversationalLoadApplyPolicy loads, TimeProvider clock)
{
    public async Task<Result> CloseAsync(Guid contactId, Guid requestId, WhatsAppAssistantPreparedOutcome outcome, CancellationToken token)
    {
        var observed = outcome.Observed;
        if (outcome.LoadPlan is { } planned) return await loads.ApplyLoadAsync(contactId, requestId, planned, token);
        if (await guard.LockAsync(contactId, requestId, token) is not { } turn) return WhatsAppChatErrors.NotFound;
        var (contact, row) = turn;
        if (!WhatsAppAssistantTurnGuardPolicy.CanClose(row, outcome.SelectedDefinition.HasValue)) return Result.Success();
        // A choice has its own checks. It never takes the engine-failure or replacement path below.
        if (outcome.SelectedDefinition.HasValue)
        {
            if (!await choices.CanApplyAsync(contact, row, outcome.Choice, observed, token)) return Result.Success();
        }
        else if (outcome.Failed && WhatsAppAssistantAccessPolicy.InSameConversation(contact, WhatsAppAssistantSuggestionPolicy.Reference(row))
            && await guard.StillLatestAsync(row, token))
        {
            // H5: in the conversation it was made in and while it is still the last message. Since AB-432, with an agent the
            // conversation stays with the assistant and the person is told to ask again; without one, a person answers.
            await replies.AnswerEngineFailureAsync(contact, row, outcome.FailureCode, token);
            return Result.Success();
        }
        else if (await guard.RevokedAsync(contact, row, token,
            outcome.Reply is { IsSuccess: true, Value.Steps: [var step] } ? step.Record.PersonalRead : null))
        {
            if (!await terminals.RecordBlockedAsync(row, outcome, token)) return WhatsAppAssistantErrors.StateConflict;
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        else if (!await guard.StillLatestAsync(row, token))
        {
            // Its result came after a newer message replaced it: that message continues what this one continued.
            if (!await terminals.RecordBlockedAsync(row, outcome, token)) return WhatsAppAssistantErrors.StateConflict;
            row.Replace(clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        else if (observed.IsFailure && !(outcome.Quota && outcome.Terminal is { IsSuccess: true, Value: not null }))
        {
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        if (outcome.Reply is { } plan)
        {
            if (plan.IsFailure || (await replies.ApplyAsync(contact, row, plan.Value, token)).IsFailure)
                row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        if (await terminals.TryCloseAsync(contact, row, outcome, token)) return Result.Success();
        return await offers.CloseAsync(contact, row, outcome, token);
    }
}
