using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Channels;

/// <summary>
/// El cierre de una operación de un canal de WhatsApp despierta la entrada de su contacto (ADR 0039): el aviso va en la unidad de
/// trabajo del cierre, con el outbox. Un turno de Atención manual trae el contacto como conversación del canal; uno automático, la
/// normalización de un audio y la lectura de un documento lo encuentran por su pedido.
/// </summary>
internal sealed class WhatsAppAssistantOperationCompletionSignal(IWhatsAppAssistantReader reader, IMessageOutbox outbox)
    : IAssistantOperationCompletionSignal
{
    public async Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken)
    {
        if (channelId is not ("whatsapp-assistant" or "whatsapp-manual"))
        {
            return;
        }

        if ((channelConversationId ?? await reader.FindOperationContactAsync(requestId, cancellationToken)) is { } contactId)
        {
            outbox.Publish(new WhatsAppInboundPending(contactId));
        }
    }
}
