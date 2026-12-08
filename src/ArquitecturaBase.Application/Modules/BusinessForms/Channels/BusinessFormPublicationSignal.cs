using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

internal sealed class BusinessFormPublicationSignal(IMessageOutbox outbox) : IStructuredFormPublicationSignal
{
    public void NotifyUpdated(Guid operationId) => outbox.Publish(new FormPublicationsPending(operationId));
}
