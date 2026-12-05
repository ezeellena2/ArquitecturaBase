using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Un pedido reservado para enviarlo a Jira: el dueño de la reserva (nuevo en cada una), la clave del ticket si ya existe,
/// si el intento anterior quedó incierto (entonces se busca antes de crear), el ticket que se crearía (con la clasificación
/// guardada, si ya se decidió) y las capturas con su nombre estable. Sale de la fila al reservar; el <see cref="ToString"/> no
/// muestra el contenido.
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
    /// <summary>En qué iba la clasificación con IA al reservar (fase 5): sin decidir, pedida, clasificada o sin clasificar.</summary>
    public HelpdeskClassificationState ClassificationState { get; init; }

    /// <summary>
    /// Con la clasificación pedida, la operación con que se pidió, armada con lo guardado: con ella se consulta, se vuelve a pedir
    /// con el mismo id y se cancela. Null en los otros estados.
    /// </summary>
    public AssistantOperationRequest? ClassificationOperation { get; init; }

    public override string ToString() =>
        $"HelpdeskDispatchWorkResponse {{ RequestId = {RequestId}, TicketKey = {TicketKey}, SearchFirst = {SearchFirst}, Classification = {ClassificationState}, Captures = {Captures.Count}, HasVideo = {Video is not null}, Content = [REDACTED] }}";
}

/// <summary>
/// Lo que deja la clasificación antes del alta (fase 5): el pedido para el efecto, con la clasificación de su ticket en el
/// borrador, o cómo termina este intento sin llegar al alta (<see cref="Ended"/>): esperando a la IA o fallido, porque no se
/// pudieron leer las opciones de Jira.
/// </summary>
public sealed record HelpdeskClassificationResponse(HelpdeskDispatchWorkResponse Work, HelpdeskDispatchOutcome? Ended = null);

/// <summary>
/// Lo que guardó un límite de la clasificación (fase 5): la clasificación del ticket, si quedó decidida, o la operación pedida,
/// armada con lo guardado, para mandarla al motor después del límite.
/// </summary>
public sealed record HelpdeskClassificationStepResponse(HelpdeskTicketClassification? Classification, AssistantOperationRequest? Operation = null)
{
    /// <summary>Cuánto ocupan las opciones guardadas cuando solas no entran en lo que lee la IA, para el log; nunca su contenido.</summary>
    public HelpdeskClassificationOptionsSize? OversizedOptions { get; init; }
}

/// <summary>
/// Cuánto ocupan las opciones guardadas en el pedido a la IA: cuántos componentes y prioridades, y el largo del texto más corto
/// que arman, sin la descripción del pedido.
/// </summary>
public sealed record HelpdeskClassificationOptionsSize(int Components, int Priorities, int ShortestTextLength);

/// <summary>Una captura para adjuntar: su nombre estable en Jira, la clave en el almacenamiento privado y su tipo.</summary>
public sealed record HelpdeskDispatchCapture(string FileName, string StorageKey, string ContentType);

/// <summary>
/// Una respuesta reservada para mandarla a Jira: el dueño de la reserva, el ticket, si el intento anterior quedó incierto
/// (entonces se busca la marca antes de comentar) y el comentario. El <see cref="ToString"/> no muestra el contenido.
/// </summary>
public sealed record HelpdeskReplyWorkResponse(Guid ReplyId, Guid Owner, string TicketKey, bool SearchFirst, HelpdeskCommentDraft Draft,
    bool ReopensTicket = false)
{
    public override string ToString() =>
        $"HelpdeskReplyWorkResponse {{ ReplyId = {ReplyId}, TicketKey = {TicketKey}, SearchFirst = {SearchFirst}, Content = [REDACTED] }}";
}

/// <summary>
/// Lo que devuelve el efecto de una respuesta: cómo terminó, si quedó entregada el id del comentario y si movió el ticket a «Por
/// hacer» (fase 6), que es un hecho aunque el comentario no haya llegado.
/// </summary>
public sealed record HelpdeskReplySendResponse(HelpdeskDispatchOutcome Outcome, string? CommentId, bool Reopened = false);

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

    /// <summary>
    /// La clasificación con IA sigue pendiente (fase 5): se suelta la reserva sin contar un intento y se vuelve a mirar en unos
    /// segundos.
    /// </summary>
    Waiting,

    /// <summary>
    /// Jira no aceptó el componente o la prioridad: no hay ticket. El pedido queda sin clasificar y el alta se repite enseguida,
    /// sin ellos y sin contar un intento.
    /// </summary>
    ClassificationRejected,
}

/// <summary>Una captura del pedido con el archivo guardado: su orden, el archivo, la clave en el almacenamiento y el tipo.</summary>
public sealed record HelpdeskAttachmentFileRow(int Position, Guid StoredFileId, string StorageKey, string ContentType);

/// <summary>El video del pedido con su archivo guardado: el archivo, la clave en el almacenamiento y su tipo.</summary>
public sealed record HelpdeskVideoFileRow(Guid StoredFileId, string StorageKey, string ContentType);
