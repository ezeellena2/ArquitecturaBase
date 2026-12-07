using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// With WhatsApp off there is no queue nor notices (ADR 0039, MW2d): the round of Application still has its processor, and it never
/// sends; what was queued waits, without calling Meta, until WhatsApp is on.
/// </summary>
internal sealed class DisabledWhatsAppOutgoingProcessor : IWhatsAppOutgoingProcessor
{
    public Task<bool> RunContactAsync(Guid contactId, CancellationToken cancellationToken) => Task.FromResult(false);
}
