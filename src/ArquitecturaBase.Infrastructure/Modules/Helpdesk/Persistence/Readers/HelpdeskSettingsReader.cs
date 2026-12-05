using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

internal sealed class HelpdeskSettingsReader(ApplicationDbContext dbContext) : IHelpdeskSettingsReader
{
    public async Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<HelpdeskSettings>().AsNoTracking().Where(settings => settings.Id == HelpdeskSettings.SingletonId)
            .Select(settings => new HelpdeskSettingsResponse(settings.MaxVideoMiB, settings.MaxRecordingMinutes,
                settings.ClosedRequestRetentionDays, settings.ConfirmationDays, settings.Revision))
            .SingleOrDefaultAsync(cancellationToken) ?? HelpdeskSettingsResponse.From(HelpdeskSettings.Create());
}
