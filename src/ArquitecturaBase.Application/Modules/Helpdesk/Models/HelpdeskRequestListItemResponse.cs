using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Una fila de «Mis pedidos»: la clave del ticket (null mientras no existe), el tipo (<c>problem</c>, <c>improvement</c>) y
/// el estado que se ve (<see cref="HelpdeskRequestCodes.Shown"/>: <c>sending</c>, <c>received</c>, <c>inProgress</c>,
/// <c>resolved</c>, <c>failed</c>, <c>deleted</c>) como texto, y quién pidió (también en «Míos», porque mezcla propios y seguidos;
/// no sale si la cuenta no tiene nombre). <c>hasNews</c> es de quien lista y sólo sale en el JSON cuando es verdadero.
/// </summary>
public sealed record HelpdeskRequestListItemResponse(
    Guid Id,
    string? TicketKey,
    string Type,
    string Title,
    DateTime CreatedAtUtc,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequesterName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HasNews = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Origin = null)
{
    public override string ToString() => $"HelpdeskRequestListItemResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}
