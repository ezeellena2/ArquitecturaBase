using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Un pedido como lo lee la lista: la clave del ticket (null mientras no existe), el tipo, el estado del envío, la categoría
/// del ticket en Jira (null hasta la primera consulta), el nombre de quien pidió (la copia guardada en la fila al crear), quién
/// es (nadie en un pedido «Sistema»), si tiene novedades sin ver y de dónde vino.
/// </summary>
public sealed record HelpdeskRequestRow(
    Guid Id,
    string? TicketKey,
    HelpdeskRequestType Type,
    string Title,
    DateTime CreatedAtUtc,
    HelpdeskRequestState State,
    HelpdeskTicketStatus? TicketStatus,
    string RequesterName,
    Guid? RequesterUserId,
    bool HasNews,
    bool FollowerHasNews = false,
    HelpdeskRequestOrigin Origin = HelpdeskRequestOrigin.App)
{
    public override string ToString() => $"HelpdeskRequestRow {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}

/// <summary>El pedido que ya creó una propuesta de un canal: su id, de quién es y la clave del ticket si ya llegó.</summary>
public sealed record HelpdeskProposalRequestRow(Guid Id, Guid? RequesterUserId, string? TicketKey)
{
    public override string ToString() => $"HelpdeskProposalRequestRow {{ Id = {Id}, TicketKey = {TicketKey} }}";
}

/// <summary>El acceso al soporte desde un canal para una persona, envuelto como respuesta del servicio.</summary>
public sealed record HelpdeskChannelAccessResponse(ArquitecturaBase.Application.Models.Assistant.SupportRequestAccess Access)
{
    public override string ToString() => Access.ToString();
}
