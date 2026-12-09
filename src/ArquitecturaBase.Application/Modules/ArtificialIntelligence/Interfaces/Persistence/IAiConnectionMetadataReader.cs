using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;

public interface IAiConnectionMetadataReader
{
    Task<AiConnectionMetadataRow> FindMetadataAsync(CancellationToken cancellationToken);
}
