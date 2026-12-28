using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantServerAnswerPolicy(
    IWhatsAppAssistantReader reader, WhatsAppAssistantSuggestionPolicy proposals, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantTurnGuardPolicy guard, WhatsAppConversationalLoadOpeningPolicy opening,
    WhatsAppConversationalLoadApplyPolicy loads, TimeProvider clock)
{
    public async Task<WhatsAppAssistantServerAnswer?> PrepareAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        var original = await reader.FindAsync(contactId, requestId, ct);
        if (original is null || original.State != WhatsAppAssistantRequestState.Pending) return null;
        if (!original.IsAlways) return await opening.PrepareServerAnswerAsync(contactId, original, ct);

        var view = await proposals.ReadConfiguredAsync(original, null, ct);
        var prepared = original.Kind == WhatsAppAssistantRequestKind.Automatic && view.IsSuccess
            ? await automatic.ResolveAsync(contactId, view.Value, ct) : null;
        return new(original, View: view, Prepared: prepared);
    }

    public Task<Result> ApplyAsync(Guid contactId, Guid requestId, WhatsAppAssistantServerAnswer response, CancellationToken ct)
    {
        var original = response.Original;
        if (response.LoadPermissionRevoked) return loads.CompleteLoadUnavailableAsync(contactId, original, ct);
        if (response.Answer is { } answer) return loads.CompleteLoadAnswerAsync(contactId, original, answer, response.ReplacedAnswer, ct);
        if (response.Filed is { } file) return loads.ApplyLoadAsync(contactId, original.RequestId, file, ct);
        return ApplyConfiguredAsync(contactId, requestId, response.View!, response.Prepared, ct);
    }

    private async Task<Result> ApplyConfiguredAsync(Guid contactId, Guid requestId, Result<WhatsAppAssistantSuggestionView> configured,
        Result<WhatsAppFormSendContext?>? prepared, CancellationToken ct)
    {
        if (await guard.LockAsync(contactId, requestId, ct) is not { } turn) return Result.Success();
        var (contact, row) = turn;
        if (!row.IsAlways || row.State != WhatsAppAssistantRequestState.Pending) return Result.Success();

        // A later message closes a configured suggestion without continuing it.
        if (configured.IsFailure || configured.Value.Prefill is null || await guard.RevokedAsync(contact, row, ct)
            || !WhatsAppAssistantTurnGuardPolicy.MatchesSource(row, await reader.FindLatestSourceAsync(contactId, ct)))
        {
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return Result.Success();
        }

        if (row.Kind == WhatsAppAssistantRequestKind.Manual)
            return row.Ready(null, configured.Value.Prefill.Form.DefinitionId, clock.GetUtcNow().UtcDateTime)
                ? Result.Success() : WhatsAppAssistantErrors.StateConflict;
        if (prepared is not { IsSuccess: true } context || (await automatic.AcceptAsync(contact, row, configured.Value, context.Value, ct)).IsFailure)
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        return Result.Success();
    }
}

internal sealed record WhatsAppAssistantServerAnswer(
    WhatsAppAssistantReferenceRow Original,
    bool LoadPermissionRevoked = false,
    Result<WhatsAppConversationalLoadTurnPlan>? Answer = null,
    WhatsAppConversationalLoadReplacedAnswer? ReplacedAnswer = null,
    Result<WhatsAppConversationalLoadTurnPlan>? Filed = null,
    Result<WhatsAppAssistantSuggestionView>? View = null,
    Result<WhatsAppFormSendContext?>? Prepared = null)
{
    public override string ToString() => "WhatsAppAssistantServerAnswer { Content = [REDACTED] }";
}
