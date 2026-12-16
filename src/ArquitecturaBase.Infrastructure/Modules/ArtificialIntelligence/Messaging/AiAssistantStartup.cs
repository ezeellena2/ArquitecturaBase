using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Messaging;

/// <summary>
/// Al arrancar, si hay turnos del asistente esperando, un aviso por cada lugar que pueden ocupar (ADR 0039): lo que tomaban los carriles
/// en su primera vuelta. Cubre lo que quedó sin aviso, como lo que un apagado devolvió a pendiente (I12) o lo que esperaba al publicar
/// la versión que trae los avisos; cada vuelta sigue mientras queden. Es una sola lectura, sin repetirse.
/// </summary>
internal sealed partial class AiAssistantStartup(
    IServiceScopeFactory scopes,
    IOptions<AiAssistantOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<AiAssistantStartup> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // El arranque espera a que el host complete el registro de servicios.
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var pending = await scope.ServiceProvider.GetRequiredService<IAiAssistantReader>().CountPendingAsync(stoppingToken);
            var bus = scope.ServiceProvider.GetRequiredService<StartupSignal>();
            for (var lane = 0; lane < Math.Min(pending, options.Value.Limits.RunningCapacity); lane++)
            {
                await bus.PublishAsync(new AiAssistantTurnPending(Guid.Empty));
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Sin esta lectura, los turnos que esperan siguen con el próximo aviso: no frena el arranque.
            LogStartupFailed(logger, exception);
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

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The assistant could not look for the turns waiting at startup; they go on with the next notice")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
