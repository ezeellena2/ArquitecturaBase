using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="WhatsAppAccessPending"/> (ADR 0050, MW3): corre una vuelta de la cola de acceso de WhatsApp y,
/// si queda otra entrega lista o esperando un plazo mayor, pide el próximo aviso.
/// </summary>
public sealed class WhatsAppAccessPendingHandler(IWhatsAppAccessRoundService service)
{
    public Task<TimeSpan?> HandleAsync(WhatsAppAccessPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(cancellationToken);
}
