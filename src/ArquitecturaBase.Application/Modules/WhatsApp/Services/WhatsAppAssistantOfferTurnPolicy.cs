using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantOfferTurnPolicy(WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppConversationalLoadStartPolicy starts, WhatsAppAssistantReplyPolicy replies, TimeProvider clock)
{
    public async Task<(WhatsAppConversationalLoadStart? Start, bool FailedConversationOnly, Result<WhatsAppFormSendContext?>? Prepared)>
        PrepareAsync(Guid contactId, WhatsAppAssistantReferenceRow original, Result<WhatsAppAssistantSuggestionView> observed, CancellationToken ct)
    {
        var (start, failedConversationOnly) = await starts.PrepareAsync(contactId, original, observed, ct);
        Result<WhatsAppFormSendContext?>? prepared = null;
        if ((start is null || observed is { IsSuccess: true, Value.Prefill.Form.SendsChannelForm: true })
            && original.Kind == WhatsAppAssistantRequestKind.Automatic && observed.IsSuccess
            && observed.Value.Response.State == WhatsAppAssistantRequestState.Ready
            && (observed.Value.Prefill is null || observed.Value.Prefill.Form.SendsChannelForm))
            prepared = await automatic.ResolveAsync(contactId, observed.Value, ct);
        return (start, failedConversationOnly, prepared);
    }

    public async Task<Result> CloseAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantPreparedOutcome outcome,
        CancellationToken ct)
    {
        var view = outcome.Observed.Value;
        if (view.Suggestion is { } suggested && row.SourceRecordId is { } capturedRecord
            && !row.SetCapturedSuggestion(capturedRecord, suggested.OriginSuggestion.SuggestionSetId, suggested.OriginSuggestion.OriginSuggestionId,
                WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)).Culture, false, clock.GetUtcNow().UtcDateTime))
        {
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        if (view.Response.State == WhatsAppAssistantRequestState.Ready && view.Operation?.Proposal is { } proposal
            && (view.Prefill is not null || view.Clarification is not null || view.Response.TextProposal is not null))
        {
            if (row.Kind == WhatsAppAssistantRequestKind.Automatic)
                return await OfferAsync(contact, row, view, outcome, ct);
            return row.Ready(proposal.Id, view.Prefill?.Form.DefinitionId, clock.GetUtcNow().UtcDateTime)
                ? Result.Success() : WhatsAppAssistantErrors.StateConflict;
        }
        if (view.DeclinedDefinitionId.HasValue)
        {
            if (!await automatic.RecordDeclineAsync(row, view, ct)) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }
        if (view.Response.State is WhatsAppAssistantRequestState.NoReply or WhatsAppAssistantRequestState.Blocked)
            row.FinishWithoutReply(view.Response.State == WhatsAppAssistantRequestState.Blocked, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }

    private async Task<Result> OfferAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantSuggestionView view,
        WhatsAppAssistantPreparedOutcome outcome, CancellationToken ct)
    {
        if (row.SourceRecordId is null && outcome.FailedConversationOnlyStart)
        {
            await replies.HandOffFailureAsync(contact, row, ct);
            return Result.Success();
        }
        if (row.SourceRecordId is null && outcome.Start is { } starting && view.Prefill?.Form.VersionId == starting.VersionId)
            return await starts.StartAsync(contact, row, view, starting, outcome.Prepared, ct);
        var accepted = outcome.Prepared is { IsSuccess: true } context ? await automatic.AcceptAsync(contact, row, view, context.Value, ct) : null;
        // O36: over the day's offers a person answers the person's message, with the reason; a suggestion after a capture,
        // which nobody asked for, just stops.
        if (accepted is { IsFailure: true } && accepted.Error == WhatsAppAssistantErrors.OfferLimitReached && row.SourceRecordId is null)
            await replies.HandOffOfferLimitAsync(contact, row, ct);
        else if (accepted is not { IsSuccess: true }) row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }
}
