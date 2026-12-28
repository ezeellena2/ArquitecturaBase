using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnClosingPolicy(
    WhatsAppAssistantTurnGuardPolicy guard, WhatsAppAssistantChoicePolicy choices, WhatsAppAssistantReplyPolicy replies,
    WhatsAppAssistantAutomaticPolicy automatic, TimeProvider clock,
    WhatsAppConversationalLoadApplyPolicy loads, WhatsAppConversationalLoadStartPolicy starts)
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
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        else if (!await guard.StillLatestAsync(row, token))
        {
            // Its result came after a newer message replaced it: that message continues what this one continued.
            row.Replace(clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        else if (observed.IsFailure && !(outcome.Quota && outcome.Terminal is {IsSuccess:true,Value:not null}))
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
        if (outcome.Terminal is {IsSuccess:true,Value: {} effect})
        {
            if (effect.Send is not null || effect.HandOff is not null || effect.List is not null || effect.Loads is not null)
            {
                if (!await automatic.AcceptTerminalAsync(contact,row,effect,token)) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            }
            else automatic.AcceptTerminal(contact,row,effect);
            return Result.Success();
        }
        // What the inbox did not register, or a file already answered when it arrived, is not said.
        if (outcome.Document && outcome.Terminal is {IsSuccess:true,Value:null})
        {
            row.FinishWithoutReply(false, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        var view = observed.Value;
        if(view.Suggestion is {} suggested && row.SourceRecordId is {} capturedRecord
            && !row.SetCapturedSuggestion(capturedRecord,suggested.OriginSuggestion.SuggestionSetId,suggested.OriginSuggestion.OriginSuggestionId,
                WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)).Culture,false,clock.GetUtcNow().UtcDateTime))
        {row.FinishWithoutReply(true,clock.GetUtcNow().UtcDateTime);return Result.Success();}
        if (view.Response.State == WhatsAppAssistantRequestState.Ready && view.Operation?.Proposal is {} proposal
            && (view.Prefill is not null || view.Clarification is not null || view.Response.TextProposal is not null))
        {
            if (row.Kind == WhatsAppAssistantRequestKind.Automatic)
            {
                if (row.SourceRecordId is null && outcome.FailedConversationOnlyStart)
                {
                    await replies.HandOffFailureAsync(contact, row, token);
                    return Result.Success();
                }
                if (row.SourceRecordId is null && outcome.Start is { } starting && view.Prefill?.Form.VersionId == starting.VersionId)
                    return await starts.StartAsync(contact, row, view, starting, outcome.Prepared, token);
                var accepted = outcome.Prepared is { IsSuccess: true } context ? await automatic.AcceptAsync(contact, row, view, context.Value, token) : null;
                // O36: over the day's offers a person answers the person's message, with the reason; a suggestion after a capture,
                // which nobody asked for, just stops.
                if (accepted is { IsFailure: true } && accepted.Error == WhatsAppAssistantErrors.OfferLimitReached && row.SourceRecordId is null)
                    await replies.HandOffOfferLimitAsync(contact, row, token);
                else if (accepted is not { IsSuccess: true }) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
                return Result.Success();
            }
            return row.Ready(proposal.Id, view.Prefill?.Form.DefinitionId, clock.GetUtcNow().UtcDateTime) ? Result.Success() : WhatsAppAssistantErrors.StateConflict;
        }
        if(view.DeclinedDefinitionId.HasValue)
        {
            if(!await automatic.RecordDeclineAsync(row,view,token)) row.FinishWithoutReply(true,clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        if (view.Response.State is WhatsAppAssistantRequestState.NoReply or WhatsAppAssistantRequestState.Blocked)
            row.FinishWithoutReply(view.Response.State == WhatsAppAssistantRequestState.Blocked, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }
}
