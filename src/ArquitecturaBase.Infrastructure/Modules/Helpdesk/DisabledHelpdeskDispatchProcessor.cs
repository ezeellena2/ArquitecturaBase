using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

internal sealed class DisabledHelpdeskDispatchProcessor : IHelpdeskDispatchProcessor
{
    public Task DispatchClassifiedAsync(Guid requestId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ProcessDueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
