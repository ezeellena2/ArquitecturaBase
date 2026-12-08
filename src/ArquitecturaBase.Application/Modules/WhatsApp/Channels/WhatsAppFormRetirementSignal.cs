using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Channels;

internal sealed class WhatsAppFormRetirementSignal(IMessageOutbox outbox) : IStructuredFormRetirementSignal
{
    public void NotifyUnused() => outbox.Publish(new WhatsAppFlowDeprecationsPending());
}
