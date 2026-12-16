namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>
/// Aviso de RabbitMQ programado para cuando vence un turno del asistente (ADR 0050): al aceptarlo, para cuando deja de esperar
/// lugar, y al reclamarlo, para su plazo más la gracia. A su hora, si sigue sin cerrar, se cierra y avisa a su canal.
/// </summary>
public sealed record AiAssistantTurnDue(Guid TurnId);
