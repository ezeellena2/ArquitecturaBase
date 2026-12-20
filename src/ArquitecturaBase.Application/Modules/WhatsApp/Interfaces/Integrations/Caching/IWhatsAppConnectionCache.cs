using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;

/// <summary>The state of the number as Meta last answered it (AB-361, R4).</summary>
public interface IWhatsAppConnectionCache
{
    /// <summary>
    /// Reading the connection again within a few minutes does not ask Meta; <paramref name="refresh"/> («Volver a comprobar») does. A
    /// failure of Meta is answered without being kept.
    /// </summary>
    Task<Result<WhatsAppConnectionStatusResponse>> ReadAsync(bool refresh, CancellationToken cancellationToken);
}
