using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Los pedidos al soporte, seguidos con sus capturas. Se agregan dentro del límite del alta.</summary>
public interface IHelpdeskRequestRepository
{
    void Add(HelpdeskRequest request);

    Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// El pedido, sin sus capturas, con la fila tomada hasta el fin de la transacción de quien llama; null si no existe o si
    /// otra transacción la tiene (no la espera). Exige la transacción.
    /// </summary>
    Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Los pedidos con esas claves de ticket, seguidos con sus comentarios del soporte, para aplicar una consulta a Jira.</summary>
    Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken);

    /// <summary>Toma la fila del pedido con <c>FOR UPDATE</c> hasta el fin de la transacción, para serializar borrados o escrituras.</summary>
    Task LockAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Borra en la transacción el pedido (con sus respuestas, comentarios y adjuntos) y sus filas <c>StoredFile</c>.</summary>
    Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken);
}
