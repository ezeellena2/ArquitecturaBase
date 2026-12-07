using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;

internal sealed class HelpdeskReplyRepository(ApplicationDbContext dbContext) : IHelpdeskReplyRepository
{
    public void Add(HelpdeskReply reply)
    {
        dbContext.RequireTransaction();
        dbContext.Set<HelpdeskReply>().Add(reply);
    }

    public Task<HelpdeskReply?> GetAsync(Guid replyId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskReply>().SingleOrDefaultAsync(reply => reply.Id == replyId, cancellationToken);

    /// <summary>
    /// <c>FOR NO KEY UPDATE SKIP LOCKED</c>, como la reserva del pedido: dos hosts nunca reservan la misma respuesta a la vez,
    /// y después la protegen el dueño y el vencimiento de la fila. Dura lo que la transacción de quien llama; sin ella, lanza.
    /// </summary>
    public async Task<HelpdeskReply?> GetForDispatchAsync(Guid replyId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        // Sin componer la consulta: el lock tiene que ir en la consulta que se manda tal cual.
        var locked = await dbContext.Set<HelpdeskReply>()
            .FromSql($"""SELECT * FROM "HelpdeskReplies" WHERE "Id" = {replyId} FOR NO KEY UPDATE SKIP LOCKED""")
            .ToListAsync(cancellationToken);
        return locked.SingleOrDefault();
    }

    public Task<bool> ExistsRecurredSinceAsync(Guid requestId, DateTime? sinceUtc, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskReply>().AnyAsync(reply => reply.RequestId == requestId && reply.Kind == HelpdeskReplyKind.Recurred
            && (sinceUtc == null || reply.CreatedAtUtc >= sinceUtc), cancellationToken);

    public Task<bool> ExistsUnsentAsync(Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskReply>().AnyAsync(reply => reply.RequestId == requestId && reply.State != HelpdeskReplyState.Sent, cancellationToken);
}
