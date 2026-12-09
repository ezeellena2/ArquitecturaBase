namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;

public interface IWhatsAppAssistantAgentCache
{
    Task InvalidateAsync(CancellationToken cancellationToken);
}
