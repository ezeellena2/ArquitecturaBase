namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Aviso sin contenido para despertar el despacho de pedidos y respuestas de Soporte a Jira (MW5, ADR 0039). Cuando llega desde el
/// cierre de una operación de clasificación (<c>helpdesk-classification</c>), lleva el id del pedido clasificado para despacharlo sin
/// esperar.
/// </summary>
public sealed record HelpdeskDispatchesPending(Guid? ClassifiedRequestId = null);
