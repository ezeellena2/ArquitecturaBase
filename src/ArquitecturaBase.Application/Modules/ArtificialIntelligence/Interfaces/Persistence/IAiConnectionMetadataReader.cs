using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;

public interface IAiConnectionMetadataReader
{
    Task<AiConnectionMetadata> FindMetadataAsync(CancellationToken cancellationToken);
}
