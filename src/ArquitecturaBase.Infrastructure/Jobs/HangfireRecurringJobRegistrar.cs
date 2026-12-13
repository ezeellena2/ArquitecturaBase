using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Sincroniza en el <see cref="IRecurringJobManager"/> de este host los jobs por reloj registrados en DI, sin pasar por las
/// estáticas globales <c>RecurringJob.*</c> ni <c>JobStorage.Current</c> (ADR 0039, H2). Al arrancar, una falla pasajera se
/// reintenta hasta completar el registro (M2): un lock que dejó el proceso anterior sólo vence a los
/// <see cref="JobsRegistration.DistributedLockTimeout"/>, así que el reintento nunca llega antes. Mientras tanto,
/// <see cref="IsIncomplete"/> deja <c>/health</c> en Degraded.
/// </summary>
internal sealed partial class HangfireRecurringJobRegistrar(
    IRecurringJobManager manager,
    JobStorage storage,
    IEnumerable<IHangfireRecurringJob> jobs,
    TimeProvider clock,
    ILogger<HangfireRecurringJobRegistrar> logger)
{
    // Lo que tarda en volver una base que pestañea; después, la espera de un lock abandonado.
    private static readonly TimeSpan[] ShortDelays =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
    ];

    private volatile bool _incomplete;

    public IReadOnlyList<IHangfireRecurringJob> Jobs { get; } = [.. jobs];

    /// <summary>Si el último intento de registrar los recurrentes falló: hasta que uno complete, falta programar alguno.</summary>
    public bool IsIncomplete => _incomplete;

    public void RegisterAll() => RegisterAll(CancellationToken.None);

    private void RegisterAll(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var activeIds = Jobs.Select(job => job.JobId).ToHashSet(StringComparer.Ordinal);
        using (var connection = storage.GetConnection())
        {
            foreach (var stored in connection.GetRecurringJobs())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!activeIds.Contains(stored.Id))
                {
                    manager.RemoveIfExists(stored.Id);
                }
            }
        }

        foreach (var job in Jobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            job.Register(manager);
        }
    }

    public async Task RegisterAtStartupAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                RegisterAll(cancellationToken);
                _incomplete = false;
                if (attempt > 1)
                {
                    LogRegistrationRecovered(logger, attempt);
                }

                return;
            }
            catch (Exception exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _incomplete = true;
                var exceptionType = exception.GetType().Name;
                if (!IsTransient(exception))
                {
                    LogRegistrationIncomplete(logger, attempt, exceptionType);
                    return;
                }

                var delay = RetryDelay(attempt, exception);
                LogRegistrationRetry(logger, attempt, exceptionType, delay.TotalSeconds);
                await Task.Delay(delay, clock, cancellationToken);
            }
        }
    }

    // Hangfire esperó el lock y no lo soltó nadie: es de un proceso que murió, y vence recién a los DistributedLockTimeout.
    private static TimeSpan RetryDelay(int attempt, Exception exception) =>
        exception is DistributedLockTimeoutException || attempt > ShortDelays.Length
            ? JobsRegistration.DistributedLockTimeout
            : ShortDelays[attempt - 1];

    private static bool IsTransient(Exception exception) =>
        exception is TimeoutException or DistributedLockTimeoutException or NpgsqlException { IsTransient: true };

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Hangfire recurring job registration attempt {Attempt} failed with {ExceptionType}. Retrying in {DelaySeconds} seconds.")]
    private static partial void LogRegistrationRetry(ILogger logger, int attempt, string exceptionType, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Hangfire recurring job registration remains incomplete after {Attempt} attempt(s) ({ExceptionType}). Check the Hangfire schedule and restart the host once the cause is resolved.")]
    private static partial void LogRegistrationIncomplete(ILogger logger, int attempt, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Hangfire recurring job registration recovered on attempt {Attempt}.")]
    private static partial void LogRegistrationRecovered(ILogger logger, int attempt);
}

internal sealed class HangfireRecurringJobsStartup(
    HangfireRecurringJobRegistrar registrar,
    IHostApplicationLifetime lifetime)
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
            await registrar.RegisterAtStartupAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped before registration completed.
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
}
