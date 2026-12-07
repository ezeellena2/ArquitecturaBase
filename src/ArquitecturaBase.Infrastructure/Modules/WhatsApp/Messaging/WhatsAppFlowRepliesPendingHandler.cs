using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Procesa las respuestas de Flow guardadas cuando llega su aviso (ADR 0039), en lugar del worker que las buscaba cada 30 s.
/// Si la vuelta dice que hace falta otra, se vuelve a encolar: enseguida si el lote vino lleno, o más tarde si una quedó
/// pendiente después de fallar.
/// </summary>
public sealed class WhatsAppFlowRepliesPendingHandler(IWhatsAppFlowReplyService replies)
{
    public async Task<object?> HandleAsync(WhatsAppFlowRepliesPending message, CancellationToken cancellationToken)
    {
        var next = await replies.ProcessPendingAsync(cancellationToken);

        return next switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
    }
}
