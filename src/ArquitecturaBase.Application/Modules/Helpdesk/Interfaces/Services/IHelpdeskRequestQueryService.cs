using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>La lista «Mis pedidos», que lee sólo la base de la instalación (nunca Jira).</summary>
public interface IHelpdeskRequestQueryService
{
    /// <summary>
    /// Los pedidos de quien pide, o con <c>scope=all</c> los de todos con quién pidió cada uno, que exige
    /// <c>helpdesk.readall</c> (403 sin él).
    /// </summary>
    Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request, CancellationToken cancellationToken);
}
