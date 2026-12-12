using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFormMessageDispatchService(IWhatsAppFlowSessionReader sessions,
    WhatsAppFlowSessionVerifier verifier, WhatsAppFormDispatchPolicy policy, IWhatsAppChatTemplates templates,
    ILogger<WhatsAppFormMessageDispatchService> logger) : IWhatsAppFormMessageDispatchService
{
    public Task<Result<WhatsAppFlowMessageResponse>> PrepareAsync(Guid outgoingId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<WhatsAppFlowMessageResponse>>(logger, "PrepareWhatsAppFlowMessage", async () =>
        {
            var row = await sessions.FindDispatchAsync(outgoingId, cancellationToken);
            if (row is null) return FlowErrors.StateConflict;
            var verified = verifier.Verify(row);
            if (verified.IsFailure) return verified.Error;
            var content = verifier.ReadAssistant(row);
            if (content.IsFailure) return content.Error;
            var shared = verifier.ReadShared(row);
            if (shared.IsFailure) return shared.Error;
            var prepared = await policy.PrepareAsync(row, verified.Value, content.Value, shared.Value, cancellationToken);
            if (prepared.IsFailure || !row.IsTemplate) return prepared;

            var payload = verified.Value;
            var approved = await templates.FindFlowAsync(payload.MetaFlowId, payload.Culture, payload.StartScreen, cancellationToken);
            if (approved.IsFailure) return approved.Error;
            return approved.Value == payload.Template
                ? prepared.Value with { Template = approved.Value }
                : WhatsAppTemplateErrors.Changed;
        });
}
