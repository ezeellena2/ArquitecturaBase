using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Sincroniza en el <see cref="IRecurringJobManager"/> de este host los jobs por reloj registrados en DI, sin pasar por las
/// estáticas globales <c>RecurringJob.*</c> ni <c>JobStorage.Current</c> (ADR 0039, H2).
/// </summary>
internal sealed class HangfireRecurringJobRegistrar(
    IRecurringJobManager manager,
    JobStorage storage,
    IEnumerable<IHangfireRecurringJob> jobs)
{
    public IReadOnlyList<IHangfireRecurringJob> Jobs { get; } = [.. jobs];

    public void RegisterAll()
    {
        var activeIds = Jobs.Select(job => job.JobId).ToHashSet(StringComparer.Ordinal);
        using (var connection = storage.GetConnection())
        {
            foreach (var stored in connection.GetRecurringJobs())
            {
                if (!activeIds.Contains(stored.Id))
                {
                    manager.RemoveIfExists(stored.Id);
                }
            }
        }

        foreach (var job in Jobs)
        {
            job.Register(manager);
        }
    }
}

internal sealed partial class HangfireRecurringJobsStartup(
    HangfireRecurringJobRegistrar registrar,
    IHostApplicationLifetime lifetime,
    ILogger<HangfireRecurringJobsStartup> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            registrar.RegisterAll();
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            LogRegistrationFailed(logger, exception.GetType().Name);
        }
    }

    private async Task<bool> StartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Hangfire recurring job registration failed with {ExceptionType}.")]
    private static partial void LogRegistrationFailed(ILogger logger, string exceptionType);
}
