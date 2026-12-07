using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Messaging;

/// <summary>
/// Cierra un turno del asistente a su hora (ADR 0039), cuando llega el aviso que programaron su alta y su reclamo: si sigue sin cerrar
/// lo vence (o lo deja incierto) y avisa a su canal; si ya cerró, no hace nada.
/// </summary>
public sealed class AiAssistantTurnDueHandler(IAiAssistantDispatchService dispatch)
{
    public Task HandleAsync(AiAssistantTurnDue message, CancellationToken cancellationToken) =>
        dispatch.ExpireAsync(message.TurnId, cancellationToken);
}
