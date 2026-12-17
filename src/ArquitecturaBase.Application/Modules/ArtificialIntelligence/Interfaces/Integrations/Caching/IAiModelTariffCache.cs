using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;

public interface IAiModelTariffCache
{
    Task<IReadOnlyList<AiModelTariffResponse>> ListPublicTariffsAsync(CancellationToken cancellationToken);
}
