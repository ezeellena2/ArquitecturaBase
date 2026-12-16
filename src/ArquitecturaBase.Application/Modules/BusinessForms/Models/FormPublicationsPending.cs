namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

/// <summary>
/// Aviso de RabbitMQ para avanzar operaciones abiertas de publicación de formularios (ADR 0050, MW4); sólo transporta el identificador
/// opcional de la operación cuyo canal acaba de actualizar estado.
/// </summary>
public sealed record FormPublicationsPending(Guid? OperationId = null);
