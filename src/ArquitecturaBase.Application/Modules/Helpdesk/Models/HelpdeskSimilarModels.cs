using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>La búsqueda de pedidos parecidos mientras se escribe el título en «Nuevo pedido» (SO40-A).</summary>
public sealed record ListSimilarHelpdeskRequestsRequest(string? Title)
{
    public override string ToString() => "ListSimilarHelpdeskRequestsRequest { Title = [REDACTED] }";
}

/// <summary>La fila abierta que proyecta el lector de pedidos parecidos.</summary>
public sealed record HelpdeskSimilarRequestRow(
    Guid Id,
    string TicketKey,
    string Title,
    HelpdeskRequestState State,
    HelpdeskTicketStatus? TicketStatus);

/// <summary>Cada pedido abierto parecido en «Nuevo pedido»: su id, la clave del ticket, el título y el estado que se ve.</summary>
public sealed record HelpdeskSimilarRequestResponse(Guid Id, string TicketKey, string Title, string State);
