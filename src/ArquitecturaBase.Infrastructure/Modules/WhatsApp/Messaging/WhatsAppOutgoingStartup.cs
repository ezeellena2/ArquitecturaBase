using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, un aviso por cada contacto con un envío pendiente o en curso (ADR 0039, MW2d): lo que tomaba la primera vuelta del
/// worker de antes. Cubre lo que quedó guardado sin aviso, como lo que esperaba al publicar la versión que trae los avisos o lo que
/// quedó en curso cuando se cayó una copia; lo que tiene el suyo, RabbitMQ lo retoma igual, y el lock del contacto ordena los dos.
/// </summary>
internal sealed partial class WhatsAppOutgoingStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppOutgoingStartup> logger)
    : BackgroundService
{
    internal const int BatchSize = 50;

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
                await using var scope = scopes.CreateAsyncScope();
                var contacts = await scope.ServiceProvider.GetRequiredService<IWhatsAppOutgoingQueueReader>()
                    .ListAwaitingContactsAsync(seen, BatchSize, stoppingToken);
                var bus = scope.ServiceProvider.GetRequiredService<StartupSignal>();
                foreach (var contactId in contacts)
                {
                    seen.Add(contactId);
                    await bus.PublishAsync(new WhatsAppOutgoingPending(contactId));
                }

                if (contacts.Count < BatchSize)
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
        Message = "The WhatsApp outgoing could not look for the contacts with sends waiting at startup; each one goes on with its next notice")]
    private static partial void LogStartupFailed(ILogger logger, Exception exception);
}
