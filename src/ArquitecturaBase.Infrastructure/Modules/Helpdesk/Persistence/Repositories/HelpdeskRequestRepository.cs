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
        dbContext.Set<HelpdeskRequest>()
            .Include(request => request.Attachments)
            .Include(request => request.Followers)
            .AsSplitQuery()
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
        return await dbContext.Set<HelpdeskRequest>()
            .Include(request => request.SupportComments)
            .Include(request => request.Followers)
            .AsSplitQuery()
            .Where(request => request.TicketKey != null && keys.Contains(request.TicketKey))
            .ToListAsync(cancellationToken);
    }

    public async Task LockAsync(Guid requestId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"HelpdeskRequests\" WHERE \"Id\" = {requestId} FOR UPDATE", cancellationToken);
    }

    public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([HelpdeskAdvisoryLockKeys.Requester(requesterUserId)], cancellationToken);

    public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RemoveRangeAsync([request], cancellationToken);
    }

    public async Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) =>
        !await dbContext.TryAcquireAdvisoryLockAsync(HelpdeskAdvisoryLockKeys.Retention, cancellationToken);

    public async Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc,
        int limit, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        return await dbContext.Set<HelpdeskRequest>().Include(request => request.Attachments)
            .Where(request => request.State == HelpdeskRequestState.Received
                && (request.TicketStatus == HelpdeskTicketStatus.Done || request.TicketStatus == HelpdeskTicketStatus.Deleted)
                && request.ClosedAtUtc != null
                && request.ClosedAtUtc <= retentionCutoffUtc
                && !(request.Origin != HelpdeskRequestOrigin.System
                    && request.Type == HelpdeskRequestType.Problem
                    && request.TicketStatus == HelpdeskTicketStatus.Done
                    && request.ClosedAtUtc > confirmationCutoffUtc
                    && (request.ConfirmedAtUtc == null || request.ConfirmedAtUtc < request.ClosedAtUtc))
                // On a resolved ticket, a reply that has not reached Jira yet keeps retrying and would be lost; on one deleted in Jira it never will.
                && (request.TicketStatus == HelpdeskTicketStatus.Deleted
                    || !dbContext.Set<HelpdeskReply>().Any(reply => reply.RequestId == request.Id && reply.State != HelpdeskReplyState.Sent)))
            .OrderBy(request => request.ClosedAtUtc)
            .ThenBy(request => request.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        return dbContext.AcquireAdvisoryLocksAsync(
            [HelpdeskAdvisoryLockKeys.SystemFailure(fingerprint), HelpdeskAdvisoryLockKeys.SystemRequestsOfDay(dayUtc)], cancellationToken);
    }

    /// <summary>
    /// <c>FOR UPDATE</c> en la misma lectura: quien cuenta o reabre lee el estado del ticket que dejó la última consulta o el último
    /// envío, no uno anterior. Dura lo que la transacción de quien llama; sin ella, lanza.
    /// </summary>
    public async Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        dbContext.RequireTransaction();

        // Sin componer la consulta: el lock tiene que ir en la consulta que se manda tal cual.
        var locked = await dbContext.Set<HelpdeskRequest>()
            .FromSql($"""SELECT * FROM "HelpdeskRequests" WHERE "FailureFingerprint" = {fingerprint} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return locked.SingleOrDefault();
    }

    public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>()
            .CountAsync(request => request.Origin == HelpdeskRequestOrigin.System && request.CreatedAtUtc >= sinceUtc, cancellationToken);

    public async Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requests);
        dbContext.RequireTransaction();
        if (requests.Count == 0) return;

        var fileIds = new HashSet<Guid>();
        foreach (var request in requests)
        {
            foreach (var attachment in request.Attachments) fileIds.Add(attachment.StoredFileId);
            if (request.VideoFileId is { } videoFileId) fileIds.Add(videoFileId);
        }

        dbContext.Set<HelpdeskRequest>().RemoveRange(requests);
        if (fileIds.Count > 0)
        {
            var ids = fileIds.ToArray();
            var files = await dbContext.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(cancellationToken);
            dbContext.Set<StoredFile>().RemoveRange(files);
        }
    }
}
