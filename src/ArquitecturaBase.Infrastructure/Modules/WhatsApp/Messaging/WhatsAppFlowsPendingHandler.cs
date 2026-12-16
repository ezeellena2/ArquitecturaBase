using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="WhatsAppFlowsPending"/> (ADR 0050, MW4): corre una vuelta de publicación de Flows en Meta y pide
/// el próximo aviso si queda otro paso pendiente.
/// </summary>
public sealed class WhatsAppFlowsPendingHandler(IWhatsAppFlowRoundService service)
{
    public Task<TimeSpan?> HandleAsync(WhatsAppFlowsPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(cancellationToken);
}
