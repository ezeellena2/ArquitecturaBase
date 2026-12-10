using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppConnectionService
{
    Task<Result<WhatsAppConnectionStatusResponse>> GetAsync(CancellationToken cancellationToken);
}
