using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;

public interface IAiBusinessInformationCache
{
    Task<AiBusinessInformationResponse> FindAsync(CancellationToken cancellationToken);
    Task InvalidateAsync(CancellationToken cancellationToken);
}
