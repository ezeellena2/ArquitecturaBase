using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, si quedó alguna respuesta de Flow pendiente, vencida o esperando su reintento, publica un aviso para que RabbitMQ la
/// procese o programe su próxima vuelta (ADR 0039, MW2a). Cubre lo que quedó guardado sin aviso: sin esto, esperaría a que llegue
/// otra respuesta.
/// </summary>
internal sealed partial class WhatsAppFlowRepliesStartup(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppFlowRepliesStartup> logger)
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
            await using var scope = scopes.CreateAsyncScope();
            var due = await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowSessionReader>()
                .FindNextFlowReplyAttemptAtAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new WhatsAppFlowRepliesPending());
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
        Message = "WhatsApp Flow replies could not check for pending replies at startup ({ExceptionType}); they go on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
