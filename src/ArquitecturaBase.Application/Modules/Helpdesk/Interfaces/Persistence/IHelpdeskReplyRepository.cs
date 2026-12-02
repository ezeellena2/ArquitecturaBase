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
}
