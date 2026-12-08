namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Ejecuta en Infrastructure un paso de publicación o verificación de Flows en Meta (ADR 0039, MW4).
/// </summary>
public interface IWhatsAppFlowProcessor
{
    Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken);
}
