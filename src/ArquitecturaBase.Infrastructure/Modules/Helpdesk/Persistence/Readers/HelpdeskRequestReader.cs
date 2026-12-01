using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

internal sealed class HelpdeskRequestReader(ApplicationDbContext dbContext) : IHelpdeskRequestReader
{
    public async Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new { request.Id, request.TicketKey, request.Type, request.Title, request.CreatedAtUtc, request.State })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new HelpdeskRequestResponse(row.Id, row.TicketKey, HelpdeskRequestCodes.Of(row.Type), row.Title, row.CreatedAtUtc,
                HelpdeskRequestCodes.Of(row.State));
    }
}
