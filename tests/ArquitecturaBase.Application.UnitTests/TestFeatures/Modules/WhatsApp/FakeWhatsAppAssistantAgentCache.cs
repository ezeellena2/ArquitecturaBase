using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class FakeWhatsAppAssistantAgentCache : IWhatsAppAssistantAgentCache
{
    public Task InvalidateAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
