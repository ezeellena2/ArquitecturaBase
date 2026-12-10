using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

public interface IWhatsAppConnectionClient
{
    Task<Result<WhatsAppConnectionStatusResponse>> ReadAsync(CancellationToken cancellationToken);
}
