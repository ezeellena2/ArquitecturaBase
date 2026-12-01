using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Envía a Jira los pedidos de soporte (ADR 0036). Despierta con el aviso del alta (<see cref="HelpdeskDispatchSignal"/>) o
/// cada <see cref="PollInterval"/>, así encuentra lo que el aviso no despertó (otro host, un reinicio). Cada pedido pasa por
/// los tres pasos de <see cref="IHelpdeskDispatchService"/>, cada uno en un scope nuevo: la reserva, el efecto y la
/// confirmación. Una vuelta sigue hasta que no quede trabajo vencido; un pedido que falla se registra y no frena a los demás.
/// Se registra sólo con el módulo prendido y corta con el token del host.
/// </summary>
internal sealed partial class HelpdeskDispatchBackgroundService(
    HelpdeskDispatchSignal signal,
    IServiceScopeFactory scopes,
    IOptions<HelpdeskDispatchWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<HelpdeskDispatchBackgroundService> logger) : BackgroundService
{
    /// <summary>La revisión periódica de la tabla, por si el aviso no llegó.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Una vuelta: cada pedido vencido se intenta una vez, del que espera hace más al que espera hace menos, hasta que la
    /// lista no traiga uno nuevo. Uno que tiene otro host, o que no se pudo reservar, queda para la próxima. La usan el
    /// ciclo en segundo plano y los tests, que la llaman cuando quieren.
    /// </summary>
    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        var attempted = new HashSet<Guid>();
        while (true)
        {
            IReadOnlyList<Guid> due;
            await using (var listing = scopes.CreateAsyncScope())
            {
                due = await listing.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().ListDueIdsAsync(cancellationToken);
            }

            var pending = due.Where(attempted.Add).ToArray();
            if (pending.Length == 0) return;
            foreach (var requestId in pending)
            {
                try
                {
                    await DispatchAsync(requestId, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // An unfinished reservation expires and counts as an uncertain attempt: nothing is lost.
                    LogRequestFailed(logger, requestId, exception.GetType().Name);
                }
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ProcessInBackground) return;

        // The first round runs at startup: it sends what was left before a restart.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessDueAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // The database did not answer, for instance: an exception out of here would stop the host.
                LogRoundFailed(logger, exception.GetType().Name);
            }

            await signal.WaitAsync(PollInterval, timeProvider, stoppingToken);
        }
    }

    private async Task DispatchAsync(Guid requestId, CancellationToken cancellationToken)
    {
        HelpdeskDispatchWorkResponse? work;
        await using (var reservation = scopes.CreateAsyncScope())
        {
            work = await reservation.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().ReserveAsync(requestId, cancellationToken);
        }

        if (work is null) return;

        HelpdeskSendResponse sent;
        await using (var effect = scopes.CreateAsyncScope())
        {
            sent = await effect.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().SendAsync(work, cancellationToken);
        }

        await using var completion = scopes.CreateAsyncScope();
        await completion.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().CompleteAsync(work, sent, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk request {RequestId} failed with {ExceptionType}; its reservation expires and it is retried.")]
    private static partial void LogRequestFailed(ILogger logger, Guid requestId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A round of the helpdesk dispatch failed with {ExceptionType}; the next one tries again.")]
    private static partial void LogRoundFailed(ILogger logger, string exceptionType);
}
