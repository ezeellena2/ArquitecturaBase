using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

internal sealed partial class HelpdeskJiraSyncJob(IServiceScopeFactory scopes, ILogger<HelpdeskJiraSyncJob> logger)
    : ConfigurableHangfireJob<HelpdeskJiraSyncJob>(scopes), IRecurringJobDemand
{
    public override string JobId => "helpdesk-jira-sync";

    public override string CronExpression => "*/2 * * * *";

    public async Task<DateTime?> FindNextUtcAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<IHelpdeskSettingsReader>().FindAsync(cancellationToken);
        var reader = scope.ServiceProvider.GetRequiredService<IHelpdeskSyncReader>();
        var cutoff = nowUtc.AddDays(-settings.ConfirmationDays);
        if (!await reader.ExistsScheduledTicketsAsync(cutoff, null, cancellationToken)) return null;
        var status = await reader.FindStatusAsync(cancellationToken);
        var since = HelpdeskSync.ScheduledActivitySince(status.QueriedAtUtc, nowUtc);
        if (since is null || await reader.ExistsScheduledTicketsAsync(cutoff, since, cancellationToken)) return nowUtc;
        return status.QueriedAtUtc + HelpdeskSync.IdleQueryInterval;
    }

    protected override Task ExecuteAsync(CancellationToken cancellationToken) => RunCoreAsync(cancellationToken);

    protected override void OnFailure(string exceptionType) => LogRunFailed(logger, exceptionType);

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IHelpdeskSyncQueueService>().RequestScheduledAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Helpdesk Jira sync could not be queued ({ExceptionType}); its job will run again")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
