using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Una ronda del despacho de soporte (ADR 0039, MW5): si llegó el aviso de clasificación terminada de un pedido, lo atiende primero sin
/// esperar el reloj de respaldo; luego drena los pedidos y respuestas vencidos y calcula cuándo vence el próximo reintento o el vencimiento
/// de un minuto de una clasificación pendiente.
/// </summary>
internal sealed class HelpdeskDispatchRoundService(
    IHelpdeskDispatchProcessor processor,
    IHelpdeskDispatchQueueReader queueReader,
    TimeProvider timeProvider) : IHelpdeskDispatchRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> RunAsync(Guid? classifiedRequestId, CancellationToken cancellationToken)
    {
        DateTime? nextDue;
        try
        {
            if (classifiedRequestId is { } requestId)
            {
                await processor.DispatchClassifiedAsync(requestId, cancellationToken);
            }

            await processor.ProcessDueAsync(cancellationToken);
            nextDue = await queueReader.FindNextDueAtAsync(HelpdeskClassificationRequestPolicy.Wait, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Helpdesk dispatch round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } dueUtc)
        {
            return null;
        }

        var delay = dueUtc - timeProvider.GetUtcNow().UtcDateTime;
        return delay > TimeSpan.Zero ? delay : FallbackRetryDelay;
    }
}
