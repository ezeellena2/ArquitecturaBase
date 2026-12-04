using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppAssistantSupportService
{
    Task<Result> ProcessTapAsync(Guid contactId, CancellationToken ct);
}
