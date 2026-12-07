using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class DisabledWhatsAppAccessProcessor : IWhatsAppAccessProcessor
{
    public Task<bool> RunNextAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}
