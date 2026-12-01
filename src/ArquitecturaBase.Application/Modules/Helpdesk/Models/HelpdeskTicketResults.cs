namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

// Los resultados de IHelpdeskTicketClient. Incierto: 408, 429, 5xx, timeout o falla de red, y el efecto pudo hacerse.
// Rechazado: el resto de las respuestas que no son 2xx, y el efecto no se hizo. Ninguno lleva el cuerpo de la respuesta.

/// <summary>El alta del ticket: su clave (<c>SOP-132</c>), incierta o rechazada.</summary>
public abstract record HelpdeskTicketCreateResult
{
    private HelpdeskTicketCreateResult() { }

    public sealed record Created(string Key) : HelpdeskTicketCreateResult;

    public sealed record Uncertain : HelpdeskTicketCreateResult;

    public sealed record Rejected(int StatusCode) : HelpdeskTicketCreateResult;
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
