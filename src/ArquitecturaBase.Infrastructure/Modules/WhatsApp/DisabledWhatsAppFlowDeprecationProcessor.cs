using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class DisabledWhatsAppFlowDeprecationProcessor : IWhatsAppFlowDeprecationProcessor
{
    public Task<bool> ProcessNextAsync(Guid? bindingId, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<Guid?> ProcessCandidatesAsync(IReadOnlyList<Guid> candidateBindingIds, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
}
