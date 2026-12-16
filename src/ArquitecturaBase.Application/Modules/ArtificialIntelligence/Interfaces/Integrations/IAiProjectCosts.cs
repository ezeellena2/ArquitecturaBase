using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;

public interface IAiProjectCosts
{
    /// <summary>Null when disabled, empty on transport failure, null amount for an unavailable provider.</summary>
    Task<IReadOnlyList<AiProjectCostResponse>?> ReadAsync(string month, CancellationToken cancellationToken);
}
