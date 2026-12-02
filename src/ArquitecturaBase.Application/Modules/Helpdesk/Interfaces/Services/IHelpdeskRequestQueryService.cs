using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>La lista «Mis pedidos» y el detalle de un pedido, que leen sólo la base de la instalación (nunca Jira).</summary>
public interface IHelpdeskRequestQueryService
{
    /// <summary>
    /// Los pedidos de quien pide, o con <c>scope=all</c> los de todos con quién pidió cada uno, que exige
    /// <c>helpdesk.readall</c> (403 sin él).
    /// </summary>
    Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// El pedido con su conversación y sus capturas. Uno ajeno, sin <c>helpdesk.readall</c>, es <c>Helpdesk.Request.NotFound</c>.
    /// Abrir uno propio con novedades las borra.
    /// </summary>
    Task<Result<HelpdeskRequestDetailResponse>> GetAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>El contenido de una captura del pedido, con la misma regla de quién lo ve; abrirla no borra lo nuevo.</summary>
    Task<Result<HelpdeskCaptureFileResponse>> OpenCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken);
}
