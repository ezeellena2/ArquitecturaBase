namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de publicación de formularios desde su handler de Wolverine y dice cuándo hace falta la próxima (ADR 0039, MW4).
/// </summary>
public interface IFormPublicationRoundService
{
    Task<TimeSpan?> ProcessNextAsync(Guid? readyOperationId, CancellationToken cancellationToken);
}
