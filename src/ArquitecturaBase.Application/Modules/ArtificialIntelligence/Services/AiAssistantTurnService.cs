using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// Una vuelta de la cola del asistente (ADR 0039): corre el siguiente turno pendiente y dice si hace falta otra. Cada turno aceptado
/// trae su aviso; si quedan pendientes, la vuelta sigue enseguida, o a los 30 s si no pudo tomar ninguno, así un turno que esperó
/// lugar no queda sin aviso. No guarda: lee cuántos esperan.
/// </summary>
internal sealed class AiAssistantTurnService(IAiAssistantTurnRunner runner, IAiAssistantReader reader) : IAiAssistantTurnService
{
    /// <summary>Cuándo se mira de nuevo si no se pudo tomar ningún turno: la revisión de Wolverine.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var ran = await runner.ProcessNextAsync(cancellationToken);
        if (await reader.CountPendingAsync(cancellationToken) == 0)
        {
            return null;
        }

        return ran ? TimeSpan.Zero : RetryDelay;
    }
}
