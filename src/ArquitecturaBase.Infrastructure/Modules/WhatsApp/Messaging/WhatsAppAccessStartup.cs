using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, si hay algún código, invitación u orientación pendiente o esperando reintento en <c>QueuedDeliveries</c>, publica un aviso
/// para que el consumidor lo retome o programe su próxima vuelta (ADR 0039, MW3).
/// </summary>
internal sealed partial class WhatsAppAccessStartup(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppAccessStartup> logger)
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
                IWhatsAppAccessRoundService.Channel,
                IWhatsAppAccessRoundService.MessageTypes,
                timeProvider.GetUtcNow().UtcDateTime,
                stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new WhatsAppAccessPending());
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
        Message = "The WhatsApp access queue could not check for pending deliveries at startup; they go on with the next notice")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
