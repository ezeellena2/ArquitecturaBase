using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;

public interface IAiConnectionCheckRepository
{
    Task<AiConnectionCheck?> GetAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken);
    /// <summary>Whether a check started after <paramref name="sinceUtc"/> is still pending, from any operator.</summary>
    Task<bool> ExistsPendingAsync(DateTime sinceUtc, CancellationToken cancellationToken);
    void Add(AiConnectionCheck check);
    Task DeleteStartedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken);
}

public interface IAiConnectionCheckReader
{
    Task<AiConnectionCheckRow?> FindAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken);
    /// <summary>The latest check of the connection at <paramref name="revision"/>, from any operator.</summary>
    Task<AiConnectionCheckRow?> FindLatestAsync(long revision, CancellationToken cancellationToken);
}
