using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Los pedidos al soporte, seguidos con sus capturas. Se agregan dentro del límite del alta.</summary>
public interface IHelpdeskRequestRepository
{
    void Add(HelpdeskRequest request);

    Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken);
}
