using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="WhatsAppFlowsPending"/> (ADR 0039, MW4): corre una vuelta de publicación de Flows en Meta y pide
/// el próximo aviso si queda otro paso pendiente.
/// </summary>
public sealed class WhatsAppFlowsPendingHandler(IWhatsAppFlowRoundService service)
{
    public async Task<object?> HandleAsync(WhatsAppFlowsPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
