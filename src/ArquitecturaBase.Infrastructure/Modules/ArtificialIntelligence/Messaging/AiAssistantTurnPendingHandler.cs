using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Messaging;

/// <summary>
/// Corre el siguiente turno del asistente cuando llega su aviso (ADR 0039), en una cola de tantos a la vez como lugares tiene. Si la
/// vuelta dice que hace falta otra, se vuelve a encolar: enseguida si quedan turnos, o más tarde si no pudo tomar ninguno.
/// </summary>
public sealed class AiAssistantTurnPendingHandler(IAiAssistantTurnService turns)
{
    public Task<TimeSpan?> HandleAsync(AiAssistantTurnPending message, CancellationToken cancellationToken) =>
        turns.ProcessNextAsync(cancellationToken);
}
