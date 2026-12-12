using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// ADR 0046: a step coordinator (ADR 0001, 2026-12-06 amendment), without a unit of work of its own: it reserves the check, calls the
/// provider with fictional data outside any transaction and records what it saw. A repeated request answers what was stored and never calls
/// again; a call cut off by the request is recorded as uncertain, never repeated.
/// </summary>
internal sealed class AiConnectionCheckService(IAiConnectionCheckSteps steps, IAiConnectionCheckReader reader, AiConnectionCandidatePolicy credentials,
    AiConnectionProbePolicy probe, IRequestValidator validator, ICurrentUser currentUser, TimeProvider timeProvider,
    ILogger<AiConnectionCheckService> logger) : IAiConnectionCheckService
{
    public Task<Result<AiConnectionCheckResponse>> CheckAsync(CheckAiConnectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<AiConnectionCheckResponse>>(logger, "CheckAiConnection", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } error) return error;
            if (currentUser.UserId is not { } operatorId) return AiConnectionErrors.SessionRequired;
            var reserved = await steps.ReserveAsync(request, operatorId, cancellationToken);
            if (reserved.IsFailure) return reserved.Error;
            if (reserved.Value.Connection is not { } connection) return reserved.Value.Check;
            var key = credentials.Reveal(connection.Scope, connection.ProtectedApiKey);
            var outcome = key.IsFailure
                ? new AiConnectionProbeOutcome(AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun, AiConnectionCheckStep.NotRun,
                    key.Error.Code, false, null, null)
                : await probe.RunAsync(connection, key.Value, cancellationToken);
            // What the provider answered is recorded even if the person left: the call was made.
            return await steps.CompleteAsync(request.RequestId, operatorId, outcome, CancellationToken.None);
        });
    }

    public Task<Result<AiConnectionCheckResponse>> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiConnectionCheckResponse>>(logger, "GetAiConnectionCheck", async () =>
        {
            if (currentUser.UserId is not { } operatorId) return AiConnectionErrors.SessionRequired;
            var check = await reader.FindAsync(operatorId, requestId, cancellationToken);
            return check is null ? AiConnectionCheckErrors.NotFound : check.ToResponse(timeProvider.GetUtcNow().UtcDateTime);
        });
}
