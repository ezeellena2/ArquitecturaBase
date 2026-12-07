using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Corre la vuelta de la entrada de un contacto cuando llega su aviso (ADR 0039), en lugar del procesador que buscaba trabajo cada 2 o
/// 30 s. Los avisos de un contacto van a la misma partición, de a uno. Si la vuelta dice que hace falta otra, se vuelve a encolar:
/// enseguida (lo que esperaba poco ya esperó en memoria) o programado para más tarde.
/// </summary>
public sealed class WhatsAppInboundPendingHandler(IWhatsAppInboundRoundService rounds)
{
    public async Task<object?> HandleAsync(WhatsAppInboundPending message, CancellationToken cancellationToken)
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
