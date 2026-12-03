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
    Task<Result> RefreshAsync(CancellationToken cancellationToken, Guid? requestId = null);
}
