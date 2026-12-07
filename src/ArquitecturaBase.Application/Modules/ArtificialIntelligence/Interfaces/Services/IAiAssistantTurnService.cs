namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;

/// <summary>Los turnos del asistente con Wolverine (ADR 0039): lo corre el handler de <c>AiAssistantTurnPending</c>.</summary>
public interface IAiAssistantTurnService
{
    /// <summary>
    /// Corre el siguiente turno pendiente y dice cuándo hace falta otra vuelta: null si no queda ninguno, cero enseguida si corrió
    /// uno y quedan, o un plazo si quedan y no pudo tomar ninguno (sin lugar, con el anillo de claves sin verificar o de otra
    /// versión).
    /// </summary>
    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
