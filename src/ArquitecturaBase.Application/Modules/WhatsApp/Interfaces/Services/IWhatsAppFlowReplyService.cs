namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppFlowReplyService
{
    /// <summary>
    /// Procesa un lote de las respuestas de Flow guardadas que vencen y devuelve cuántas leyó. Cuándo hace falta otra vuelta lo
    /// dice <see cref="IWhatsAppFlowReplyRoundService"/> (ADR 0039).
    /// </summary>
    Task<int> ProcessPendingAsync(CancellationToken cancellationToken);
}
