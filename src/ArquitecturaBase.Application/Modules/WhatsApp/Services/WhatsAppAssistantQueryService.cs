using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantQueryService(IWhatsAppAssistantReader reader, IWhatsAppAssistantAgentRepository agents,
    WhatsAppAssistantCapabilityPolicy capabilities, TimeProvider clock) : IWhatsAppAssistantQueryService
{
    // After NotFound, the original request must still be pending for this conversation and its offer still valid.
    public async Task<bool> CanSubmitAsync(Guid contactId, Guid requestId, CancellationToken ct) =>
        await reader.FindAsync(contactId, requestId, ct) is { Kind: WhatsAppAssistantRequestKind.Automatic } request
        && await reader.ExistsCurrentContextAsync(request, clock.GetUtcNow().UtcDateTime, ct)
        && WhatsAppAssistantCapabilityPolicy.AllowsPersonalRead((await agents.GetMainAsync(ct))?.Limits)
        && await capabilities.HasSourcesAsync(request.SubjectUserId, ct);
}
