using System.Text.Json;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

// Task 9 of the documents: a tap on an option of a document question gets its own reference, carrying the document, and is marked in the
// same commit, so a retry after the commit finds it answered. What it decided outside the transaction (the inbox's port and the send) is
// queued here: the chosen candidate's form, «Otro» or «la pregunta ya cambió»; a form chosen when the document was not recognized leaves a
// pending reference that continues the operation with that form fixed, which the next interpretation takes. VC1-A: so does a form chosen for a
// spreadsheet none of whose rows fit, whose continuation only loads its rows.
internal sealed class WhatsAppAssistantDocumentService(IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    IWhatsAppConversationRepository conversations, IUnitOfWork unitOfWork, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantDocumentPolicy documents, TimeProvider clock, ILogger<WhatsAppAssistantDocumentService> logger) : IWhatsAppAssistantDocumentService
{
    public Task<Result> ProcessTapAsync(Guid contactId, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "ProcessWhatsAppDocumentTap", async () =>
        {
            var tap = await reader.FindLatestDocumentTapAsync(contactId, ct);
            if (tap is null) return Result.Success();
            var choice = await documents.ChooseAsync(contactId, tap, ct);
            return await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, token);
                var current = await reader.FindLatestDocumentTapAsync(contactId, token);
                if (contact is null || current?.Id != tap.Id || current.ReplyId != tap.ReplyId) return Result.Success();
                await automatic.MarkChoiceAsync(tap, contactId, token);
                if (choice is not { Reference: { ActorUserId: { } actor, ContextJson: { } contextJson, AttachmentMessageId: { } attachment,
                        ProposalId: { } proposalId } reference }
                    || !CanAnswer(contact, reference)
                    || await requests.GetBySourceAsync(contactId, tap.Id, WhatsAppAssistantRequestKind.Automatic, token) is not null)
                    return Result.Success();
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                if (reference.ContentExpiresAtUtc <= nowUtc) return Result.Success();
                var state = await reader.FindDocumentTapStateAsync(reference, tap.Id, nowUtc, token);
                if (state == WhatsAppAssistantDocumentTapState.Closed) return Result.Success();
                WhatsAppAssistantRequest Answer(Guid sourceId) => WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contactId, sourceId,
                    actor, reference.SubjectUserId, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
                    contextJson, nowUtc, reference.ContentExpiresAtUtc);
                // The inbox may have committed a choice before this tap displaced it. Close that tap silently in this same commit.
                if (state == WhatsAppAssistantDocumentTapState.Open && choice.RefusedOtherDocumentId is { } documentId
                    && await documents.FindAppliedTapAsync(reference, documentId, token) is { } applied
                    && await requests.GetBySourceAsync(contactId, applied.Id, WhatsAppAssistantRequestKind.Automatic, token) is null)
                {
                    if (!await CloseSilentlyAsync(applied, Answer(applied.Id), attachment, proposalId, nowUtc, token))
                        return WhatsAppAssistantErrors.StateConflict;
                    state = WhatsAppAssistantDocumentTapState.Answered;
                }
                if (state == WhatsAppAssistantDocumentTapState.Answered)
                    choice = new(reference, WhatsAppAssistantDocumentPolicy.Replaced(reference, proposalId), null);
                if (choice.FocusDefinitionId is { } focus)
                    return Continue(contact, tap.Id, choice, focus, nowUtc);
                if (choice.Reply is not { } reply) return Result.Success();
                var row = Answer(tap.Id);
                // It answers the document the person sent: never an offer.
                if (!row.CarryAttachment(attachment)) return WhatsAppAssistantErrors.StateConflict;
                // Closing task 9: a reply that applies nothing names its own reference as the proposal (like a spreadsheet's rejection), so it
                // is no turn and does not close the question.
                if (!choice.Applies) reply = reply with { ProposalId = row.RequestId };
                requests.Add(row);
                if (!await automatic.AcceptTerminalAsync(contact, row, reply, token)) row.FinishWithoutReply(true, nowUtc);
                else if (choice.Applies && row.State == WhatsAppAssistantRequestState.NoReply && !row.RecordSilentDocumentChoice(reply.ProposalId))
                    return WhatsAppAssistantErrors.StateConflict;
                return Result.Success();
            }, CommitPolicy.OnSuccess, ct);
        });

    private async Task<bool> CloseSilentlyAsync(WhatsAppAssistantChoiceRow applied, WhatsAppAssistantRequest silent,
        Guid attachment, Guid proposalId, DateTime nowUtc, CancellationToken ct)
    {
        if (!silent.CarryAttachment(attachment) || !silent.FinishWithoutReply(false, nowUtc)
            || !silent.RecordSilentDocumentChoice(proposalId)) return false;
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
