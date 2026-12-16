using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;

/// <summary>Executes the Jira sync message after the message is delivered after commit.</summary>
public sealed class HelpdeskSyncPendingHandler(IHelpdeskSyncRoundService service)
{
    public Task HandleAsync(HelpdeskSyncPending message, CancellationToken cancellationToken) =>
        service.RunAsync(message, cancellationToken);
}
