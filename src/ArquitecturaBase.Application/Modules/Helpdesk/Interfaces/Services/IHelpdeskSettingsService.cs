using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

public interface IHelpdeskSettingsService
{
    Task<Result<HelpdeskSettingsResponse>> GetAsync(CancellationToken cancellationToken);
    Task<Result<HelpdeskSettingsResponse>> UpdateAsync(UpdateHelpdeskSettingsRequest request, CancellationToken cancellationToken);
}
