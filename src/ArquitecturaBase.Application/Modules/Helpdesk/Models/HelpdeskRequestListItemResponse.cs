using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Una fila de «Mis pedidos»: la clave del ticket (null mientras no existe), el tipo (<c>problem</c>, <c>improvement</c>) y
/// el estado que se ve (<see cref="HelpdeskRequestCodes.Shown"/>: <c>sending</c>, <c>received</c>, <c>inProgress</c>,
/// <c>resolved</c>, <c>failed</c>) como texto, y quién pidió sólo en «De todos». <c>hasNews</c> es verdadero sólo en un pedido
/// propio con novedades sin ver y, para no cambiarle la forma a quien no las pide, sólo sale en el JSON cuando es verdadero.
/// </summary>
public sealed record HelpdeskRequestListItemResponse(
    Guid Id,
    string? TicketKey,
    string Type,
    string Title,
    DateTime CreatedAtUtc,
    string State,
    string? RequesterName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HasNews = false)
{
    public override string ToString() => $"HelpdeskRequestListItemResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}
