using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// La vuelta de las respuestas de Flow (ADR 0039, MW2a): procesa un lote y dice cuándo hace falta otra, cuando vence la próxima
/// respuesta, también la que espera su reintento después de fallar (H11), aunque esta vuelta no haya encontrado ninguna vencida. Un
/// lote lleno sigue enseguida; una que ya venció sin lote lleno (llegó durante la vuelta, con su aviso, o no anotó su falla) se mira
/// de nuevo más tarde. No guarda: lee.
/// </summary>
internal sealed class WhatsAppFlowReplyRoundService(
    IWhatsAppFlowReplyService replies,
    IWhatsAppFlowSessionReader sessions,
    TimeProvider timeProvider)
    : IWhatsAppFlowReplyRoundService
{
    /// <summary>
    /// El primer reintento de una respuesta que falló (H11), y cuándo se mira de nuevo una que sigue vencida después de una vuelta
    /// sin lote lleno, sin girar en el acto: la revisión de Wolverine.
    /// </summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        var read = await replies.ProcessPendingAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await sessions.FindNextFlowReplyAttemptAtAsync(nowUtc, cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - nowUtc;
        return wait > TimeSpan.Zero ? wait : read >= WhatsAppFlowReplyService.BatchSize ? TimeSpan.Zero : RetryDelay;
    }
}
