using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;

internal sealed class HelpdeskRequestRepository(ApplicationDbContext dbContext) : IHelpdeskRequestRepository
{
    public void Add(HelpdeskRequest request)
    {
        dbContext.RequireTransaction();
        dbContext.Set<HelpdeskRequest>().Add(request);
    }

    public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>().Include(request => request.Attachments)
            .SingleOrDefaultAsync(request => request.Id == requestId, cancellationToken);

    /// <summary>
    /// <c>FOR NO KEY UPDATE SKIP LOCKED</c>: toma la fila sin esperar a nadie y, si otra transacción la tiene, sigue sin ella.
    /// Así dos hosts nunca reservan el mismo pedido a la vez; después de la reserva lo protegen el dueño y el vencimiento de la
    /// fila. No traba las capturas que apuntan al pedido. Dura lo que la transacción de quien llama; sin ella, lanza.
    /// </summary>
    public async Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        // Sin componer la consulta: el lock tiene que ir en la consulta que se manda tal cual.
        var locked = await dbContext.Set<HelpdeskRequest>()
            .FromSql($"""SELECT * FROM "HelpdeskRequests" WHERE "Id" = {requestId} FOR NO KEY UPDATE SKIP LOCKED""")
            .ToListAsync(cancellationToken);
        return locked.SingleOrDefault();
    }

    public async Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticketKeys);
        if (ticketKeys.Count == 0) return [];

        var keys = ticketKeys.ToArray();
        return await dbContext.Set<HelpdeskRequest>().Include(request => request.SupportComments)
            .Where(request => request.TicketKey != null && keys.Contains(request.TicketKey))
            .ToListAsync(cancellationToken);
    }

    public async Task LockAsync(Guid requestId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"HelpdeskRequests\" WHERE \"Id\" = {requestId} FOR UPDATE", cancellationToken);
    }

    public async Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        dbContext.RequireTransaction();

        var fileIds = request.Attachments.Select(attachment => attachment.StoredFileId).ToList();
        if (request.VideoFileId is { } videoFileId) fileIds.Add(videoFileId);

        dbContext.Set<HelpdeskRequest>().Remove(request);
        if (fileIds.Count > 0)
        {
            var files = await dbContext.Set<StoredFile>().Where(file => fileIds.Contains(file.Id)).ToListAsync(cancellationToken);
            dbContext.Set<StoredFile>().RemoveRange(files);
        }
    }
}
