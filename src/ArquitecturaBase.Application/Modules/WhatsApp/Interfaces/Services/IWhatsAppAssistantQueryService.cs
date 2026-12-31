namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppAssistantQueryService
{
    Task<bool> CanSubmitAsync(Guid contactId, Guid requestId, CancellationToken ct);
}
