using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="HelpdeskDispatchesPending"/> (ADR 0039, MW5): corre una ronda del despacho de pedidos y
/// respuestas de soporte a Jira y, si quedó un reintento o una clasificación con vencimiento futuro, reprograma sin arrastrar un pedido
/// puntual ya atendido.
/// </summary>
public sealed class HelpdeskDispatchesPendingHandler(IHelpdeskDispatchRoundService service)
{
    public async Task<object?> HandleAsync(HelpdeskDispatchesPending message, CancellationToken cancellationToken) =>
        await service.RunAsync(message.ClassifiedRequestId, cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => new HelpdeskDispatchesPending(),
            { } delay => new HelpdeskDispatchesPending().DelayedFor(delay),
        };
}
