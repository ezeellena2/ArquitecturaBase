using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

// Los resultados de IHelpdeskTicketClient. Incierto: 408, 429, 5xx, timeout o falla de red, y el efecto pudo hacerse.
// Rechazado: el resto de las respuestas que no son 2xx, y el efecto no se hizo. Ninguno lleva el cuerpo de la respuesta.

/// <summary>El alta del ticket: su clave (<c>SOP-132</c>), incierta, rechazada o rechazada por la clasificación.</summary>
public abstract record HelpdeskTicketCreateResult
{
    private HelpdeskTicketCreateResult() { }

    public sealed record Created(string Key) : HelpdeskTicketCreateResult;

    public sealed record Uncertain : HelpdeskTicketCreateResult;

    public sealed record Rejected(int StatusCode) : HelpdeskTicketCreateResult;

    /// <summary>
    /// Jira no aceptó la clasificación (fase 5): un 400 cuyos errores nombran sólo el componente o la prioridad que llevaba el
    /// alta. Es cierto, no hay ticket: el alta se puede repetir enseguida sin ellos.
    /// </summary>
    public sealed record ClassificationRejected : HelpdeskTicketCreateResult;
}

/// <summary>
/// Las opciones de la clasificación (fase 5): los componentes del proyecto del soporte, sin los archivados, y las
/// prioridades de su esquema, cada uno con su id, su nombre y su descripción. Si no se leen, <see cref="Unavailable"/> puede
/// pasar (408, 429, 5xx, timeout o falla de red) y <see cref="Refused"/> es cierto: pedirlas otra vez daría lo mismo.
/// </summary>
public abstract record HelpdeskClassificationOptionsResult
{
    private HelpdeskClassificationOptionsResult() { }

    public sealed record Listed(HelpdeskClassificationOptions Options) : HelpdeskClassificationOptionsResult
    {
        public override string ToString() =>
            $"Listed {{ Components = {Options.Components.Count}, Priorities = {Options.Priorities.Count} }}";
    }

    public sealed record Unavailable : HelpdeskClassificationOptionsResult;

    /// <summary>Jira rechazó la lectura con otro 4xx (su código), o contestó algo que no se lee (sin código).</summary>
    public sealed record Refused(int? StatusCode) : HelpdeskClassificationOptionsResult;
}

/// <summary>La búsqueda por etiqueta: la clave del ticket, ninguno o incierta.</summary>
public abstract record HelpdeskTicketFindResult
{
    private HelpdeskTicketFindResult() { }

    public sealed record Found(string Key) : HelpdeskTicketFindResult;

    public sealed record NotFound : HelpdeskTicketFindResult;

    public sealed record Uncertain : HelpdeskTicketFindResult;
}

/// <summary>Los nombres de los adjuntos del ticket, incierta o rechazada.</summary>
public abstract record HelpdeskTicketAttachmentsResult
{
    private HelpdeskTicketAttachmentsResult() { }

    public sealed record Listed(IReadOnlyList<string> FileNames) : HelpdeskTicketAttachmentsResult
    {
        public override string ToString() => $"Listed {{ FileNames = [{string.Join(", ", FileNames)}] }}";
    }

    public sealed record Uncertain : HelpdeskTicketAttachmentsResult;

    public sealed record Rejected(int StatusCode) : HelpdeskTicketAttachmentsResult;
}

/// <summary>La subida de un adjunto: hecha, incierta o rechazada.</summary>
public abstract record HelpdeskTicketAttachResult
{
    private HelpdeskTicketAttachResult() { }

    public sealed record Attached : HelpdeskTicketAttachResult;

    public sealed record Uncertain : HelpdeskTicketAttachResult;

    public sealed record Rejected(int StatusCode) : HelpdeskTicketAttachResult;
}

/// <summary>Un ticket de la instalación que cambió: su clave, la categoría de su estado y cuándo cambió esa categoría en Jira.</summary>
public sealed record HelpdeskTicketChange(string Key, HelpdeskTicketStatus Status, DateTime? StatusCategoryChangedAtUtc = null);

/// <summary>
/// Volver a «Por hacer» un ticket «Listo» (fase 6, JT61): reabierto; ya abierto, si su estado no era «Listo» y no se movió (así
/// un reintento no lo reabre dos veces); rechazado con certeza, por un 4xx (403 sin «Transicionar incidencias») o, sin estado,
/// porque no hay una transición a «Por hacer»; o incierto (408, 429, 5xx, timeout o falla de red), que pudo haberlo movido.
/// </summary>
public abstract record HelpdeskTicketReopenResult
{
    private HelpdeskTicketReopenResult() { }

    public sealed record Reopened : HelpdeskTicketReopenResult;

    public sealed record AlreadyOpen : HelpdeskTicketReopenResult;

    public sealed record Rejected(int? StatusCode) : HelpdeskTicketReopenResult;

    public sealed record Uncertain : HelpdeskTicketReopenResult;
}

/// <summary>
/// Si un ticket existe en Jira al abrir su pedido o cuando vuelve la falla de un pedido «Sistema»
/// (<c>GET /rest/api/3/issue/{key}?fields=status,statuscategorychangedate</c>): si existe, con la categoría de su estado y cuándo cambió.
/// </summary>
public abstract record HelpdeskTicketPresenceResult
{
    private HelpdeskTicketPresenceResult() { }

    public sealed record Exists(HelpdeskTicketStatus Status, DateTime? StatusCategoryChangedAtUtc = null) : HelpdeskTicketPresenceResult;

    public sealed record NotFound : HelpdeskTicketPresenceResult;

    public sealed record Unavailable : HelpdeskTicketPresenceResult;
}

/// <summary>Los tickets de la etiqueta de la instalación que cambiaron en la ventana, incierta o rechazada.</summary>
public abstract record HelpdeskTicketChangesResult
{
    private HelpdeskTicketChangesResult() { }

    public sealed record Listed(IReadOnlyList<HelpdeskTicketChange> Tickets) : HelpdeskTicketChangesResult
    {
        public override string ToString() => $"Listed {{ Tickets = [{string.Join(", ", Tickets.Select(ticket => ticket.Key))}] }}";
    }

    public sealed record Uncertain : HelpdeskTicketChangesResult;

    public sealed record Rejected(int StatusCode) : HelpdeskTicketChangesResult;
}

/// <summary>
/// Los comentarios de un ticket que son para la persona (empiezan con <c>#cliente</c>), sin la marca; incierta o rechazada.
/// Los demás comentarios no salen del cliente.
/// </summary>
public abstract record HelpdeskCustomerCommentsResult
{
    private HelpdeskCustomerCommentsResult() { }

    public sealed record Listed(IReadOnlyList<HelpdeskSupportCommentContent> Comments) : HelpdeskCustomerCommentsResult
    {
        public override string ToString() => $"Listed {{ Comments = {Comments.Count} }}";
    }

    public sealed record Uncertain : HelpdeskCustomerCommentsResult;

    public sealed record Rejected(int StatusCode) : HelpdeskCustomerCommentsResult;
}

/// <summary>La búsqueda de un comentario por su marca: su id, ninguno o incierta (también si Jira la rechazó, para no comentar dos veces).</summary>
public abstract record HelpdeskCommentFindResult
{
    private HelpdeskCommentFindResult() { }

    public sealed record Found(string Id) : HelpdeskCommentFindResult;

    public sealed record NotFound : HelpdeskCommentFindResult;

    public sealed record Uncertain : HelpdeskCommentFindResult;
}

/// <summary>El alta de un comentario: su id, incierta o rechazada.</summary>
public abstract record HelpdeskCommentCreateResult
{
    private HelpdeskCommentCreateResult() { }

    public sealed record Created(string Id) : HelpdeskCommentCreateResult;

    public sealed record Uncertain : HelpdeskCommentCreateResult;

    public sealed record Rejected(int StatusCode) : HelpdeskCommentCreateResult;
}
