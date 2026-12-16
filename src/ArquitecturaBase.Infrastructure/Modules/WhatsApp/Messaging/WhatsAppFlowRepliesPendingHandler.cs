using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Procesa las respuestas de Flow guardadas cuando llega su aviso (ADR 0039), en lugar del worker que las buscaba cada 30 s.
/// Si la vuelta dice que hace falta otra, se vuelve a encolar: enseguida si el lote vino lleno, o cuando vence la próxima respuesta,
/// también la que espera su reintento después de fallar.
/// </summary>
public sealed class WhatsAppFlowRepliesPendingHandler(IWhatsAppFlowReplyRoundService rounds)
{
    public Task<TimeSpan?> HandleAsync(WhatsAppFlowRepliesPending message, CancellationToken cancellationToken) =>
        rounds.ProcessPendingAsync(cancellationToken);
}
