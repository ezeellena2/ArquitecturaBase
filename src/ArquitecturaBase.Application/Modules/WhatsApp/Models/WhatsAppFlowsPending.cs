namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Aviso de RabbitMQ para avanzar operaciones pendientes de publicación de Flows en Meta (ADR 0050, MW4); no transporta contenido.
/// </summary>
public sealed record WhatsAppFlowsPending;
