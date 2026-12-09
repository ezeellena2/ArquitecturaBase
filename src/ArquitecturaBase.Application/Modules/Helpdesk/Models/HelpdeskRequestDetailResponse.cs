using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El detalle de un pedido: el estado que se ve (<see cref="HelpdeskRequestCodes.Shown"/>), quién pidió (no sale si la cuenta no
/// tiene nombre, como <c>authorName</c> en un mensaje), si es de quien lo abre,
/// si lo sigue, qué acciones ofrece (<c>canJoin</c>, <c>canReply</c>), la descripción, las capturas y la conversación en orden de
/// fecha. <c>video</c> va sólo cuando hay, <c>origin</c> sólo en un pedido de WhatsApp, y los booleanos nuevos sólo cuando son verdaderos. El <see cref="ToString"/>
/// no muestra el contenido.
/// </summary>
public sealed record HelpdeskRequestDetailResponse(
    Guid Id,
    string? TicketKey,
    string Type,
    string Title,
    DateTime CreatedAtUtc,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequesterName,
    bool IsMine,
    string Description,
    IReadOnlyList<HelpdeskCaptureResponse> Captures,
    IReadOnlyList<HelpdeskMessageResponse> Messages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HelpdeskVideoResponse? Video = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Origin = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsFollowing = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CanJoin = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CanReply = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CanConfirm = false)
{
    public override string ToString() => $"HelpdeskRequestDetailResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}

/// <summary>Una captura: el id de su archivo, que se abre en <c>captures/{id}</c>, y su tipo (<c>image/png</c> o <c>image/jpeg</c>).</summary>
public sealed record HelpdeskCaptureResponse(Guid Id, string ContentType);

/// <summary>
/// Un mensaje de la conversación: <c>support</c> (lo que escribió el soporte, sin estado) o <c>requester</c> (una respuesta o una
/// adhesión <c>kind = meToo</c> de alguien de la empresa, con <c>authorName</c>, <c>isMine</c> cuando es de quien abre y su estado
/// de envío <c>sending</c>, <c>sent</c> o <c>failed</c>).
/// </summary>
public sealed record HelpdeskMessageResponse(
    Guid Id,
    string Author,
    string Text,
    DateTime CreatedAtUtc,
    string? State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AuthorName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsMine = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind = null)
{
    public override string ToString() => $"HelpdeskMessageResponse {{ Id = {Id}, Author = {Author}, State = {State}, Kind = {Kind}, Text = [REDACTED] }}";
}

/// <summary>El contenido de una captura y su tipo; quien lo recibe cierra el flujo.</summary>
public sealed record HelpdeskCaptureFileResponse(Stream Content, string ContentType);

/// <summary>El video privado de un pedido, con su tamaño en bytes.</summary>
public sealed record HelpdeskVideoResponse(Guid Id, string ContentType, long Size);
