using ArquitecturaBase.Application.Interfaces.Integrations.Jobs;
using ArquitecturaBase.Application.Models.Settings;

namespace ArquitecturaBase.Infrastructure.Jobs;

public sealed class ScheduledJobsChangedHandler(IScheduledJobsRuntime runtime)
{
    public Task HandleAsync(ScheduledJobsChanged message, CancellationToken cancellationToken)
    {
        _ = message;
        return runtime.RegisterAllAsync(cancellationToken);
    }
}
