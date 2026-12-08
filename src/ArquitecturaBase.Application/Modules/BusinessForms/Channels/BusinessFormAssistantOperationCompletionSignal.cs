using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

/// <summary>
/// El cierre terminal de una operación de <c>forms-documents</c> despierta la relectura de documentos en la misma unidad de trabajo que
/// guarda el cierre del motor (ADR 0039, MW4, H12).
/// </summary>
internal sealed class BusinessFormAssistantOperationCompletionSignal(IMessageOutbox outbox) : IAssistantOperationCompletionSignal
{
    public Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken)
    {
        _ = (requestId, channelConversationId, cancellationToken);
        if (channelId == "forms-documents")
        {
            outbox.Publish(new FormDocumentRereadsPending());
        }

        return Task.CompletedTask;
    }
}
