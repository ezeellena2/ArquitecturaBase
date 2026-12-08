using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="WhatsAppFlowDeprecationsPending"/> (ADR 0039, MW4): corre una vuelta de retiro de Flows y
/// programa la siguiente si quedan esperas o sesiones abiertas con vencimiento (H8).
/// </summary>
public sealed class WhatsAppFlowDeprecationsPendingHandler(IWhatsAppFlowDeprecationRoundService service)
{
    public async Task<object?> HandleAsync(WhatsAppFlowDeprecationsPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
