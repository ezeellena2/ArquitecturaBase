using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Manda el próximo envío de un contacto cuando llega su aviso (ADR 0039, MW2d), en lugar del worker que buscaba el envío más viejo
/// cada 2 s. Los avisos de un contacto van a la misma partición, de a uno, así su chat sale en orden. Si la vuelta dice que hace falta
/// otra, se vuelve a encolar: enseguida (el ritmo de la persona ya esperó en memoria) o programado para más tarde.
/// </summary>
public sealed class WhatsAppOutgoingPendingHandler(IWhatsAppOutgoingRoundService rounds)
{
    public async Task<object?> HandleAsync(WhatsAppOutgoingPending message, CancellationToken cancellationToken)
    {
        var next = await rounds.ProcessContactAsync(message.ContactId, cancellationToken);

        return next switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
    }
}
