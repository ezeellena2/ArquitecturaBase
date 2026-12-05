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

    /// <summary>Toma un lock transaccional por solicitante para serializar el conteo horario de pedidos en la base.</summary>
    Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken);

    /// <summary>Borra en la transacción el pedido (con sus respuestas, comentarios y adjuntos) y sus filas <c>StoredFile</c>.</summary>
    Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken);

    /// <summary>Toma sin esperar el lock de la retención de pedidos cerrados; devuelve <c>true</c> si otra copia ya lo tiene.</summary>
    Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Hasta <paramref name="limit"/> pedidos cerrados vencidos que no esperan «¿Se arregló?» ni tienen una respuesta sin enviar, el más
    /// viejo primero.
    /// </summary>
    Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit,
        CancellationToken cancellationToken);

    /// <summary>Borra en la transacción varios pedidos (con sus hijos) y todas sus filas <c>StoredFile</c>.</summary>
    Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken);

    /// <summary>
    /// Toma, antes de leer, el lock de la falla (su huella) y el de los pedidos «Sistema» nuevos de ese día UTC (fase 6), hasta el fin de
    /// la transacción: los hosts con la misma falla se turnan, y el tope del día se cuenta y se cumple de a uno. Exige la transacción.
    /// </summary>
    Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken);

    /// <summary>
    /// El pedido «Sistema» de esa falla, seguido y con la fila tomada hasta el fin de la transacción, para contarla o reabrirlo (fase 6);
    /// null si todavía no hay uno. Exige la transacción.
    /// </summary>
    Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken);

    /// <summary>Cuántos pedidos «Sistema» se crearon desde <paramref name="sinceUtc"/>, inclusive: el tope de nuevos por día (fase 6).</summary>
    Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken);
}
