namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppFlowReplyService
{
    /// <summary>
    /// Procesa un lote de respuestas de Flow guardadas y dice cuándo hace falta otra vuelta (ADR 0039): null si no queda
    /// nada, cero si el lote vino lleno y hay más, o un plazo si una quedó pendiente después de fallar.
    /// </summary>
    Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken);
}
