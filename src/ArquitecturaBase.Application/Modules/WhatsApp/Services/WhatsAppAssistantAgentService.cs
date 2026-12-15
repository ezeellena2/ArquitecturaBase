using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Validation;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Casos del asistente (AS1-A): the screen «Asistente» reads the main agent with the forms it can send, the knowledge and whether
/// the assistant can run, and saves the four tabs at once with the revision it read (409 if someone saved first).
/// </summary>
internal sealed class WhatsAppAssistantAgentService(
    IWhatsAppAssistantAgentRepository agents,
    IRequestValidator validator,
    IUnitOfWork unitOfWork,
    WhatsAppAssistantAgentReadPolicy readPolicy,
    IWhatsAppAssistantAgentCache cache,
    ILogger<WhatsAppAssistantAgentService> logger) : IWhatsAppAssistantAgentService
{
    public Task<Result<WhatsAppAssistantAgentResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<WhatsAppAssistantAgentResponse>>(logger, "GetWhatsAppAssistantAgent", () => readPolicy.ReadAsync(cancellationToken));

    public Task<Result<WhatsAppAssistantAgentResponse>> UpdateAsync(UpdateWhatsAppAssistantAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<WhatsAppAssistantAgentResponse>>(logger, "UpdateWhatsAppAssistantAgent", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var supportInstalled = await readPolicy.IsSupportInstalledAsync(cancellationToken);
            if (!supportInstalled && RejectUnsupportedCases(request.Cases) is { } unsupportedError) return unsupportedError;
            var saved = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await agents.LockAsync(ct);
                var agent = await agents.GetMainAsync(ct);
                if (agent is null)
                {
                    if (request.ExpectedRevision != 0) return Result.Failure<WhatsAppAssistantAgentRow>(WhatsAppAssistantAgentErrors.RevisionConflict);
                    agent = WhatsAppAssistantAgent.Create(request.OriginalCulture);
                    agents.Add(agent);
                }
                else if (agent.Revision != request.ExpectedRevision || agent.OriginalCulture != request.OriginalCulture)
                {
                    return Result.Failure<WhatsAppAssistantAgentRow>(WhatsAppAssistantAgentErrors.RevisionConflict);
                }

                var supportCaseActive = request.SupportCaseActive ?? agent.SupportCaseActive;
                // CC9-A: the cap of a load comes apart from the other limits, so that a save without it keeps the stored one.
                var limits = request.Limits with { MaxLoadInterpreted = request.MaxLoadInterpreted ?? agent.Limits.MaxLoadInterpreted };
                var updated = agent.Update(request.Profile, request.Cases, request.Fallback, limits, supportCaseActive);
                if (updated.IsFailure) return Result.Failure<WhatsAppAssistantAgentRow>(updated.Error);
                var row = new WhatsAppAssistantAgentRow(agent.Revision, agent.OriginalCulture, agent.Profile, agent.Cases,
                    agent.Fallback, agent.Limits, agent.SupportCaseActive);
                // What the model reads of the agent has to fit one read of the engine: the save says so, never a conversation.
                return WhatsAppAssistantAgentViewPolicy.Fits(row, supportInstalled)
                    ? Result.Success(row)
                    : Result.Failure<WhatsAppAssistantAgentRow>(FieldErrors.Validation("cases", WhatsAppAssistantAgentValidationMessages.TooLong));
            }, CommitPolicy.OnSuccess, cancellationToken);
            if (saved.IsFailure) return saved.Error;
            await cache.InvalidateAsync(CancellationToken.None);
            return await readPolicy.ReadAsync(saved.Value, cancellationToken);
        });
    }

    private static ValidationError? RejectUnsupportedCases(IReadOnlyList<WhatsAppAssistantCase> cases)
    {
        Dictionary<string, string[]>? errors = null;
        for (var index = 0; index < cases.Count; index++)
        {
            if (cases[index]?.Action.Kind == WhatsAppAssistantActionKind.SupportRequest)
            {
                errors ??= new(StringComparer.Ordinal);
                errors[$"cases[{index}].action.kind"] = [WhatsAppAssistantAgentValidationMessages.ActionNotAllowed];
            }
        }

        return errors is null ? null : FieldErrors.Validation(errors);
    }
}
