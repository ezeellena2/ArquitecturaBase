using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

// The caller holds the contact lock and has checked that the tap is still the latest.
internal sealed class WhatsAppAssistantDocumentTapPolicy(IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAutomaticPolicy automatic, WhatsAppAssistantDocumentPolicy documents, TimeProvider clock, IWhatsAppAssistantAgentReader agents)
{
    public async Task<Result> CloseAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap, WhatsAppAssistantDocumentChoice? choice, CancellationToken ct)
    {
        await automatic.MarkChoiceAsync(tap, contact.Id, ct);
        if (choice is not { Reference: { ActorUserId: { } actor, ContextJson: { } contextJson, AttachmentMessageId: { } attachment,
                ProposalId: { } proposalId } reference }
            || !CanAnswer(contact, reference)
            || await requests.GetBySourceAsync(contact.Id, tap.Id, WhatsAppAssistantRequestKind.Automatic, ct) is not null)
            return Result.Success();
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (reference.ContentExpiresAtUtc <= nowUtc) return Result.Success();
        var state = await reader.FindDocumentTapStateAsync(reference, tap.Id, nowUtc, ct);
        if (state == WhatsAppAssistantDocumentTapState.Closed) return Result.Success();
        WhatsAppAssistantRequest Answer(Guid sourceId) => WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, sourceId,
            actor, reference.SubjectUserId, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
            contextJson, nowUtc, reference.ContentExpiresAtUtc);
        if (state == WhatsAppAssistantDocumentTapState.Open && choice.DocumentId is { } documentId)
        {
            var applied = await documents.FindAppliedTapAsync(reference, documentId, tap, ct);
            if (applied is { } current && current.Tap.Id == tap.Id)
            {
                // A retry of the same message still owns the decision, even after the form deadline or a failed lookup.
                var culture = WhatsAppAssistantSuggestionPolicy.Context(reference).Culture;
                choice = new(reference, WhatsAppAssistantDocumentPolicy.NotSendable(proposalId, current.FormName, culture), null) { Applies = true };
            }
            else if (applied is { Tap: var prior } && await requests.GetBySourceAsync(contact.Id, prior.Id, WhatsAppAssistantRequestKind.Automatic, ct) is null)
            {
                if (!await CloseSilentlyAsync(prior, Answer(prior.Id), attachment, proposalId, nowUtc, ct))
                    return WhatsAppAssistantErrors.StateConflict;
                state = WhatsAppAssistantDocumentTapState.Answered;
            }
            else if (choice is { Applies: false, Reply: not null } or { Reply.HandOff: not null })
            {
                // A stored choice may have become unreadable because access was revoked.
                if (!await documents.CanLoadAsync(reference.SubjectUserId, ct)) return Result.Success();
                // Only a fresh refusal follows the previous handoff rules, without crediting a silent tap.
                if (choice.Reply.HandOff?.ReasonCode == WhatsAppAssistantDocumentPolicy.NotSendableCode)
                    return await AcceptAsync(contact, Answer(tap.Id), choice, attachment, nowUtc, ct, confirmed: false);
            }
        }
        if (state == WhatsAppAssistantDocumentTapState.Answered)
            choice = new(reference, WhatsAppAssistantDocumentPolicy.Replaced(reference, proposalId), null);
        if (choice.FocusDefinitionId is { } focus)
            return Continue(contact, tap.Id, choice, focus, nowUtc);
        return await AcceptAsync(contact, Answer(tap.Id), choice, attachment, nowUtc, ct);
    }

    private async Task<Result> AcceptAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantDocumentChoice choice,
        Guid attachment, DateTime nowUtc, CancellationToken ct, bool confirmed = true)
    {
        if (choice.Reply is not { } reply) return Result.Success();
        // It answers the document the person sent: never an offer.
        if (!row.CarryAttachment(attachment)) return WhatsAppAssistantErrors.StateConflict;
        // Closing task 9: a reply that applies nothing names its own reference as the proposal (like a spreadsheet's rejection), so it
        // is no turn and does not close the question.
        if (!choice.Applies) reply = reply with { ProposalId = row.RequestId };
        requests.Add(row);
        if (!await automatic.AcceptTerminalAsync(contact, row, reply, ct, confirmed)) row.FinishWithoutReply(true, nowUtc);
        else if (confirmed && choice.Applies && row.State == WhatsAppAssistantRequestState.NoReply && !row.RecordSilentDocumentChoice(reply.ProposalId))
            return WhatsAppAssistantErrors.StateConflict;
        return Result.Success();
    }

    private async Task<bool> CloseSilentlyAsync(WhatsAppAssistantChoiceRow applied, WhatsAppAssistantRequest silent,
        Guid attachment, Guid proposalId, DateTime nowUtc, CancellationToken ct)
    {
        if (!silent.CarryAttachment(attachment) || !silent.FinishWithoutReply(false, nowUtc)
            || !silent.RecordSilentDocumentChoice(proposalId)) return false;
        if (!WhatsAppAssistantHandoffPolicy.Allowed(await agents.FindMainAsync(ct)))
        {
            var culture = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(silent)).Culture;
            if (!silent.RecordOutcome(WhatsAppAssistantDocumentPolicy.NotLoadedRecord(culture, notify: false))) return false;
        }
        await automatic.MarkChoiceAsync(applied, silent.ContactId, ct);
        requests.Add(silent);
        return true;
    }

    private Result Continue(WhatsAppContact contact, Guid tapId, WhatsAppAssistantDocumentChoice choice, Guid focus, DateTime nowUtc)
    {
        var reference = choice.Reference;
        AssistantChannelContext? context;
        try { context = JsonSerializer.Deserialize<AssistantChannelContext>(reference.ContextJson!, JsonSerializerOptions.Web); }
        catch (JsonException) { return Result.Success(); }
        if (context is null) return Result.Success();
        var focused = WhatsAppAssistantAccessPolicy.Focused(context, focus, choice.Spreadsheet);
        var continuation = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, tapId, reference.ActorUserId!.Value, reference.SubjectUserId,
            WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision, JsonSerializer.Serialize(focused, JsonSerializerOptions.Web),
            nowUtc, reference.ContentExpiresAtUtc);
        if (!continuation.ContinueFrom(reference.RequestId) || !continuation.CarryAttachment(reference.AttachmentMessageId!.Value))
            return WhatsAppAssistantErrors.StateConflict;
        requests.Add(continuation);
        return Result.Success();
    }

    private static bool CanAnswer(WhatsAppContact contact, WhatsAppAssistantReferenceRow question) =>
        contact.Mode == WhatsAppConversationMode.Assistant && contact.WaId is not null
        && contact.UserId == question.SubjectUserId && contact.LinkRevision == question.LinkRevision;
}
