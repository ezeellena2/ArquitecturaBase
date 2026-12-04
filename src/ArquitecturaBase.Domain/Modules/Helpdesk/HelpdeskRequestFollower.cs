using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>
/// Una persona que se sumó a un pedido abierto con «A mí también me pasa» (ADR 0036, fase 4): sigue el pedido como propio y
/// tiene su propio <see cref="NewsAtUtc"/> cuando llega un comentario del soporte o cambia el estado del ticket.
/// </summary>
public sealed class HelpdeskRequestFollower : Entity
{
    private HelpdeskRequestFollower() { }

    public Guid RequestId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTime? NewsAtUtc { get; private set; }

    internal static HelpdeskRequestFollower Create(Guid requestId, Guid userId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        return new() { RequestId = requestId, UserId = userId };
    }

    internal void MarkNews(DateTime nowUtc) => NewsAtUtc = nowUtc;

    internal void MarkSeen() => NewsAtUtc = null;
}
