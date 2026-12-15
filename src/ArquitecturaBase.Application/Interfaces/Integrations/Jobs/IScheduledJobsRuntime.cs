namespace ArquitecturaBase.Application.Interfaces.Integrations.Jobs;

public interface IScheduledJobsRuntime
{
    IReadOnlyList<ScheduledJobDefinition> Definitions { get; }
    IReadOnlyDictionary<string, ScheduledJobExecutions> ReadExecutions();
    Task<bool> TryRunAsync(string jobId, CancellationToken cancellationToken);
    Task RegisterAllAsync(CancellationToken cancellationToken);
}

public sealed record ScheduledJobDefinition(string Id, string DefaultCron);

public sealed record ScheduledJobExecutions(DateTime? LastExecutionUtc, DateTime? NextExecutionUtc, string CronExpression);
