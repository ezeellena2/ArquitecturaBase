using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

// ADR 0046: a connection nobody checked; Latest stands for the last check of a revision when a test needs one.
internal sealed class NoConnectionChecks : IAiConnectionCheckReader
{
    public static NoConnectionChecks Instance { get; } = new();
    public AiConnectionCheck? Latest { get; set; }
    public Task<AiConnectionCheckRow?> FindAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) => Task.FromResult<AiConnectionCheckRow?>(null);
    public Task<AiConnectionCheckRow?> FindLatestAsync(long revision, CancellationToken cancellationToken) =>
        Task.FromResult(Latest is { } check && check.ConnectionRevision == revision ? AiConnectionCheckRow.From(check) : null);
}
