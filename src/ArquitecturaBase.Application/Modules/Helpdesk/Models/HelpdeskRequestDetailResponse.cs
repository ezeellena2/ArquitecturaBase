using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El detalle de un pedido: el estado que se ve (<see cref="HelpdeskRequestCodes.Shown"/>), quién pidió, si es de quien lo abre,
/// la descripción, las capturas y la conversación en orden de fecha. <c>origin</c> va sólo en un pedido de WhatsApp. El <see cref="ToString"/> no muestra el contenido.
/// </summary>
public sealed record HelpdeskRequestDetailResponse(
    Guid Id,
    string? TicketKey,
    string Type,
    string Title,
    DateTime CreatedAtUtc,
    string State,
    string RequesterName,
    bool IsMine,
    string Description,
    IReadOnlyList<HelpdeskCaptureResponse> Captures,
    IReadOnlyList<HelpdeskMessageResponse> Messages,
    HelpdeskCaptureResponse? Video = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Origin = null)
{
    public override string ToString() => $"HelpdeskRequestDetailResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}

/// <summary>Una captura: el id de su archivo, que se abre en <c>captures/{id}</c>, y su tipo (<c>image/png</c> o <c>image/jpeg</c>).</summary>
public sealed record HelpdeskCaptureResponse(Guid Id, string ContentType);

/// <summary>
/// Un mensaje de la conversación: <c>support</c> (lo que escribió el soporte, sin estado) o <c>requester</c> (una respuesta de
/// quien pidió, con su estado de envío <c>sending</c>, <c>sent</c> o <c>failed</c>).
/// </summary>
public sealed record HelpdeskMessageResponse(Guid Id, string Author, string Text, DateTime CreatedAtUtc, string? State)
{
    public override string ToString() => $"HelpdeskMessageResponse {{ Id = {Id}, Author = {Author}, State = {State}, Text = [REDACTED] }}";
}

/// <summary>El contenido de una captura y su tipo; quien lo recibe cierra el flujo.</summary>
public sealed record HelpdeskCaptureFileResponse(Stream Content, string ContentType);
