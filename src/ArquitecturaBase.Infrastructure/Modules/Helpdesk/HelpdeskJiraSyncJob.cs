using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

internal sealed partial class HelpdeskJiraSyncJob(IServiceScopeFactory scopes, ILogger<HelpdeskJiraSyncJob> logger) : IHangfireRecurringJob
{
    public string JobId => "helpdesk-jira-sync";

    public string CronExpression => "*/2 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<HelpdeskJiraSyncJob>(JobId, job => job.RunAsync(CancellationToken.None), CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(JobId, RunCoreAsync, exceptionType => LogRunFailed(logger, exceptionType), cancellationToken);

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IHelpdeskSyncQueueService>().RequestScheduledAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Helpdesk Jira sync could not be queued ({ExceptionType}); its job will run again")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
