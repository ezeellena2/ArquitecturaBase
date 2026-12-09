using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;

/// <summary>
/// Corre el siguiente turno del asistente cuando llega un aviso de su cola (ADR 0039), en lugar de los carriles que preguntaban cada
/// segundo: la cola corre tantos a la vez como lugares tiene el asistente. I12: cuando el host se detiene
/// (<see cref="IHostApplicationLifetime.ApplicationStopping"/>) no toma otro turno y devuelve el que no reservó un paso; el que lo
/// reservó drena hasta el plazo de apagado del host menos el margen para cerrarlo (<see cref="DrainTime"/>), y recién ahí se corta.
/// Las vueltas alimentan los medidores de carga (H12), como máximo una vez cada 30 segundos por host.
/// </summary>
internal sealed partial class AiAssistantTurnRunner(
    AiAssistantCoordinator coordinator, IServiceScopeFactory scopes, AiAssistantTelemetry telemetry, TimeProvider timeProvider,
    IOptions<AiAssistantOptions> options, IOptions<HostOptions> hostOptions, IHostApplicationLifetime lifetime,
    ILogger<AiAssistantTurnRunner> logger) : IAiAssistantTurnRunner
{
    private static readonly TimeSpan WorkloadInterval = TimeSpan.FromSeconds(30);
    private long lastWorkloadTimestamp = long.MinValue;

    /// <summary>
    /// The drain: the host's shutdown timeout less the margin to close a turn after the cut, its persistence
    /// (<see cref="AiAssistantOptions.CompletionPersistenceSeconds"/>) plus a second to observe it and another to unwind; never below zero.
    /// </summary>
    internal static TimeSpan DrainTime(TimeSpan shutdownTimeout, int completionPersistenceSeconds)
    {
        if (shutdownTimeout == Timeout.InfiniteTimeSpan) return Timeout.InfiniteTimeSpan;
        var drain = shutdownTimeout - TimeSpan.FromSeconds(completionPersistenceSeconds + 2);
        return drain > TimeSpan.Zero ? drain : TimeSpan.Zero;
    }

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
        using var drain = new CancellationTokenSource(Timeout.InfiniteTimeSpan, timeProvider);
        var drainTime = DrainTime(hostOptions.Value.ShutdownTimeout, options.Value.CompletionPersistenceSeconds);
        await using var startDrain = stopping.Token.Register(() => drain.CancelAfter(drainTime));
        bool ran;
        try
        {
            ran = await coordinator.ProcessNextAsync(stopping.Token, drain.Token);
        }
        catch (Exception exception) when (!stopping.IsCancellationRequested)
        {
            // The handler fails and Wolverine retries it with its policy; the failure is counted and logged as before.
            AiAssistantCoordinator.RecordClaimFailure();
            LogClaimFailed(logger, exception.GetType().Name);
            throw;
        }

        // After the stop the gauges wait: the host is going down and no turn is taken.
        if (!stopping.IsCancellationRequested) await ObserveWorkloadAsync(stopping.Token);
        return ran;
    }

    private async Task ObserveWorkloadAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetTimestamp();
        var previous = Volatile.Read(ref lastWorkloadTimestamp);
        if ((previous != long.MinValue && timeProvider.GetElapsedTime(previous, now) < WorkloadInterval)
            || Interlocked.CompareExchange(ref lastWorkloadTimestamp, now, previous) != previous)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            telemetry.Observe(await scope.ServiceProvider.GetRequiredService<IAiAssistantReader>()
                .FindWorkloadAsync(timeProvider.GetUtcNow().UtcDateTime, options.Value.Limits.LeaseGraceSeconds, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host stopped while reading them: the turn already ran.
        }
        catch (Exception exception)
        {
            // Only the gauges: a failure to read them never holds back the turn.
            telemetry.RecordMaintenanceFailure();
            LogWorkloadFailed(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistant scheduling failed with {ExceptionType}; the queue tries again.")]
    private static partial void LogClaimFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The assistant's workload could not be read for its gauges ({ExceptionType}).")]
    private static partial void LogWorkloadFailed(ILogger logger, string exceptionType);
}
