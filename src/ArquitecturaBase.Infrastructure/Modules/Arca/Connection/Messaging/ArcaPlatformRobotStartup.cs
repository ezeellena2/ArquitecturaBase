using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Messaging;

/// <summary>
/// Al arrancar con el robot de ARCA prendido, si quedó algún lado de la plataforma en espera o interrumpido, publica un aviso para que
/// RabbitMQ lo retome o programe su próximo intento (ADR 0050, MW5).
/// </summary>
internal sealed partial class ArcaPlatformRobotStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<ArcaPlatformRobotStartup> logger) : BackgroundService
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
            var due = await scope.ServiceProvider.GetRequiredService<IArcaRobotRunReader>()
                .FindNextDuePlatformAtAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new ArcaPlatformRobotsPending());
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
        Message = "ARCA platform robot could not check for pending runs at startup ({ExceptionType}); it goes on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
