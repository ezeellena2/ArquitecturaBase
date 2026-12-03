using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableSupportRequestChannel : ISupportRequestChannel
{
    public Task<SupportRequestAccess> FindAccessAsync(Guid personUserId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SupportRequestAccess.NotInstalled);
    }

    public Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Result<SupportRequestCreatedResponse>>(SupportRequestChannelErrors.NotInstalled);
    }
}
