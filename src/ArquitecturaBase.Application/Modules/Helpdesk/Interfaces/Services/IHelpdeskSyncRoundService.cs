using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Ejecuta la ronda de Jira reclamada por el mensaje durable.</summary>
public interface IHelpdeskSyncRoundService
{
    Task RunAsync(HelpdeskSyncPending message, CancellationToken cancellationToken);
}
