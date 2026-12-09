using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Reads owner-confirmed unused versions and shares the definition's selection lock with the channel.</summary>
public interface IStructuredFormRetirementSource
{
    Task LockSelectionAsync(Guid definitionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<StructuredFormVersionReference>> ListUnusedAsync(IReadOnlyCollection<StructuredFormVersionReference> candidates,
        CancellationToken cancellationToken);
}
