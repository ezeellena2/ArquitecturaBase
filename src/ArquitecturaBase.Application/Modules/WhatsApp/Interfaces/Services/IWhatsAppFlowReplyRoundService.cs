namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de las respuestas de Flow desde su handler de Wolverine y dice cuándo hace falta la próxima (ADR 0039, MW2a):
/// null si no queda ninguna pendiente.
/// </summary>
public interface IWhatsAppFlowReplyRoundService
{
    Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken);
}
