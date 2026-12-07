namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Avisa al canal dueño que una operación del motor quedó en un estado terminal (ADR 0039). Corre dentro de la unidad de
/// trabajo que guarda el cierre: el canal publica su aviso con el outbox, que sale con el commit y se descarta si no confirma.
/// El pedido y la conversación del canal son opacos para el motor; sólo el dueño del canal los interpreta.
/// </summary>
public interface IAssistantOperationCompletionSignal
{
    /// <summary>No transporta contenido de la operación ni llama a nada fuera del sistema.</summary>
    Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken);
}
