namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;

/// <summary>
/// Ejecuta las acciones de formularios vencidas o una puntual, con cada paso (reserva, efecto y cierre) en su propio scope (ADR 0039, MW4).
/// </summary>
public interface IFormActionProcessor
{
    Task<bool> ProcessNextAsync(Guid? runId, CancellationToken cancellationToken);
}
