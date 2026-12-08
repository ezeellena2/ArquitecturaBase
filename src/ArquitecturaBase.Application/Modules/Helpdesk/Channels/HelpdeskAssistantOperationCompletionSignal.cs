using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Channels;

/// <summary>
/// El cierre de una operación de clasificación de soporte (<see cref="HelpdeskClassificationRequestPolicy.ChannelId"/>) despierta el
/// despacho del pedido en la misma unidad de trabajo del cierre (ADR 0039, MW5), sin espera fija de sondeo.
/// </summary>
internal sealed class HelpdeskAssistantOperationCompletionSignal(IMessageOutbox outbox) : IAssistantOperationCompletionSignal
{
    public Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken)
    {
        _ = (requestId, cancellationToken);
        if (channelId == HelpdeskClassificationRequestPolicy.ChannelId)
        {
            outbox.Publish(new HelpdeskDispatchesPending(channelConversationId));
        }

        return Task.CompletedTask;
    }
}
