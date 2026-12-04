using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Los pedidos abiertos de la empresa parecidos al título que se va escribiendo en «Nuevo pedido» (SO40-A).</summary>
public interface IHelpdeskSimilarRequestService
{
    Task<Result<IReadOnlyList<HelpdeskSimilarRequestResponse>>> ListAsync(
        ListSimilarHelpdeskRequestsRequest request,
        CancellationToken cancellationToken);
}
