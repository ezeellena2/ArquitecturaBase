namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Una fila de «Mis pedidos»: la clave del ticket (null mientras no existe), el tipo (<c>problem</c>, <c>improvement</c>) y
/// el estado del envío (<c>sending</c>, <c>received</c>, <c>failed</c>) como texto, y quién pidió sólo en «De todos».
/// </summary>
public sealed record HelpdeskRequestListItemResponse(
    Guid Id,
    string? TicketKey,
    string Type,
    string Title,
    DateTime CreatedAtUtc,
    string State,
    string? RequesterName)
{
    public override string ToString() => $"HelpdeskRequestListItemResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}
