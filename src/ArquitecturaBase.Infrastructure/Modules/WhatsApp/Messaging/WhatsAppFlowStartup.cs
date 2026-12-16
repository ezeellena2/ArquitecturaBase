using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, si quedó alguna operación de publicación de Flows sin completar, publica un aviso para que el consumidor la retome o programe
/// su siguiente paso (ADR 0039, MW4).
/// </summary>
internal sealed partial class WhatsAppFlowStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppFlowStartup> logger)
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
            var due = await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowReader>()
                .FindNextPublicationCheckAtAsync(stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new WhatsAppFlowsPending());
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
        Message = "WhatsApp Flow publication could not check for open operations at startup ({ExceptionType}); they go on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
