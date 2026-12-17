using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;

public interface IAiWorkloadService
{
    Task<Result<AiWorkloadEstimateResponse>> GetAsync(CancellationToken cancellationToken);
}
