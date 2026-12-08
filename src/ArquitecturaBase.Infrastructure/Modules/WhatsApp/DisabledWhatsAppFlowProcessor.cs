using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class DisabledWhatsAppFlowProcessor : IWhatsAppFlowProcessor
{
    public Task ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken) => Task.CompletedTask;
}
