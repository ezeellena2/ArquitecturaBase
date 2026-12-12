using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Readers;
internal sealed class AiConnectionCheckReader(ApplicationDbContext dbContext) : IAiConnectionCheckReader
{
    public Task<AiConnectionCheckRow?> FindAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
        Rows(dbContext.Set<AiConnectionCheck>().AsNoTracking().Where(x => x.OperatorId == operatorId && x.RequestId == requestId))
            .SingleOrDefaultAsync(cancellationToken);
    public Task<AiConnectionCheckRow?> FindLatestAsync(long revision, CancellationToken cancellationToken) =>
        Rows(dbContext.Set<AiConnectionCheck>().AsNoTracking().Where(x => x.ConnectionRevision == revision)
            .OrderByDescending(x => x.StartedAtUtc).ThenByDescending(x => x.Id)).FirstOrDefaultAsync(cancellationToken);

    private static IQueryable<AiConnectionCheckRow?> Rows(IQueryable<AiConnectionCheck> checks) => checks.Select(x => (AiConnectionCheckRow?)new AiConnectionCheckRow(
        x.RequestId, x.Provider, x.Model, x.Endpoint, x.ConnectionRevision, x.State, x.ConnectionStep, x.ToolCallStep, x.ToolResultStep, x.FailureCode,
        x.InputTokens, x.OutputTokens, x.StartedAtUtc, x.FinishedAtUtc));
}
