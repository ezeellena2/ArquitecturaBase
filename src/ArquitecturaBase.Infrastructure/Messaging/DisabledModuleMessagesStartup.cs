using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;
using Wolverine.Runtime;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// ADR 0040 (AB-345): al arrancar, una sola vez, vuelve a programar como vencidos los avisos que
/// <see cref="DisabledModuleMessageDeferral"/> estacionó y cuyo módulo está prendido: su handler los procesa en la próxima
/// revisión. Los de un módulo que sigue apagado quedan estacionados, sin otra pasada ni otra línea de log. Usa los mensajes
/// programados de Wolverine, sin SQL propio sobre sus tablas.
/// </summary>
internal sealed partial class DisabledModuleMessagesStartup(
    IWolverineRuntime runtime,
    Func<string?, bool> belongsToDisabledModule,
    IHostApplicationLifetime lifetime,
    ILogger<DisabledModuleMessagesStartup> logger)
    : BackgroundService
{
    private const int PageSize = 100;

    /// <summary>Ya vencida para cualquier reloj: la próxima revisión de Wolverine lo toma.</summary>
    private static readonly DateTimeOffset Due = DateTimeOffset.UnixEpoch;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            var scheduled = runtime.Storage.ScheduledMessages;
            var release = new List<Guid>();
            for (var page = 1; ; page++)
            {
                var parked = await scheduled.QueryAsync(new ScheduledMessageQuery
                {
                    ExecutionTimeFrom = DisabledModuleMessageDeferral.ParkedUntil,
                    PageNumber = page,
                    PageSize = PageSize,
                }, stoppingToken);
                release.AddRange(parked.Messages.Where(message => !belongsToDisabledModule(message.MessageType)).Select(message => message.Id));
                if (parked.Messages.Count < PageSize || page * PageSize >= parked.TotalCount)
                {
                    break;
                }
            }

            foreach (var id in release)
            {
                await scheduled.RescheduleAsync(id, Due, stoppingToken);
            }

            if (release.Count > 0)
            {
                LogReleased(logger, release.Count);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped first: the next startup releases them.
        }
        catch (Exception exception)
        {
            LogReleaseFailed(logger, exception.GetType().Name);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Released {Count} parked messages of modules enabled again.")]
    private static partial void LogReleased(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The parked messages of disabled modules could not be released ({ExceptionType}); the next startup tries again.")]
    private static partial void LogReleaseFailed(ILogger logger, string exceptionType);
}
