using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// Los límites de la consulta a Jira, cada uno en su método porque cada método público abre uno solo (ADR 0001):
/// reservarla antes de llamar a Jira y, después, guardar lo que trajo o anotar que falló. Los corre
/// <see cref="IHelpdeskSyncService"/>; el HTTP queda entre uno y otro, sin transacción.
/// </summary>
public interface IHelpdeskSyncSteps
{
    /// <summary>
    /// Toma la fila de la consulta y empieza una si pasó un minuto desde la anterior. Dentro del minuto no cambia nada: éxito
    /// con null si la última anduvo, o <c>Helpdesk.Sync.JiraUnavailable</c> si falló.
    /// </summary>
    Task<Result<HelpdeskSyncQueryResponse?>> ReserveAsync(CancellationToken cancellationToken);

    /// <summary>Anota que la consulta falló (sólo cuenta si es la última que empezó): no toca ningún pedido.</summary>
    Task<Result> FailAsync(HelpdeskSyncQueryResponse query, CancellationToken cancellationToken);

    /// <summary>
    /// Guarda el estado y los comentarios de los tickets en sus pedidos, salvo que una consulta más nueva ya haya guardado: lo
    /// de ésta es más viejo.
    /// </summary>
    Task<Result> SaveAsync(HelpdeskSyncQueryResponse query, IReadOnlyList<HelpdeskSyncedTicketResponse> tickets, CancellationToken cancellationToken);

    /// <summary>Marca el pedido como eliminado en Jira con la fecha de cierre de ese momento, dentro de su único límite.</summary>
    Task<Result> MarkDeletedAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Toma la consulta puntual del ticket del pedido si pasó un minuto desde la anterior, dentro de su único límite.</summary>
    Task<Result<bool>> StartTicketCheckAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// La consulta puntual del ticket del pedido «Sistema» de esa falla (fase 6), dentro de su único límite: sólo con ticket, sin
    /// «Listo» ni eliminado guardado y si pasó un minuto desde la anterior, que anota; si no, null.
    /// </summary>
    Task<Result<HelpdeskSystemTicketCheckResponse?>> StartSystemTicketCheckAsync(string fingerprint, CancellationToken cancellationToken);

    /// <summary>Guarda en el pedido el estado y los comentarios que trajo la consulta puntual de su ticket, dentro de su único límite.</summary>
    Task<Result> ApplyTicketAsync(Guid requestId, HelpdeskSyncedTicketResponse ticket, CancellationToken cancellationToken);
}
