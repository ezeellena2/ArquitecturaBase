using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;

/// <summary>
/// Al arrancar con Soporte prendido, si quedó algún pedido o respuesta sin enviar, publica un aviso para que el consumidor lo retome o
/// programe su próximo intento (ADR 0039, MW5).
/// </summary>
internal sealed partial class HelpdeskDispatchStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<HelpdeskDispatchStartup> logger) : BackgroundService
{
    private static readonly TimeSpan ClassificationWait = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var due = await scope.ServiceProvider.GetRequiredService<IHelpdeskDispatchQueueReader>()
                .FindNextDueAtAsync(ClassificationWait, stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new HelpdeskDispatchesPending());
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            LogStartupFailed(logger, exception.GetType().Name);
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
        Message = "Helpdesk dispatch could not check for pending work at startup ({ExceptionType}); it goes on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
