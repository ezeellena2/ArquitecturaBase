using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Channels;

internal sealed class HelpdeskSupportRequestChannel(IHelpdeskChannelRequestService service) : ISupportRequestChannel
{
    public async Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
        (await service.FindAccessAsync(requesterUserId, cancellationToken)).Access;

    public Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken) =>
        service.CreateAsync(request, cancellationToken);
}
