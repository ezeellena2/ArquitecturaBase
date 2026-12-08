using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class DisabledWhatsAppFlowProcessor : IWhatsAppFlowProcessor
{
    public Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken) => Task.FromResult(false);
}
