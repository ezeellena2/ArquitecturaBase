namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;

public interface IWhatsAppSettingsCache
{
    Task InvalidateAsync(CancellationToken cancellationToken);
}
