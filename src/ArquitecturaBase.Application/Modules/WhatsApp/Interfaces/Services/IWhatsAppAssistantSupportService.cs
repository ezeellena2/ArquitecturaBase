using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppAssistantSupportService
{
    /// <summary>Attends the next pending tap, in its own unit of work; true when it did, so there may be another (AB-350).</summary>
    Task<Result<bool>> ProcessTapAsync(Guid contactId, CancellationToken ct);
}
