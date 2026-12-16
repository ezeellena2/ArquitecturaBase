using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="HelpdeskDispatchesPending"/> (ADR 0050, MW5): corre una ronda del despacho de pedidos y
/// respuestas de soporte a Jira y, si quedó un reintento o una clasificación con vencimiento futuro, reprograma sin arrastrar un pedido
/// puntual ya atendido.
/// </summary>
public sealed class HelpdeskDispatchesPendingHandler(IHelpdeskDispatchRoundService service)
{
    public Task<TimeSpan?> HandleAsync(HelpdeskDispatchesPending message, CancellationToken cancellationToken) =>
        service.RunAsync(message.ClassifiedRequestId, cancellationToken);
}
