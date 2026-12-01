using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>
/// El sistema de tickets del soporte (Jira Cloud, REST v3). Cada llamada va una sola vez, sin reintentos automáticos:
/// los reintentos son del worker del envío. Lo esperado vuelve como resultado, nunca como excepción: un resultado incierto
/// (408, 429, 5xx, timeout o falla de red) puede haber hecho el efecto; uno rechazado (el resto de los 4xx), no.
/// Sólo la cancelación de quien llama sale como <see cref="OperationCanceledException"/>.
/// </summary>
public interface IHelpdeskTicketClient
{
    /// <summary>Crea el ticket con el borrador.</summary>
    Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken);

    /// <summary>
    /// Busca en el proyecto del soporte el ticket con la etiqueta (<c>pedido-&lt;id&gt;</c>). Sólo una búsqueda que Jira
    /// respondió sin resultados es <c>NotFound</c>: una rechazada no lo asegura y vuelve incierta, para no crear otro ticket.
    /// </summary>
    Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken);

    /// <summary>Los nombres de los adjuntos del ticket, para no subir dos veces la misma captura.</summary>
    Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken);

    /// <summary>Sube un adjunto al ticket con su nombre estable, leyendo <paramref name="content"/> una vez.</summary>
    Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
        CancellationToken cancellationToken);
}
