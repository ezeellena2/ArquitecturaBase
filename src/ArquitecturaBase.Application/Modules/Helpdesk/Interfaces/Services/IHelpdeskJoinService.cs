using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Sumarse a un pedido abierto con «A mí también me pasa» (ADR 0036, fase 4).</summary>
public interface IHelpdeskJoinService
{
    Task<Result<HelpdeskMessageResponse>> JoinAsync(Guid requestId, JoinHelpdeskRequestRequest request, CancellationToken cancellationToken);
}
