using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Al arrancar, si quedó alguna acción de formulario pendiente, en curso o con aviso de bloqueo sin notificar, publica un aviso para que
/// RabbitMQ la retome o programe su próxima consulta (ADR 0050, MW4).
/// </summary>
internal sealed partial class FormActionStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<FormActionStartup> logger)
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
            var due = await scope.ServiceProvider.GetRequiredService<IFormActionRunReader>()
                .FindNextDueAtAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new FormActionsPending());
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
        Message = "Form actions could not check for open runs at startup ({ExceptionType}); they go on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
