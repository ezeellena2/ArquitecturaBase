namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de publicación de formularios desde su handler de RabbitMQ y dice cuándo hace falta la próxima (ADR 0050, MW4).
/// </summary>
public interface IFormPublicationRoundService
{
    Task<TimeSpan?> ProcessNextAsync(Guid? readyOperationId, CancellationToken cancellationToken);
}
