using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
/// <summary>The account's model catalog with a candidate key or the saved one, for its provider and destination; never saves.</summary>
public interface IAiModelCatalogService
{
    Task<Result<AiModelsResponse>> ListModelsAsync(ListAiModelsRequest request, CancellationToken cancellationToken);
}
