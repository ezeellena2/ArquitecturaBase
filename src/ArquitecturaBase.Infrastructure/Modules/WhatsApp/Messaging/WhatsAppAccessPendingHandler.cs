using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="WhatsAppAccessPending"/> (ADR 0039, MW3): corre una vuelta de la cola de acceso de WhatsApp y,
/// si queda otra entrega lista o esperando un plazo mayor, pide el próximo aviso.
/// </summary>
public sealed class WhatsAppAccessPendingHandler(IWhatsAppAccessRoundService service)
{
    public async Task<object?> HandleAsync(WhatsAppAccessPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
