using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

internal sealed class HelpdeskSyncReader(ApplicationDbContext dbContext) : IHelpdeskSyncReader
{
    public Task<HelpdeskSyncStatusRow> FindStatusAsync(CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskSync>().AsNoTracking().Where(sync => sync.Id == HelpdeskSync.SingletonId)
            .Select(sync => new HelpdeskSyncStatusRow(sync.SyncRevision, sync.PendingRequestId, sync.RequestedAtUtc, sync.LastQueryFailed,
                sync.QueriedAtUtc))
            .SingleAsync(cancellationToken);

    public Task<bool> ExistsScheduledTicketsAsync(DateTime confirmationCutoffUtc, DateTime? activeSinceUtc,
        CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>().AnyAsync(request =>
            request.State == HelpdeskRequestState.Received && request.TicketKey != null
            && (request.TicketStatus == null || request.TicketStatus == HelpdeskTicketStatus.ToDo
                || request.TicketStatus == HelpdeskTicketStatus.InProgress
                || request.TicketStatus == HelpdeskTicketStatus.Done && request.ClosedAtUtc > confirmationCutoffUtc
                    && (request.ConfirmedAtUtc == null || request.ConfirmedAtUtc < request.ClosedAtUtc)
                    && request.Origin != HelpdeskRequestOrigin.System && request.Type == HelpdeskRequestType.Problem)
            && (activeSinceUtc == null || request.CreatedAtUtc >= activeSinceUtc || request.ModifiedAtUtc >= activeSinceUtc),
            cancellationToken);
}
