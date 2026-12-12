using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>Reads the approval and shape of the templates from the installation's configured account.</summary>
public interface IWhatsAppChatTemplates
{
    Task<Result<WhatsAppApprovedChatTemplate>> FindResumeAsync(CancellationToken cancellationToken);
    Task<Result<WhatsAppApprovedChatTemplate>> FindFlowAsync(string flowId, string culture, string startScreen,
        CancellationToken cancellationToken);
}
