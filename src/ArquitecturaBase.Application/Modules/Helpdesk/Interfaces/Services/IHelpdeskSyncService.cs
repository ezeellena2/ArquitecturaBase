using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// La consulta a pedido a Jira (ADR 0036, enmienda): trae el estado de los tickets que cambiaron y sus comentarios
/// <c>#cliente</c> y los guarda en los pedidos. Como mucho una por minuto en la instalación; dentro del minuto repite el
/// resultado de la anterior sin llamar a Jira.
/// </summary>
public interface IHelpdeskSyncService
{
    /// <summary>
    /// Consulta a Jira si toca y guarda lo que trae. Éxito también cuando no toca (o con el módulo apagado);
    /// <c>Helpdesk.Sync.JiraUnavailable</c> si Jira no contestó: lo guardado no cambia.
    /// </summary>
    Task<Result> RefreshAsync(CancellationToken cancellationToken, Guid? requestId = null, Guid? actorUserId = null);

    /// <summary>
    /// La consulta puntual del ticket de un pedido «Sistema» cuando su falla vuelve (fase 6): si el pedido tiene ticket y lo guardado
    /// no está «Listo» ni eliminado, pregunta a Jira, una vez por minuto como mucho, y guarda su estado y sus comentarios si ya está
    /// «Listo» (o lo marca eliminado con 404), así la falla que vuelve lo reabre aunque nadie haya abierto Soporte. Éxito también
    /// cuando no toca o con el módulo apagado; <c>Helpdesk.Sync.JiraUnavailable</c> si Jira no contestó: lo guardado no cambia.
    /// </summary>
    Task<Result> RefreshSystemTicketAsync(string fingerprint, CancellationToken cancellationToken);
}
