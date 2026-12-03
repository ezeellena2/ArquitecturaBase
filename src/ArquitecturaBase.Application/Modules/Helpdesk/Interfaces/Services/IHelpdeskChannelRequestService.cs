using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

public interface IHelpdeskChannelRequestService
{
    Task<HelpdeskChannelAccessResponse> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken);

    Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken);
}
