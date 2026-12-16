using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Messaging;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Jobs;

internal abstract class ConfigurableHangfireJob<TJob>(IServiceScopeFactory scopeFactory) : IHangfireRecurringJob
    where TJob : ConfigurableHangfireJob<TJob>
{
    protected IServiceScopeFactory ScopeFactory { get; } = scopeFactory;

    public abstract string JobId { get; }
    public abstract string CronExpression { get; }

    public void Register(IRecurringJobManager manager, ScheduledJobPolicy policy)
    {
        var options = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };
        switch (policy.Mode)
        {
            case ScheduledJobMode.Disabled:
                manager.RemoveIfExists(JobId);
                break;
            case ScheduledJobMode.Manual:
                manager.AddOrUpdate<TJob>(JobId, job => job.RunOnceAsync(CancellationToken.None), Cron.Never(), options);
                break;
            default:
                manager.AddOrUpdate<TJob>(JobId, job => job.RunAsync(CancellationToken.None), Schedule(policy.Frequency), options);
                break;
        }
    }

    public Task RunAsync(CancellationToken cancellationToken) => RunWhenAllowedAsync(manual: false, cancellationToken);

    public Task RunOnceAsync(CancellationToken cancellationToken) => RunWhenAllowedAsync(manual: true, cancellationToken);

    protected abstract Task ExecuteAsync(CancellationToken cancellationToken);

    protected abstract void OnFailure(string exceptionType);

    private Task RunWhenAllowedAsync(bool manual, CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            async ct =>
            {
                ScheduledJobPolicy policy;
                await using (var scope = ScopeFactory.CreateAsyncScope())
                {
                    var repository = scope.ServiceProvider.GetService<ISystemSettingsRepository>();
                    var settings = repository is null ? null : await repository.GetAsync(ct);
                    policy = settings?.ScheduleFor(JobId) ?? ScheduledJobPolicy.Default;
                }

                if (!policy.AllowsExecution(manual)) return;
                await ExecuteAsync(ct);
                if (this is IRecurringJobDemand && policy.Mode == ScheduledJobMode.Automatic)
                {
                    // Un plazo puede vencer sin que el job escriba nada, por ejemplo al expirar una ventana de avisos.
                    await using var scope = ScopeFactory.CreateAsyncScope();
                    if (scope.ServiceProvider.GetService<DispatchStore>() is { } dispatch)
                        await dispatch.EnqueueAsync(new ScheduledJobsChanged(Guid.Empty), null, null, ct);
                }
            },
            OnFailure,
            cancellationToken);

    private string Schedule(ScheduledJobFrequency frequency) => frequency switch
    {
        ScheduledJobFrequency.EveryFiveMinutes => "*/5 * * * *",
        ScheduledJobFrequency.EveryFifteenMinutes => "*/15 * * * *",
        ScheduledJobFrequency.EveryThirtyMinutes => "*/30 * * * *",
        ScheduledJobFrequency.Hourly => string.Create(CultureInfo.InvariantCulture, $"{OriginalMinute()} * * * *"),
        ScheduledJobFrequency.Daily => "15 3 * * *",
        ScheduledJobFrequency.Weekly => "15 3 * * 1",
        _ => CronExpression,
    };

    private int OriginalMinute() => int.TryParse(CronExpression.Split(' ', 2)[0], CultureInfo.InvariantCulture, out var minute)
        ? minute : 0;
}
