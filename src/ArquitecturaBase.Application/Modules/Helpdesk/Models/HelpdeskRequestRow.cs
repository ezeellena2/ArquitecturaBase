using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Un pedido como lo lee la lista: la clave del ticket (null mientras no existe), el tipo, el estado del envío y el nombre
/// de quien pidió, la copia guardada en la fila al crear.
/// </summary>
public sealed record HelpdeskRequestRow(
    Guid Id,
    string? TicketKey,
    HelpdeskRequestType Type,
    string Title,
    DateTime CreatedAtUtc,
    HelpdeskRequestState State,
    string RequesterName)
{
    public override string ToString() => $"HelpdeskRequestRow {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}
