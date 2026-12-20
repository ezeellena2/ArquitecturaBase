using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppConnectionService
{
    /// <summary>The last state Meta answered, shared for a few minutes; <paramref name="refresh"/> asks Meta again (AB-361).</summary>
    Task<Result<WhatsAppConnectionStatusResponse>> GetAsync(bool refresh, CancellationToken cancellationToken);
}
