using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

internal sealed partial class HelpdeskJiraSyncJob(IServiceScopeFactory scopes, ILogger<HelpdeskJiraSyncJob> logger) : ConfigurableHangfireJob<HelpdeskJiraSyncJob>(scopes)
{
    public override string JobId => "helpdesk-jira-sync";

    public override string CronExpression => "*/2 * * * *";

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
