using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnOpeningPolicy(
    IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests, WhatsAppAssistantReplyPolicy replies,
    WhatsAppAssistantChoicePolicy choices, WhatsAppAssistantCapturedTurnPolicy captures,
    WhatsAppAssistantNewMessagePolicy messages, WhatsAppAssistantWaitingTurnPolicy waiting)
{
    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(WhatsAppContact contact,
        Action<WhatsAppAssistantReferenceRow> supersede, CancellationToken ct)
    {
        var contactId = contact.Id;
        if (await reader.FindLatestCaseTapAsync(contactId, ct) is { } tap && await replies.ApplyTapAsync(contact, tap, ct))
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        if (await reader.FindLatestChoiceAsync(contactId, ct) is { } choice)
            return await choices.PrepareAsync(contact, choice, ct);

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
