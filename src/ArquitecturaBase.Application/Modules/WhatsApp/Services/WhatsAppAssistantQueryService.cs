using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantQueryService(IWhatsAppAssistantReader reader, IWhatsAppContactRepository contacts,
    IWhatsAppAssistantAgentRepository agents, WhatsAppAssistantCapabilityPolicy capabilities, TimeProvider clock) : IWhatsAppAssistantQueryService
{
    public async Task<bool> CanSubmitAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        if (await reader.FindAsync(contactId, requestId, ct) is not
            { Kind: WhatsAppAssistantRequestKind.Automatic, State: WhatsAppAssistantRequestState.Pending } request)
            return false;

        // After NotFound, a sticker can be the latest inbound message without replacing the source of the turn.
        var now = clock.GetUtcNow().UtcDateTime;
        return request.ContentExpiresAtUtc > now
            && await contacts.GetByUserIdAsync(request.SubjectUserId, ct) is { Mode: WhatsAppConversationMode.Assistant, WaId: not null } contact
            && WhatsAppAssistantAccessPolicy.InSameConversation(contact, request)
            && WhatsAppChatService.IsReplyWindowOpen(contact, now)
            && await reader.FindLatestSourceAsync(contactId, ct) is { } source
            && WhatsAppAssistantTurnGuardPolicy.MakesRequest(request.SourceMessageId, request.AttachmentMessageId, request.PreviousRequestId.HasValue, source)
            && WhatsAppAssistantCapabilityPolicy.AllowsPersonalRead((await agents.GetMainAsync(ct))?.Limits)
            && await capabilities.HasSourcesAsync(request.SubjectUserId, ct);
    }
}
