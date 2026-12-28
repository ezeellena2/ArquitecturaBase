using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantDispatchService(
    WhatsAppAssistantTurnGuardPolicy guard, WhatsAppAssistantSuggestionPolicy proposals,
    WhatsAppAssistantTurnOpeningPolicy opening, WhatsAppAssistantServerAnswerPolicy server,
    WhatsAppAssistantOutcomePreparationPolicy preparation, WhatsAppAssistantTurnClosingPolicy closing,
    IUnitOfWork unitOfWork, ILogger<WhatsAppAssistantDispatchService> logger) : IWhatsAppAssistantDispatchService
{
    public Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(Guid contactId, CancellationToken ct) =>
        OperationLog.RunAsync<Result<WhatsAppAssistantWorkResponse?>>(logger, "PrepareWhatsAppAssistant", async () =>
        {
            WhatsAppAssistantReferenceRow? superseded = null;
            var result = await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    var contact = await guard.LockContactAsync(contactId, token);
                    if (contact is null) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
                    return await opening.PrepareAsync(contact, row => superseded = row, token);
                }, CommitPolicy.OnSuccess, ct);
            if (result.IsSuccess && superseded is not null) await proposals.CancelAsync(superseded, ct);
            return result;
        });

    public Task<Result> CompleteConfiguredAsync(Guid contactId, Guid requestId, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "CompleteConfiguredWhatsAppSuggestion", async () =>
        {
            var answer = await server.PrepareAsync(contactId, requestId, ct);
            if (answer is null) return Result.Success();
            return await unitOfWork.ExecuteInTransactionAsync(
                token => server.ApplyAsync(contactId, requestId, answer, token), CommitPolicy.OnSuccess, ct);
        });

    public Task<Result> CompleteAsync(Guid contactId, Guid requestId, Result<AssistantOperationResponse> outcome, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "CompleteWhatsAppAssistant", async () =>
        {
            var prepared = await preparation.PrepareAsync(contactId, requestId, outcome, ct);
            if (prepared.IsFailure) return prepared.Error;
            var result = prepared.Value is { } turn
                ? await unitOfWork.ExecuteInTransactionAsync(
                    token => closing.CloseAsync(contactId, requestId, turn, token), CommitPolicy.OnSuccess, ct)
                : Result.Success();
            if (result.IsSuccess && await proposals.FindAsync(contactId, requestId, ct) is { State: WhatsAppAssistantRequestState.Blocked } blocked)
                await proposals.CancelAsync(blocked, ct);
            return result;
        });
}
