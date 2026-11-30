using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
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
}
