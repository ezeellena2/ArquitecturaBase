using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// ADR 0046: the two units of work of a check. Reserve, under the connection's lock, answers a repeated request with what it stored, refuses
/// a second check while one is pending, and records the new one as pending before any call; Complete records what the probe observed.
/// </summary>
internal sealed class AiConnectionCheckSteps(IUnitOfWork unitOfWork, IAiConnectionRepository connections, IAiConnectionCheckRepository checks,
    AiConnectionCandidatePolicy credentials, TimeProvider timeProvider) : IAiConnectionCheckSteps
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public Task<Result<AiConnectionCheckReservationResponse>> ReserveAsync(CheckAiConnectionRequest request, Guid operatorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return unitOfWork.ExecuteInTransactionAsync(ct => ReserveCoreAsync(request, operatorId, ct), CommitPolicy.OnSuccess, cancellationToken);
    }

    private async Task<Result<AiConnectionCheckReservationResponse>> ReserveCoreAsync(CheckAiConnectionRequest request, Guid operatorId, CancellationToken ct)
    {
        await connections.LockAsync(ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await checks.GetAsync(operatorId, request.RequestId, ct) is { } previous)
            return new AiConnectionCheckReservationResponse(AiConnectionCheckResponse.Of(previous, now), null);
        var connection = await connections.GetAsync(ct);
        if ((connection?.Revision ?? 0) != request.ExpectedRevision) return AiConnectionErrors.RevisionConflict;
        if (connection is null || !AiProviders.IsSupported(connection.Provider) || connection.ProtectedApiKey is null
            || string.IsNullOrWhiteSpace(connection.Model)) return AiConnectionCheckErrors.ModelRequired;
        var row = new AiConnectionRow(connection.Provider, connection.Model, connection.ProtectedApiKey, connection.Enabled, connection.Revision)
            { Endpoint = connection.Endpoint };
        if (!credentials.CanReveal(row)) return AiConnectionErrors.CredentialUnavailable;
        if (await checks.ExistsPendingAsync(now - AiConnectionCheck.Deadline, ct)) return AiConnectionCheckErrors.InProgress;
        await checks.DeleteStartedBeforeAsync(now - Retention, ct);
        var check = AiConnectionCheck.Start(request.RequestId, operatorId, row.Provider, row.Model, row.Endpoint, row.Revision, now);
        checks.Add(check);
        return new AiConnectionCheckReservationResponse(AiConnectionCheckResponse.Of(check, now), row);
    }

    public Task<Result<AiConnectionCheckResponse>> CompleteAsync(Guid requestId, Guid operatorId, AiConnectionProbeOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var check = await checks.GetAsync(operatorId, requestId, ct);
            if (check is null) return AiConnectionCheckErrors.NotFound;
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var closed = outcome.Uncertain ? check.MarkUncertain(outcome.FailureCode ?? AiAssistantErrors.ProviderUncertain.Code, now)
                : check.Complete(outcome.Connection, outcome.ToolCall, outcome.ToolResult, outcome.FailureCode, outcome.InputTokens, outcome.OutputTokens, now);
            return closed.IsFailure ? closed.Error : Result.Success(AiConnectionCheckResponse.Of(check, now));
        }, CommitPolicy.OnSuccess, cancellationToken);
    }
}
