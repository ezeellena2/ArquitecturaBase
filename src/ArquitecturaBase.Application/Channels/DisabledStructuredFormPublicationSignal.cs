using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Channels;

internal sealed class DisabledStructuredFormPublicationSignal : IStructuredFormPublicationSignal
{
    public void NotifyUpdated(Guid operationId)
    {
    }
}
