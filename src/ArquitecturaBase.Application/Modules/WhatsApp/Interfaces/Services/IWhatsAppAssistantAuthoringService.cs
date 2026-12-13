using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>Answers a tap on an authoring summary's buttons (IA3-A): create, change something, or say that it changed.</summary>
public interface IWhatsAppAssistantAuthoringService
{
    /// <summary>Attends the next pending tap, in its own unit of work; true when it did, so there may be another (AB-350).</summary>
    Task<Result<bool>> ProcessTapAsync(Guid contactId, CancellationToken ct);
}
