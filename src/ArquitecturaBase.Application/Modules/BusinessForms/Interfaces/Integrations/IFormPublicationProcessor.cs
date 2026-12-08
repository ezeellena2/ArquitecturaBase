namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;

/// <summary>
/// Ejecuta en Infrastructure un paso de publicación de formularios (reserva, canales y cierre en scopes separados; ADR 0039, MW4).
/// </summary>
public interface IFormPublicationProcessor
{
    Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken, bool channelSignaled = false);
}
