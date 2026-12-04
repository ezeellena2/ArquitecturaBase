using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Read-only view of the support request channel so assistant capability sources can check whether support is installed without
/// receiving write operations.
/// </summary>
public interface IWhatsAppSupportAccessReader
{
    Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken);
}
