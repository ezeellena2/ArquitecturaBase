using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class UnusedWhatsAppChatTemplates : IWhatsAppChatTemplates
{
    public Task<Result<WhatsAppApprovedChatTemplate>> FindResumeAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<WhatsAppApprovedChatTemplate>> FindFlowAsync(string flowId, string culture, string startScreen,
        CancellationToken cancellationToken) => throw new NotSupportedException();
}
