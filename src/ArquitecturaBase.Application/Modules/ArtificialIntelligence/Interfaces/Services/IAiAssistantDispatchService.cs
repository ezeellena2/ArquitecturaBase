using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;

public interface IAiAssistantDispatchService
{
    Task<Result<AiAssistantClaimResponse?>> ClaimAsync(CancellationToken cancellationToken);
    Task<Result<bool>> BeginProviderStepAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken);
    Task<Result> RecordProgressAsync(AiAssistantClaimResponse claim, AiAssistantAdvanceResponse progress, CancellationToken cancellationToken);
    Task<Result> CompleteAsync(AiAssistantClaimResponse claim, AiAssistantAdvanceResponse completion, CancellationToken cancellationToken);
    Task<Result> FailAsync(AiAssistantClaimResponse claim, string failureCode, bool uncertain, CancellationToken cancellationToken, LlmConversationUsage? usage = null);
    /// <summary>
    /// I12: the copy that stops gives back the turn it took without a reserved step, pending again for another copy (true). One canceled,
    /// past its deadline or with a step closes instead (false).
    /// </summary>
    Task<Result<bool>> ReleaseAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken);

    /// <summary>
    /// ADR 0039: closes the turn at its time if it is still open, a pending one past its wait or a running one past its deadline and
    /// grace, and its channel hears of it in the same unit of work. One not due yet, already closed or unknown stays as it is.
    /// </summary>
    Task<Result> ExpireAsync(Guid turnId, CancellationToken cancellationToken);
}
