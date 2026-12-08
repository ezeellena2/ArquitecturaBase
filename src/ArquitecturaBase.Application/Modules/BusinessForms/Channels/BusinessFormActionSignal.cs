using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

internal sealed class BusinessFormActionSignal(IMessageOutbox outbox) : IStructuredRecordActionSignal
{
    public void NotifyUpdated(Guid runId)
    {
        _ = runId;
        outbox.Publish(new FormActionsPending());
    }
}
