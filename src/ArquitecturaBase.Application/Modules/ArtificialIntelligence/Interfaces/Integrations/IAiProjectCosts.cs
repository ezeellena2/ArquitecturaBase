using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;

public interface IAiProjectCosts
{
    /// <summary>Null when disabled. A report with no amount means the provider was unavailable.</summary>
    Task<AiProjectCostResponse?> ReadAsync(string month, CancellationToken cancellationToken);
}
