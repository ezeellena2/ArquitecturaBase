namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Un pedido reservado para enviarlo a Jira: el dueño de la reserva (nuevo en cada una), la clave del ticket si ya existe,
/// si el intento anterior quedó incierto (entonces se busca antes de crear), el ticket que se crearía y las capturas con su
/// nombre estable. Sale de la fila al reservar; el <see cref="ToString"/> no muestra el contenido.
/// </summary>
public sealed record HelpdeskDispatchWorkResponse(
    Guid RequestId,
    Guid Owner,
    string? TicketKey,
    bool SearchFirst,
    HelpdeskTicketDraft Draft,
    IReadOnlyList<HelpdeskDispatchCapture> Captures,
    HelpdeskDispatchCapture? Video = null)
{
    public override string ToString() =>
        $"HelpdeskDispatchWorkResponse {{ RequestId = {RequestId}, TicketKey = {TicketKey}, SearchFirst = {SearchFirst}, Captures = {Captures.Count}, HasVideo = {Video is not null}, Content = [REDACTED] }}";
}

/// <summary>Una captura para adjuntar: su nombre estable en Jira, la clave en el almacenamiento privado y su tipo.</summary>
public sealed record HelpdeskDispatchCapture(string FileName, string StorageKey, string ContentType);

/// <summary>
/// Una respuesta reservada para mandarla a Jira: el dueño de la reserva, el ticket, si el intento anterior quedó incierto
/// (entonces se busca la marca antes de comentar) y el comentario. El <see cref="ToString"/> no muestra el contenido.
/// </summary>
public sealed record HelpdeskReplyWorkResponse(Guid ReplyId, Guid Owner, string TicketKey, bool SearchFirst, HelpdeskCommentDraft Draft)
{
    public override string ToString() =>
        $"HelpdeskReplyWorkResponse {{ ReplyId = {ReplyId}, TicketKey = {TicketKey}, SearchFirst = {SearchFirst}, Content = [REDACTED] }}";
}

/// <summary>Lo que devuelve el efecto de una respuesta: cómo terminó y, si quedó entregada, el id del comentario.</summary>
public sealed record HelpdeskReplySendResponse(HelpdeskDispatchOutcome Outcome, string? CommentId);

/// <summary>Lo que devuelve el efecto para la confirmación.</summary>
public sealed record HelpdeskSendResponse(HelpdeskDispatchOutcome Outcome);

/// <summary>Cómo terminó el efecto: todo en Jira, un resultado que pudo haber creado el ticket, o un fallo cierto.</summary>
public enum HelpdeskDispatchOutcome
{
    /// <summary>El ticket y todas sus capturas están en Jira.</summary>
    Delivered,

    /// <summary>El alta o la búsqueda no respondieron con certeza: el intento siguiente busca antes de crear.</summary>
    Uncertain,

    /// <summary>Jira rechazó el alta, o faltan capturas: se reintenta con la espera creciente.</summary>
    Failed,
}

/// <summary>Una captura del pedido con el archivo guardado: su orden, el archivo, la clave en el almacenamiento y el tipo.</summary>
public sealed record HelpdeskAttachmentFileRow(int Position, Guid StoredFileId, string StorageKey, string ContentType);

/// <summary>El video del pedido con su archivo guardado: el archivo, la clave en el almacenamiento y su tipo.</summary>
public sealed record HelpdeskVideoFileRow(Guid StoredFileId, string StorageKey, string ContentType);
