using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;

/// <summary>Executes the Jira sync message after Wolverine releases the committed outbox.</summary>
public sealed class HelpdeskSyncPendingHandler(IHelpdeskSyncRoundService service)
{
    public Task HandleAsync(HelpdeskSyncPending message, CancellationToken cancellationToken) =>
        service.RunAsync(message, cancellationToken);
}
