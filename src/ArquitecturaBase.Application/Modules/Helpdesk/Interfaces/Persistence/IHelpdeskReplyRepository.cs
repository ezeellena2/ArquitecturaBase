using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Las respuestas de quien pidió, seguidas. Se agregan dentro del límite de la respuesta.</summary>
public interface IHelpdeskReplyRepository
{
    void Add(HelpdeskReply reply);

    Task<HelpdeskReply?> GetAsync(Guid replyId, CancellationToken cancellationToken);

    /// <summary>
    /// La respuesta, con la fila tomada hasta el fin de la transacción de quien llama; null si no existe o si otra
    /// transacción la tiene (no la espera). Exige la transacción.
    /// </summary>
    Task<HelpdeskReply?> GetForDispatchAsync(Guid replyId, CancellationToken cancellationToken);

    /// <summary>
    /// Si el pedido tiene una respuesta «Volvió a pasar» creada desde <paramref name="sinceUtc"/>, inclusive (con null, alguna): la falla
    /// de un pedido «Sistema» resuelto ya lo está reabriendo (fase 6).
    /// </summary>
    Task<bool> ExistsRecurredSinceAsync(Guid requestId, DateTime? sinceUtc, CancellationToken cancellationToken);

    /// <summary>Si el pedido tiene alguna respuesta que todavía no llegó a Jira (<c>Sending</c> o <c>Failed</c>).</summary>
    Task<bool> ExistsUnsentAsync(Guid requestId, CancellationToken cancellationToken);
}
