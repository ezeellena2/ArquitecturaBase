using ArquitecturaBase.Application.Interfaces.Integrations.Jobs;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Infrastructure.Jobs;

public sealed class ScheduledJobsChangedHandler(IScheduledJobsRuntime runtime)
{
    public Task HandleAsync(ScheduledJobsChanged message, CancellationToken cancellationToken) =>
        message.SettingsId == SystemSettings.SingletonId ? runtime.RegisterAllAsync(cancellationToken) : Task.CompletedTask;
}
