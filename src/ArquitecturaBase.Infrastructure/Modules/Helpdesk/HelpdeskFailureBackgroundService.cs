using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Vacía la cola de las fallas que anotó la app (fase 6, JT64) y guarda cada una como pedido «Sistema» con
/// <see cref="IHelpdeskSystemRequestService"/>, en un scope nuevo y con un solo límite. Si otro host creó a la vez el pedido de la misma
/// falla y choca el índice único de la huella, la vuelve a guardar una vez en otro scope: ya existe, y se cuenta. Lo que se anota mientras
/// guarda no vuelve a la cola (<see cref="HelpdeskFailureQueue.IgnoreCurrentFlow"/>), y una falla que no se pudo guardar se pierde acá
/// pero queda en los logs. Se registra sólo con el módulo prendido; los tests lo apagan con <see cref="HelpdeskDispatchWorkerOptions"/> y
/// llaman a <see cref="ProcessPendingAsync"/>. Sus logs llevan sólo la huella.
/// </summary>
internal sealed partial class HelpdeskFailureBackgroundService(
    HelpdeskFailureQueue queue,
    IServiceScopeFactory scopes,
    IOptions<HelpdeskDispatchWorkerOptions> options,
    ILogger<HelpdeskFailureBackgroundService> logger) : BackgroundService
{
    /// <summary>Guarda lo que hay en la cola en este momento, de a una falla. La usan el ciclo en segundo plano y los tests.</summary>
    public async Task ProcessPendingAsync(CancellationToken cancellationToken)
    {
        queue.IgnoreCurrentFlow();
        while (queue.TryRead(out var failure))
        {
            await RecordAsync(failure, cancellationToken);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ProcessInBackground) return;

        try
        {
            while (await queue.WaitToReadAsync(stoppingToken))
            {
                await ProcessPendingAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops: what is left in memory is lost, and it is in the logs.
        }
    }

    private async Task RecordAsync(HelpdeskFailure failure, CancellationToken cancellationToken)
    {
        try
        {
            try
            {
                await RecordInScopeAsync(failure, cancellationToken);
            }
            catch (UniqueConstraintViolationException)
            {
                // Another host created the request of the same failure at the same time: now it exists, and this one counts it.
                await RecordInScopeAsync(failure, cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The database did not answer, for instance: an exception out of here would stop the host.
            LogNotRecorded(logger, failure.Fingerprint, exception.GetType().Name);
        }
    }

    private async Task RecordInScopeAsync(HelpdeskFailure failure, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IHelpdeskSystemRequestService>().RecordAsync(failure, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failure {Fingerprint} could not be recorded as a helpdesk system request, with {ExceptionType}")]
    private static partial void LogNotRecorded(ILogger logger, string fingerprint, string exceptionType);
}
