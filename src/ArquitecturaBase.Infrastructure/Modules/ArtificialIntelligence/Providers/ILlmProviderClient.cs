using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
/// <summary>The catalog of one provider: an authenticated GET (or pages of them), never a billable call.</summary>
internal interface ILlmProviderClient
{
    AiProvider Provider { get; }
    Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken);
}
