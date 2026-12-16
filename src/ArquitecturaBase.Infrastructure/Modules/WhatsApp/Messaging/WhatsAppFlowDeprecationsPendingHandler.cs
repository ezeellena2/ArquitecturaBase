using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="WhatsAppFlowDeprecationsPending"/> (ADR 0050, MW4): corre una vuelta de retiro de Flows y
/// programa la siguiente si quedan esperas o sesiones abiertas con vencimiento (H8).
/// </summary>
public sealed class WhatsAppFlowDeprecationsPendingHandler(IWhatsAppFlowDeprecationRoundService service)
{
    public Task<TimeSpan?> HandleAsync(WhatsAppFlowDeprecationsPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(cancellationToken);
}
