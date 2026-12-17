using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiConnectionUpdatePolicy(IAiConnectionRepository repository, AiConnectionCandidatePolicy policy, AiConnectionChangeRecorder recorder)
{
    public async Task<Result<AiConnectionChangeResponse>> ApplyAsync(UpdateAiConnectionRequest request, Guid operatorId, CancellationToken ct)
    {
        await repository.LockAsync(ct);
        var previous = await repository.GetChangeAsync(operatorId, request.RequestId, ct);
        if (previous is not null)
            return recorder.Matches(request, previous) ? Result.Success(recorder.Response(previous)) : AiConnectionErrors.RequestConflict;
        var connection = await repository.GetAsync(ct);
        var current = connection is null ? new AiConnectionRow(AiProvider.OpenAI, "", null, false, 0)
            : new AiConnectionRow(connection.Provider, connection.Model, connection.ProtectedApiKey, connection.Enabled, connection.Revision)
                { Endpoint = connection.Endpoint };
        if (current.Revision != request.ExpectedRevision) return AiConnectionErrors.RevisionConflict;
        var credential = policy.Resolve(current, request.Provider, request.CredentialChange, request.ApiKey, request.Endpoint);
        if (credential.IsFailure) return credential.Error;
        var created = connection is null;
        connection ??= AiConnection.Create();
        // RC1-A: without the days in the request, the saved ones stay, never beyond the installation's ceiling.
        var retentionDays = request.ConversationRetentionDays ?? Math.Min(connection.ConversationRetentionDays, recorder.RetentionCeilingDays);
        var quota = request.ResetHomeDailyQuota ? null : request.HomeDailyQuota ?? connection.HomeDailyQuota;
        var result = connection.Update(request.Provider, request.Model, credential.Value,
            request.CredentialChange != AiCredentialChange.Remove && request.Enabled, retentionDays, recorder.RetentionCeilingDays, request.Endpoint,
            quota, recorder.InstallationDailyQuota);
        if (result.IsFailure) return result.Error;
        if (created) repository.Add(connection);
        await repository.DeleteExpiredChangesAsync(ct);
        var receipt = recorder.Create(request, operatorId, connection);
        repository.AddChange(receipt);
        return recorder.Response(receipt);
    }
}
