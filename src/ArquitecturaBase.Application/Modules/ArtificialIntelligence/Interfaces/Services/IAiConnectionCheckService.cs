using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;

/// <summary>ADR 0046: the voluntary check of the saved connection, with fictional data; it may consume the account's balance.</summary>
public interface IAiConnectionCheckService
{
    Task<Result<AiConnectionCheckResponse>> CheckAsync(CheckAiConnectionRequest request, CancellationToken cancellationToken);
    Task<Result<AiConnectionCheckResponse>> GetAsync(Guid requestId, CancellationToken cancellationToken);
}

/// <summary>The steps of a check, each its own unit of work: reserve before the provider, close after it.</summary>
public interface IAiConnectionCheckSteps
{
    Task<Result<AiConnectionCheckReservationResponse>> ReserveAsync(CheckAiConnectionRequest request, Guid operatorId, CancellationToken cancellationToken);
    Task<Result<AiConnectionCheckResponse>> CompleteAsync(Guid requestId, Guid operatorId, AiConnectionProbeOutcome outcome, CancellationToken cancellationToken);
}
