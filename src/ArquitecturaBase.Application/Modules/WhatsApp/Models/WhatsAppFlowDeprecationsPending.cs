namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Aviso de RabbitMQ para retirar Flows publicados cuyas versiones dejaron de usarse y ya no tienen trabajo abierto (ADR 0050, MW4).
/// </summary>
public sealed record WhatsAppFlowDeprecationsPending;
