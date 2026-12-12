using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

internal sealed class CapturingApprovedFormTemplates : IWhatsAppChatTemplates
{
    public WhatsAppApprovedChatTemplate? Template { get; set; }
    public string? FlowId { get; private set; }

    public Task<Result<WhatsAppApprovedChatTemplate>> FindResumeAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<WhatsAppApprovedChatTemplate>> FindFlowAsync(string flowId, string culture, string startScreen,
        CancellationToken cancellationToken)
    {
        FlowId = flowId;
        return Task.FromResult(Template is { } approved
            ? Result.Success(approved)
            : Result.Failure<WhatsAppApprovedChatTemplate>(WhatsAppTemplateErrors.Unavailable));
    }
}
