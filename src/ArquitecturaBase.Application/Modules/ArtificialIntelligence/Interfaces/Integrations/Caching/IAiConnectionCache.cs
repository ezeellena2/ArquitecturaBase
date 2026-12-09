using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;

public interface IAiConnectionCache
{
    Task<AiConnectionResponse> FindMetadataAsync(CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<AiModelResponse>>> ListSavedModelsAsync(AiProvider provider, long revision, CancellationToken cancellationToken);
    Task InvalidateAsync(CancellationToken cancellationToken);
}
