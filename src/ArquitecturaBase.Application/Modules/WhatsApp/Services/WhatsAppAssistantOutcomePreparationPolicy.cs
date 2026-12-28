using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantOutcomePreparationPolicy(
    IWhatsAppAssistantReader reader, WhatsAppAssistantSuggestionPolicy proposals, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantChoicePolicy choices, WhatsAppAssistantReplyPolicy replies,
    WhatsAppConversationalLoadOpeningPolicy loads, WhatsAppConversationalLoadStartPolicy starts,
    WhatsAppAssistantTerminalTurnPolicy terminals)
{
    public async Task<Result<WhatsAppAssistantPreparedOutcome?>> PrepareAsync(Guid contactId, Guid requestId,
        Result<AssistantOperationResponse> response, CancellationToken ct)
    {
        var outcome = await replies.SettleAsync(response, ct);
        var original = await reader.FindAsync(contactId, requestId, ct);
        if (original is null) return WhatsAppChatErrors.NotFound;
        var (choice, selectedDefinition, selectedVersion) = await choices.ReadAsync(contactId, requestId, original, ct);
        if (original.State != WhatsAppAssistantRequestState.Pending && selectedDefinition is null) return Result.Success<WhatsAppAssistantPreparedOutcome?>(null);
        if (outcome.IsSuccess && outcome.Value.RequestId != requestId) return WhatsAppAssistantErrors.InvalidProposal;
        // AB-338, E4: a load's proposal is made of the load outside; it is applied in the one unit of work below.
        var loadPlan = await loads.PreparePlanAsync(contactId, original, outcome, selectedDefinition, ct);
        // Casos del asistente: the agent's actions are checked against what is saved now, outside the contact/request transaction.
        Result<WhatsAppAssistantReplyPlan>? reply = null;
        if (outcome.IsSuccess && original.Kind == WhatsAppAssistantRequestKind.Automatic && selectedDefinition is null
            && WhatsAppAssistantReplyPolicy.Handles(outcome.Value))
            reply = await replies.PrepareAsync(original, outcome.Value, ct);
        await terminals.KeepForTeamAsync(original, outcome, reply, ct);
        var (terminal, document, quota) = await terminals.PrepareAsync(contactId, original, outcome, reply is not null, ct);
        // Owner reads and account verification are outside the contact/request transaction.
        // A load's proposal is no form offer: it is not observed as one.
        Result<WhatsAppAssistantSuggestionView> observed = loadPlan is not null ? WhatsAppAssistantErrors.InvalidProposal
            : await proposals.ObserveAsync(original, outcome, ct, selectedDefinition);
        if (selectedDefinition.HasValue && (observed.IsSuccess && observed.Value.Prefill?.Form.VersionId != selectedVersion
            || outcome.IsSuccess && outcome.Value.Proposal?.Id != original.ProposalId)) observed = WhatsAppAssistantErrors.InvalidProposal;
        var (start, failedConversationOnlyStart) = await starts.PrepareAsync(contactId, original, observed, ct);
        var prepared = await PrepareSendAsync(contactId, original, observed, start, ct);
        // H5: the engine did not answer the person's message; a spreadsheet over the day's quota was already told so.
        var failed = selectedDefinition is null && WhatsAppAssistantReplyPolicy.EngineFailed(original, outcome)
            && !(quota && terminal is {IsSuccess:true,Value:not null});
        return new WhatsAppAssistantPreparedOutcome
        {
            Choice = choice,
            SelectedDefinition = selectedDefinition,
            LoadPlan = loadPlan,
            Reply = reply,
            Terminal = terminal,
            Document = document,
            Quota = quota,
            Observed = observed,
            Start = start,
            FailedConversationOnlyStart = failedConversationOnlyStart,
            Prepared = prepared,
            Failed = failed,
            FailureCode = outcome.IsFailure ? outcome.Error.Code : outcome.Value.FailureCode,
        };
    }

    private async Task<Result<WhatsAppFormSendContext?>?> PrepareSendAsync(Guid contactId, WhatsAppAssistantReferenceRow original,
        Result<WhatsAppAssistantSuggestionView> observed, WhatsAppConversationalLoadStart? start, CancellationToken ct)
    {
        Result<WhatsAppFormSendContext?>? prepared = null;
        if ((start is null || observed is { IsSuccess: true, Value.Prefill.Form.SendsChannelForm: true })
            && original.Kind == WhatsAppAssistantRequestKind.Automatic && observed.IsSuccess
            && observed.Value.Response.State == WhatsAppAssistantRequestState.Ready
            && (observed.Value.Prefill is null || observed.Value.Prefill.Form.SendsChannelForm))
            prepared = await automatic.ResolveAsync(contactId, observed.Value, ct);
        return prepared;
    }

    public async Task CancelBlockedAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        if (await reader.FindAsync(contactId, requestId, ct) is { State: WhatsAppAssistantRequestState.Blocked } blocked)
            await proposals.CancelAsync(blocked, ct);
    }
}

internal sealed record WhatsAppAssistantPreparedOutcome
{
    public required WhatsAppAssistantChoiceRow? Choice { get; init; }
    public required Guid? SelectedDefinition { get; init; }
    public required Result<WhatsAppConversationalLoadTurnPlan>? LoadPlan { get; init; }
    public required Result<WhatsAppAssistantReplyPlan>? Reply { get; init; }
    public required Result<WhatsAppAssistantTerminalResponse?>? Terminal { get; init; }
    public required bool Document { get; init; }
    public required bool Quota { get; init; }
    public required Result<WhatsAppAssistantSuggestionView> Observed { get; init; }
    public required WhatsAppConversationalLoadStart? Start { get; init; }
    public required bool FailedConversationOnlyStart { get; init; }
    public required Result<WhatsAppFormSendContext?>? Prepared { get; init; }
    public required bool Failed { get; init; }
    public required string? FailureCode { get; init; }

    public override string ToString() => "WhatsAppAssistantPreparedOutcome { Content = [REDACTED] }";
}
