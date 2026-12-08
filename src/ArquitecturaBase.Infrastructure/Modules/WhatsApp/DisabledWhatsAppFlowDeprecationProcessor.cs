using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class DisabledWhatsAppFlowDeprecationProcessor : IWhatsAppFlowDeprecationProcessor
{
    public Task ProcessNextAsync(Guid? bindingId, CancellationToken cancellationToken) => Task.CompletedTask;
}
