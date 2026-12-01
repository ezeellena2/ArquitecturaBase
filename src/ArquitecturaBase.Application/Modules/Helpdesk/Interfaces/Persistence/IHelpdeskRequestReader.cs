using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Lecturas sin seguimiento de los pedidos; van siempre a la base, así ven lo que confirmó el worker.</summary>
public interface IHelpdeskRequestReader
{
    Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Una página de pedidos con la búsqueda, los filtros y el orden de <paramref name="request"/> (ya validados). Con
    /// <paramref name="requesterUserId"/>, sólo los de esa persona; con null, los de todos.
    /// </summary>
    Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, CancellationToken cancellationToken);
}
