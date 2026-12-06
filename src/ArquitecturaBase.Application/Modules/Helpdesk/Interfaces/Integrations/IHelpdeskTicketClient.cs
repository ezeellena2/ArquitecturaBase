using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>
/// El sistema de tickets del soporte (Jira Cloud, REST v3). Cada llamada va una sola vez, sin reintentos automáticos:
/// los reintentos son del worker del envío. Lo esperado vuelve como resultado, nunca como excepción: un resultado incierto
/// (408, 429, 5xx, timeout o falla de red) puede haber hecho el efecto; uno rechazado (el resto de los 4xx), no.
/// Sólo la cancelación de quien llama sale como <see cref="OperationCanceledException"/>.
/// </summary>
public interface IHelpdeskTicketClient
{
    /// <summary>
    /// Crea el ticket con el borrador y, si la IA los eligió, con su componente y su prioridad. Si Jira rechaza sólo esos
    /// campos, el resultado es <see cref="HelpdeskTicketCreateResult.ClassificationRejected"/>.
    /// </summary>
    Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken);

    /// <summary>
    /// Las opciones de la clasificación con IA (fase 5) para un pedido de tipo <paramref name="type"/>: los componentes y las
    /// prioridades que acepta el alta de su tipo de incidencia, leídos por páginas de la metadata del alta, cada uno con su id,
    /// su nombre y su descripción. Un campo que no está en la pantalla de alta deja su lista vacía. Si una llamada falla, no se
    /// pudieron leer.
    /// </summary>
    Task<HelpdeskClassificationOptionsResult> ListClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken);

    /// <summary>
    /// Busca en el proyecto del soporte el ticket con la etiqueta (<c>pedido-&lt;id&gt;</c>). Sólo una búsqueda que Jira
    /// respondió sin resultados es <c>NotFound</c>: una rechazada no lo asegura y vuelve incierta, para no crear otro ticket.
    /// </summary>
    Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken);

    /// <summary>Los nombres de los adjuntos del ticket, para no subir dos veces la misma captura.</summary>
    Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken);

    /// <summary>Sube un adjunto al ticket con su nombre estable, leyendo <paramref name="content"/> una vez.</summary>
    Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
        CancellationToken cancellationToken, TimeSpan? timeout = null);

    /// <summary>
    /// Los tickets del proyecto del soporte con la etiqueta <paramref name="label"/> (la de la instalación) que cambiaron en
    /// los últimos <paramref name="changedWithinMinutes"/> minutos del reloj de Jira (todos, con null), con la categoría de su
    /// estado. Lee todas las páginas; si una falla, el resultado entero es incierto o rechazado.
    /// </summary>
    Task<HelpdeskTicketChangesResult> ListChangedAsync(string label, int? changedWithinMinutes, CancellationToken cancellationToken);

    /// <summary>
    /// Los comentarios del ticket que son para la persona, sin <c>#cliente</c> (la regla es de
    /// <c>HelpdeskSupportComment.TextForCustomer</c>). Los demás no salen de acá.
    /// </summary>
    Task<HelpdeskCustomerCommentsResult> ListCustomerCommentsAsync(string key, CancellationToken cancellationToken);

    /// <summary>
    /// Pregunta si el ticket existe en Jira y en qué estado está (<c>GET /rest/api/3/issue/{key}?fields=status,statuscategorychangedate</c>):
    /// la categoría de su estado y cuándo cambió; 404 es eliminado.
    /// </summary>
    Task<HelpdeskTicketPresenceResult> CheckTicketAsync(string key, CancellationToken cancellationToken);

    /// <summary>
    /// Vuelve a «Por hacer» el ticket si está «Listo» (fase 6): lee la categoría de su estado y sólo si es «Listo» pide sus
    /// transiciones y usa la primera que lleva a un estado de la categoría «Por hacer». Si no estaba «Listo», no lo mueve.
    /// </summary>
    Task<HelpdeskTicketReopenResult> ReopenAsync(string key, CancellationToken cancellationToken);

    /// <summary>El comentario del ticket que lleva <paramref name="marker"/>; una lectura rechazada vuelve incierta, para no comentar dos veces.</summary>
    Task<HelpdeskCommentFindResult> FindCommentAsync(string key, string marker, CancellationToken cancellationToken);

    /// <summary>Crea en el ticket el comentario del borrador.</summary>
    Task<HelpdeskCommentCreateResult> CommentAsync(string key, HelpdeskCommentDraft draft, CancellationToken cancellationToken);
}
