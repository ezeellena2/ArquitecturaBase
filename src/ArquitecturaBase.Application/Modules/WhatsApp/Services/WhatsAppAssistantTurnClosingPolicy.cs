using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnClosingPolicy(
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals, IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppConversationalLoadApplyPolicy loads)
{
    public async Task<Result> CloseAsync(Guid contactId, Guid requestId, WhatsAppAssistantPreparedOutcome outcome, CancellationToken token)
    {
        var observed = outcome.Observed;
        if (outcome.LoadPlan is { } planned) return await loads.ApplyLoadAsync(contactId, requestId, planned, proposals.LoadTurns!, token);
        var contact = await conversations.GetForUpdateAsync(contactId, token);
        var row = await requests.GetByRequestAsync(requestId, token);
        if (contact is null || row?.ContactId != contactId) return WhatsAppChatErrors.NotFound;
        if (row.State != WhatsAppAssistantRequestState.Pending && !(outcome.SelectedDefinition.HasValue && row.State == WhatsAppAssistantRequestState.Ready))
            return Result.Success();
        if (outcome.SelectedDefinition.HasValue)
        {
            var choice = outcome.Choice;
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
        else if (outcome.Failed && WhatsAppAssistantAccessPolicy.InSameConversation(contact, WhatsAppAssistantSuggestionPolicy.Reference(row))
            && await reader.FindLatestSourceAsync(contactId, token) is {} unanswered && WhatsAppAssistantTurnOpeningPolicy.MakesRequest(row, unanswered))
        {
            // H5: in the conversation it was made in and while it is still the last message. Since AB-432, with an agent the
            // conversation stays with the assistant and the person is told to ask again; without one, a person answers.
            await automatic.AnswerEngineFailureAsync(contact, row, outcome.FailureCode, token);
            return Result.Success();
        }
        else if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), token,
            outcome.Reply is { IsSuccess: true, Value.Steps: [var step] } ? step.Record.PersonalRead : null) is not null)
        {
            row.FinishWithoutReply(true, proposals.NowUtc);
            return Result.Success();
        }
        else if (await reader.FindLatestSourceAsync(contactId, token) is not {} latest || !WhatsAppAssistantTurnOpeningPolicy.MakesRequest(row, latest))
        {
            // Its result came after a newer message replaced it: that message continues what this one continued.
            row.Replace(proposals.NowUtc);
            return Result.Success();
        }
        else if (observed.IsFailure && !(outcome.Quota && outcome.Terminal is {IsSuccess:true,Value:not null}))
        {
            row.FinishWithoutReply(true, proposals.NowUtc);
            return Result.Success();
        }
        if (outcome.Reply is { } plan)
        {
            if (plan.IsFailure || (await automatic.AcceptReplyAsync(contact, row, plan.Value, token)).IsFailure)
                row.FinishWithoutReply(true, proposals.NowUtc);
            return Result.Success();
        }
        if (outcome.Terminal is {IsSuccess:true,Value: {} effect})
        {
            if (effect.Send is not null || effect.HandOff is not null || effect.List is not null || effect.Loads is not null)
            {
                if (!await automatic.AcceptTerminalAsync(contact,row,effect,token)) row.FinishWithoutReply(true, proposals.NowUtc);
            }
            else automatic.AcceptTerminal(contact,row,effect);
            return Result.Success();
        }
        // What the inbox did not register, or a file already answered when it arrived, is not said.
        if (outcome.Document && outcome.Terminal is {IsSuccess:true,Value:null})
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
                if (row.SourceRecordId is null && outcome.FailedConversationOnlyStart)
                {
                    await automatic.HandOffFailureAsync(contact, row, token);
                    return Result.Success();
                }
                if (row.SourceRecordId is null && outcome.Start is { } starting && view.Prefill?.Form.VersionId == starting.VersionId)
                    return await StartLoadAsync(contact, row, view, starting, outcome.Prepared, token);
                var accepted = outcome.Prepared is { IsSuccess: true } context ? await automatic.AcceptAsync(contact, row, view, context.Value, token) : null;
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
                loads.LogAnswerTooLong();
                await automatic.HandOffFailureAsync(contact, row, ct);
                break;
            default:
                row.FinishWithoutReply(true, proposals.NowUtc);
                break;
        }
        return Result.Success();
    }
}
