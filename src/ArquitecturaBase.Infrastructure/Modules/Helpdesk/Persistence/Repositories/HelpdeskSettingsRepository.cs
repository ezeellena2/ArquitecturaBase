using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;

internal sealed class HelpdeskSettingsRepository(ApplicationDbContext dbContext) : IHelpdeskSettingsRepository
{
    public Task LockAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([HelpdeskAdvisoryLockKeys.Settings], cancellationToken);

    public Task<HelpdeskSettings?> GetAsync(CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskSettings>().SingleOrDefaultAsync(settings => settings.Id == HelpdeskSettings.SingletonId, cancellationToken);

    public void Add(HelpdeskSettings settings)
    {
        dbContext.RequireTransaction();
        dbContext.Set<HelpdeskSettings>().Add(settings);
    }
}
