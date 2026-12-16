using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Emails;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Emails.Messaging;

/// <summary>
/// Al arrancar, si hay algún correo pendiente o esperando reintento en <c>QueuedDeliveries</c>, publica un aviso para que RabbitMQ lo
/// retome o programe su próxima vuelta (ADR 0039, MW3). Cubre lo que un apagado devolvió antes del cuerpo o lo que quedó esperando su
/// reintento.
/// </summary>
internal sealed partial class EmailDeliveryStartup(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IHostApplicationLifetime lifetime,
    ILogger<EmailDeliveryStartup> logger)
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
            var due = await scope.ServiceProvider.GetRequiredService<IDeliveryReader>().FindNextAvailableAtAsync(
                IEmailDeliveryRoundService.Channel,
                IEmailDeliveryRoundService.MessageTypes,
                timeProvider.GetUtcNow().UtcDateTime,
                stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new EmailDeliveryPending());
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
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
        Message = "The email queue could not check for pending emails at startup; they go on with the next notice")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
