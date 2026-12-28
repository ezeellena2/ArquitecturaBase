using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnOpeningPolicy(
    WhatsAppAssistantAccessPolicy access, IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAutomaticPolicy automatic, WhatsAppAssistantCapturedTurnPolicy captures,
    WhatsAppAssistantNewMessagePolicy messages, WhatsAppAssistantWaitingTurnPolicy waiting)
{
    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(WhatsAppContact contact,
        Action<WhatsAppAssistantReferenceRow> supersede, CancellationToken ct)
    {
        var contactId = contact.Id;
        // Casos del asistente: a tap on a case's button with a fixed text or a handoff is answered before anything else.
        if (await reader.FindLatestCaseTapAsync(contactId, ct) is { } caseTap && await automatic.ApplyCaseTapAsync(contact, caseTap, ct))
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var choice = await reader.FindLatestChoiceAsync(contactId, ct);
        if (choice is not null)
        {
            var requestId = WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var parsedRequest, out _, out _) ? parsedRequest : Guid.Empty;
            var question = requestId == Guid.Empty ? null : await requests.GetByRequestAsync(requestId, ct);
            if (question?.ContactId == contactId && question.Kind == WhatsAppAssistantRequestKind.Automatic
                && question.State == WhatsAppAssistantRequestState.Ready && question.QuestionOutgoingId.HasValue && question.DefinitionId is null
                && await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(question), ct) is null
                && await reader.FindSourceAsync(contactId, question.SourceMessageId, ct) is {} original)
                return Result.Success<WhatsAppAssistantWorkResponse?>(WhatsAppAssistantWaitingTurnPolicy.Work(question, original, false));
            await automatic.MarkChoiceAsync(choice, contactId, ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        var row = await requests.GetPendingAsync(contactId, ct);
        var latest = await reader.FindLatestSourceAsync(contactId, ct);
        if (row is null && latest?.CapturedRecordId is { } recordId)
            return await captures.PrepareAsync(contact, latest, recordId, ct);

        var recovering = row is not null;
        string? typing = null;
        if (row is null && contact.Mode == WhatsAppConversationMode.Assistant)
            (row, typing) = await messages.PrepareAsync(contact, latest, ct);
        if (row is null) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        return await waiting.PrepareAsync(contact, row, latest, recovering, typing, supersede, ct);
    }
}
