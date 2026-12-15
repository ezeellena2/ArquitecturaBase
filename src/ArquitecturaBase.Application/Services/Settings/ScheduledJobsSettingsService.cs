using ArquitecturaBase.Application.Interfaces.Integrations.Jobs;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Application.Services.Settings;

internal sealed class ScheduledJobsSettingsService(ISystemSettingsRepository repository, IUnitOfWork unitOfWork,
    IMessageOutbox outbox, IScheduledJobsRuntime runtime) : IScheduledJobsSettingsService
{
    public async Task<Result<ScheduledJobsSettingsResponse>> GetAsync(CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(cancellationToken);
        if (settings is null) return SettingsErrors.NotFound;
        var executions = runtime.ReadExecutions();
        return new ScheduledJobsSettingsResponse(settings.Revision, runtime.Definitions.Select(definition =>
            Map(settings, definition, executions.GetValueOrDefault(definition.Id))).ToArray());
    }

    public async Task<Result<ScheduledJobSettingsResponse>> GetJobAsync(string jobId, CancellationToken cancellationToken)
    {
        var definition = runtime.Definitions.SingleOrDefault(row => row.Id == jobId);
        if (definition is null) return SettingsErrors.JobNotFound;
        var settings = await repository.GetAsync(cancellationToken);
        return settings is null ? SettingsErrors.NotFound : Map(settings, definition, runtime.ReadExecutions().GetValueOrDefault(jobId));
    }

    public Task<Result> UpdateAsync(UpdateScheduledJobsRequest request, CancellationToken cancellationToken)
    {
        var changes = new Dictionary<string, ScheduledJobPolicy>(StringComparer.Ordinal);
        if (request.Changes.Count == 0 || request.Changes.Count > runtime.Definitions.Count)
            return Task.FromResult<Result>(SettingsErrors.JobScheduleInvalid);
        foreach (var change in request.Changes)
        {
            if (!runtime.Definitions.Any(definition => definition.Id == change.Id)) return Task.FromResult<Result>(SettingsErrors.JobNotFound);
            if (!change.Policy.IsValid || !changes.TryAdd(change.Id, change.Policy)) return Task.FromResult<Result>(SettingsErrors.JobScheduleInvalid);
        }

        return unitOfWork.ExecuteInTransactionAsync<Result>(async ct =>
        {
            await repository.LockAsync(ct);
            var settings = await repository.GetAsync(ct);
            if (settings is null) return SettingsErrors.NotFound;
            if (settings.Revision != request.ExpectedRevision) return SettingsErrors.RevisionConflict;

            var updated = settings.UpdateScheduledJobs(changes);
            if (updated.IsSuccess && settings.Revision != request.ExpectedRevision) outbox.Publish(new ScheduledJobsChanged(settings.Id));
            return updated;
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public async Task<Result> RunAsync(string jobId, CancellationToken cancellationToken)
    {
        if (!runtime.Definitions.Any(definition => definition.Id == jobId)) return SettingsErrors.JobNotFound;
        return await runtime.TryRunAsync(jobId, cancellationToken) ? Result.Success() : SettingsErrors.JobDisabled;
    }

    private static ScheduledJobSettingsResponse Map(SystemSettings settings, ScheduledJobDefinition definition, ScheduledJobExecutions? executions)
    {
        var policy = settings.ScheduleFor(definition.Id);
        return new(definition.Id, settings.Revision, policy.Mode, policy.Frequency, definition.DefaultCron,
            executions?.LastExecutionUtc, policy.Mode == ScheduledJobMode.Automatic ? executions?.NextExecutionUtc : null);
    }
}
