using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppChatResumePolicy(IWhatsAppChatQueryService queries, IPhoneNumberParser phoneNumbers)
{
    public async Task<Error?> CheckPreviewAsync(Guid contactId, Guid actor, DateTime nowUtc, CancellationToken ct)
    {
        var thread = await queries.GetThreadAsync(new(contactId, null, null, 1), actor, ct);
        if (thread.IsFailure) return thread.Error;
        var contact = thread.Value.Contact;
        return Check(contact.Mode, contact.LastInboundAtUtc, contact.PhoneNumber is not null, nowUtc);
    }

    public Error? CheckLockedContact(WhatsAppContact contact, DateTime nowUtc) =>
        Check(contact.Mode, contact.LastInboundAtUtc, WhatsAppIds.Parse(phoneNumbers, contact.WaId).IsSuccess, nowUtc);

    private static Error? Check(WhatsAppConversationMode mode, DateTime lastInboundAtUtc, bool hasDestination, DateTime nowUtc)
    {
        if (mode != WhatsAppConversationMode.Manual) return WhatsAppChatErrors.ManualRequired;
        if (!hasDestination) return WhatsAppChatErrors.DestinationMissing;
        return WhatsAppChatService.IsReplyWindowOpen(lastInboundAtUtc, nowUtc) ? WhatsAppChatErrors.WindowOpen : null;
    }
}
