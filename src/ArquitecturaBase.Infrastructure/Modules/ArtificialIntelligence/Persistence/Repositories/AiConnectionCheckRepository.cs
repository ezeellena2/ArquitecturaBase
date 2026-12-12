using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Repositories;
// ADR 0046: the checks are written under the connection's lock, which the steps take first.
internal sealed class AiConnectionCheckRepository(ApplicationDbContext dbContext) : IAiConnectionCheckRepository
{
    public Task<AiConnectionCheck?> GetAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<AiConnectionCheck>().SingleOrDefaultAsync(x => x.OperatorId == operatorId && x.RequestId == requestId, cancellationToken);
    public Task<bool> ExistsPendingAsync(DateTime sinceUtc, CancellationToken cancellationToken) =>
        dbContext.Set<AiConnectionCheck>().AnyAsync(x => x.State == AiConnectionCheckState.Pending && x.StartedAtUtc >= sinceUtc, cancellationToken);
    public void Add(AiConnectionCheck check) { dbContext.RequireTransaction(); dbContext.Set<AiConnectionCheck>().Add(check); }
    public async Task DeleteStartedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        var expired = await dbContext.Set<AiConnectionCheck>().Where(x => x.StartedAtUtc < cutoffUtc).OrderBy(x => x.StartedAtUtc).Take(100)
            .ToListAsync(cancellationToken);
        dbContext.Set<AiConnectionCheck>().RemoveRange(expired);
    }
}
