using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Messaging;

/// <summary>
/// Corre el siguiente turno del asistente cuando llega su aviso (ADR 0039), en una cola de tantos a la vez como lugares tiene. Si la
/// vuelta dice que hace falta otra, se vuelve a encolar: enseguida si quedan turnos, o más tarde si no pudo tomar ninguno.
/// </summary>
public sealed class AiAssistantTurnPendingHandler(IAiAssistantTurnService turns)
{
    public async Task<object?> HandleAsync(AiAssistantTurnPending message, CancellationToken cancellationToken)
    {
        var next = await turns.ProcessNextAsync(cancellationToken);

        return next switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
    }
}
