using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public interface IWhatsAppSettingsReader
{
    /// <summary>The configuration snapshot, with the default values at revision zero until the first save.</summary>
    Task<WhatsAppSettingsResponse> FindCachedAsync(CancellationToken cancellationToken);

    /// <summary>The current settings for enforcing the country policy and content retention.</summary>
    Task<WhatsAppSettingsResponse> FindAsync(CancellationToken cancellationToken);
}
