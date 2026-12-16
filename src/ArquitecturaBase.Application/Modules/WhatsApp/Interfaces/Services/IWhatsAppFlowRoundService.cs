namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de publicación de Flows desde su handler de RabbitMQ y dice cuándo hace falta la próxima (ADR 0050, MW4).
/// </summary>
public interface IWhatsAppFlowRoundService
{
    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
