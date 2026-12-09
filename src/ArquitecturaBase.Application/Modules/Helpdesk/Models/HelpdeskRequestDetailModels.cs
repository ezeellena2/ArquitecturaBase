using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>Una captura del pedido como la lee el detalle: el id de su archivo guardado y su tipo.</summary>
public sealed record HelpdeskCaptureRow(Guid FileId, string ContentType);

public sealed record HelpdeskVideoDetailRow(Guid FileId, string ContentType, long Size);

/// <summary>Un comentario del soporte que le llega a quien pidió: su id, el texto sin la marca y cuándo se escribió en Jira.</summary>
public sealed record HelpdeskSupportCommentRow(Guid Id, string Text, DateTime WrittenAtUtc)
{
    public override string ToString() => $"HelpdeskSupportCommentRow {{ Id = {Id}, Text = [REDACTED] }}";
}

/// <summary>Una respuesta o adhesión de alguien de la empresa, con su autor y el estado de su envío a Jira.</summary>
public sealed record HelpdeskReplyRow(
    Guid Id,
    string Text,
    DateTime CreatedAtUtc,
    HelpdeskReplyState State,
    HelpdeskReplyKind Kind = HelpdeskReplyKind.Reply,
    Guid? AuthorUserId = null,
    string AuthorName = "")
{
    public override string ToString() => $"HelpdeskReplyRow {{ Id = {Id}, Kind = {Kind}, State = {State}, Text = [REDACTED] }}";
}

/// <summary>
/// El pedido entero como lo lee el detalle: sus datos, quién pidió, si quien lo lee lo sigue y cuándo hubo novedades para cada uno,
/// las capturas en su orden, los comentarios del soporte y las respuestas, y lo que necesita «¿Se arregló?» (la resolución en
/// <see cref="ClosedAtUtc"/> y la última confirmación). El <see cref="ToString"/> no muestra el contenido.
/// </summary>
public sealed record HelpdeskRequestDetailRow(
    Guid Id,
    string? TicketKey,
    HelpdeskRequestType Type,
    string Title,
    string Description,
    DateTime CreatedAtUtc,
    HelpdeskRequestState State,
    HelpdeskTicketStatus? TicketStatus,
    Guid? RequesterUserId,
    string RequesterName,
    DateTime? NewsAtUtc,
    IReadOnlyList<HelpdeskCaptureRow> Captures,
    IReadOnlyList<HelpdeskSupportCommentRow> SupportComments,
    IReadOnlyList<HelpdeskReplyRow> Replies,
    HelpdeskVideoDetailRow? Video = null,
    HelpdeskRequestOrigin Origin = HelpdeskRequestOrigin.App,
    bool IsFollowing = false,
    DateTime? FollowerNewsAtUtc = null,
    DateTime? ClosedAtUtc = null,
    DateTime? ConfirmedAtUtc = null)
{
    public override string ToString() => $"HelpdeskRequestDetailRow {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Content = [REDACTED] }}";
}

/// <summary>El archivo de una captura o video y el contexto del pedido, para abrirlo sólo a quien puede verlo.</summary>
public sealed record HelpdeskCaptureFileRow(
    Guid? RequesterUserId,
    string StorageKey,
    string ContentType,
    HelpdeskRequestState State = HelpdeskRequestState.Received,
    string? TicketKey = "SOP-1",
    HelpdeskTicketStatus? TicketStatus = null,
    bool IsFollowing = false,
    bool IsVideo = false);
