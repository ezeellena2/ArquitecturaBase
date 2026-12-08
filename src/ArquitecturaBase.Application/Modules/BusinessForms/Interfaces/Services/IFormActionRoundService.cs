namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de acciones de formularios y devuelve cuándo corresponde volver a revisar (cero si quedó un dependiente listo, la espera
/// hasta la próxima consulta programada o <see langword="null"/> si no queda trabajo pendiente).
/// </summary>
public interface IFormActionRoundService
{
    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
