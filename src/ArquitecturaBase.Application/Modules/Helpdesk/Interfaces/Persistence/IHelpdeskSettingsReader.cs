using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

public interface IHelpdeskSettingsReader
{
    Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken);
}
