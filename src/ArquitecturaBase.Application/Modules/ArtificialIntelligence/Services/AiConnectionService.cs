using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
internal sealed class AiConnectionService(IAiConnectionReader reader, IUnitOfWork unitOfWork, IAiConnectionCache cache,
    IRequestValidator validator, AiConnectionUpdatePolicy update, AiConnectionLastCheckPolicy lastCheck,
    ICurrentUser currentUser, ILogger<AiConnectionService> logger) : IAiConnectionService
{
    public Task<Result<AiConnectionResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiConnectionResponse>>(logger, "GetAiConnection", async () =>
            await lastCheck.WithLastCheckAsync(await cache.FindMetadataAsync(cancellationToken), cancellationToken));
    public Task<Result<AiConnectionChangeResponse>> GetChangeAsync(Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiConnectionChangeResponse>>(logger, "GetAiConnectionChange", async () =>
        {
            if (currentUser.UserId is not { } userId) return AiConnectionErrors.SessionRequired;
            var change = await reader.FindChangeAsync(userId, requestId, cancellationToken);
            return change is null ? AiConnectionErrors.ChangeNotFound : Result.Success(change);
        });
    public Task<Result<AiConnectionChangeResponse>> UpdateAsync(UpdateAiConnectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<AiConnectionChangeResponse>>(logger, "UpdateAiConnection", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } error) return error;
            if (currentUser.UserId is not { } userId) return AiConnectionErrors.SessionRequired;
            var result = await unitOfWork.ExecuteInTransactionAsync(ct => update.ApplyAsync(request, userId, ct),
                CommitPolicy.OnSuccess, cancellationToken);
            if (result.IsSuccess)
            {
                await cache.InvalidateAsync(CancellationToken.None);
            }
            return result;
        });
    }
}
