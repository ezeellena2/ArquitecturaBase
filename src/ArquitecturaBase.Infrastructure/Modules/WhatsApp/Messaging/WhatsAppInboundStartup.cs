using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, un aviso por cada contacto que ya tiene algo pendiente (ADR 0039): lo que contestaba la primera vuelta del
/// procesador de antes. Cubre lo que quedó guardado sin aviso, como lo que esperaba al publicar la versión que trae los avisos; lo
/// que tiene el suyo, RabbitMQ lo retoma igual, y el lock de cada contacto ordena los dos. Es una sola lectura, sin repetirse.
/// </summary>
internal sealed partial class WhatsAppInboundStartup(
    WhatsAppInboundProcessor processor,
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppInboundStartup> logger)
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
            var seen = new HashSet<Guid>();
            while (true)
            {
                var contacts = await processor.ListPendingContactsAsync(seen, stoppingToken);
                await using var scope = scopes.CreateAsyncScope();
                var bus = scope.ServiceProvider.GetRequiredService<StartupSignal>();
                foreach (var contactId in contacts)
                {
                    seen.Add(contactId);
                    await bus.PublishAsync(new WhatsAppInboundPending(contactId));
                }

                if (contacts.Count < WhatsAppInboundProcessor.BatchSize)
                {
                    return;
                }
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Sin esta lectura, cada contacto sigue con su próximo aviso: no frena el arranque.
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
        Message = "The WhatsApp inbound could not look for the contacts pending at startup; each one goes on with its next notice")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
