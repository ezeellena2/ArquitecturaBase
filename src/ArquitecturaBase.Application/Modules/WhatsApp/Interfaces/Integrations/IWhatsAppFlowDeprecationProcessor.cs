namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Ejecuta en Infrastructure un paso de retiro o verificación de retiro de un Flow en Meta (ADR 0039, MW4).
/// </summary>
public interface IWhatsAppFlowDeprecationProcessor
{
    Task<bool> ProcessNextAsync(Guid? bindingId, CancellationToken cancellationToken);
    Task<Guid?> ProcessCandidatesAsync(IReadOnlyList<Guid> candidateBindingIds, CancellationToken cancellationToken);
}
