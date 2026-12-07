namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>
/// Aviso de Wolverine de que hay un turno del asistente por correr (ADR 0039). Lleva sólo el id del turno, que el alta publica con
/// él; su handler corre el siguiente pendiente, en una cola de tantos a la vez como lugares tiene el asistente.
/// </summary>
public sealed record AiAssistantTurnPending(Guid TurnId);
