using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

public interface IHelpdeskSettingsRepository
{
    Task LockAsync(CancellationToken cancellationToken);
    Task<HelpdeskSettings?> GetAsync(CancellationToken cancellationToken);
    void Add(HelpdeskSettings settings);
}
