namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de las respuestas de Flow desde su handler de RabbitMQ y dice cuándo hace falta la próxima (ADR 0050, MW2a):
/// null si no queda ninguna pendiente.
/// </summary>
public interface IWhatsAppFlowReplyRoundService
{
    Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken);
}
