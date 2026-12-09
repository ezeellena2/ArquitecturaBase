using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

public interface IHelpdeskSyncReader
{
    Task<HelpdeskSyncStatusRow> FindStatusAsync(CancellationToken cancellationToken);

    Task<bool> ExistsScheduledTicketsAsync(DateTime confirmationCutoffUtc, CancellationToken cancellationToken);
}
