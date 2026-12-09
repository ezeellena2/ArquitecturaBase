using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

public interface IHelpdeskSyncQueueService
{
    Task<Result<HelpdeskRefreshResponse>> RequestAsync(Guid? requestId, bool statusOnly, CancellationToken cancellationToken);

    Task RequestScheduledAsync(CancellationToken cancellationToken);

    Task<bool> IsCurrentAsync(Guid messageId, CancellationToken cancellationToken);

    Task<Result> CompleteAsync(Guid messageId, bool failed, CancellationToken cancellationToken);
}
