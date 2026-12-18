using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338: the steps of confirming a load that save, each one unit of work under the lock of its contact (ADR 0001, the steps of
/// <see cref="WhatsAppConversationalLoadService"/>). Attending a tap resolves it, answers it and marks it in one commit, or takes the
/// receipt of its revision («confirmando»); completing saves what the owner answered, answers the tap that confirmed and marks it; a
/// failure between the two is counted until the confirmation gives up.
/// </summary>
internal sealed class WhatsAppConversationalLoadStateService(IWhatsAppConversationRepository conversations, IWhatsAppAssistantReader reader,
    IUnitOfWork unitOfWork, WhatsAppAssistantAutomaticPolicy automatic, WhatsAppConversationalLoadPolicy loads, IWhatsAppMessageRepository messages,
    IWhatsAppAssistantAgentReader agents, ILogger<WhatsAppConversationalLoadStateService> logger) : IWhatsAppConversationalLoadStateService
{
    public Task<Result<WhatsAppConversationalLoadTapResponse>> AttendTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<WhatsAppConversationalLoadTapResponse>>(logger, "AttendWhatsAppConversationalLoadTap", () =>
            unitOfWork.ExecuteInTransactionAsync<Result<WhatsAppConversationalLoadTapResponse>>(async ct =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, ct);
                var current = await reader.FindPendingConversationalLoadTapAsync(contactId, ct);
                // Another round attended it first: the caller looks for the next one.
                if (contact is null || current?.Id != tap.Id || current.ReplyId != tap.ReplyId)
                    return Result.Success(WhatsAppConversationalLoadTapResponse.Answered);
                var response = await loads.ResolveAsync(contact, tap, await messages.GetInboundAsync(tap.WaMessageId, ct), ct);
                if (response == WhatsAppConversationalLoadTapResponse.Answered) await automatic.MarkChoiceAsync(tap, contactId, ct);
                return Result.Success(response);
            }, CommitPolicy.OnSuccess, cancellationToken));

    public Task<Result> CompleteAsync(Guid contactId, WhatsAppConversationalLoadOutcome outcome, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "CompleteWhatsAppConversationalLoad", () =>
            unitOfWork.ExecuteInTransactionAsync<Result>(async ct =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, ct);
                var load = await conversations.GetLoadAsync(contactId, outcome.LoadId, ct);
                // Another round completed it first: what it answered stands.
                if (contact is null || load is null || load.State != WhatsAppConversationalLoadState.Confirming || load.ReceiptId != outcome.ReceiptId)
                    return Result.Success();
                var tap = Tap(load);
                await loads.CompleteAsync(contact, load, outcome, ct);
                // The response the chat shows goes on the tap that took the receipt (CC8-A).
                if (tap is not null && load.State == WhatsAppConversationalLoadState.Confirmed)
                    (await messages.GetInboundAsync(tap.WaMessageId, ct))?.RecordLoadSaved(load.ReceiptId);
                if (tap is not null) await automatic.MarkChoiceAsync(tap, contactId, ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, cancellationToken));

    public Task<Result<bool>> RegisterFailureAsync(Guid contactId, Guid loadId, Guid receiptId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "RegisterWhatsAppConversationalLoadFailure", () =>
            unitOfWork.ExecuteInTransactionAsync<Result<bool>>(async ct =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, ct);
                var load = await conversations.GetLoadAsync(contactId, loadId, ct);
                if (contact is null || load is null || load.State != WhatsAppConversationalLoadState.Confirming || load.ReceiptId != receiptId)
                    return Result.Success(false);
                var tap = Tap(load);
                var gaveUp = loads.RegisterFailure(load, receiptId);
                if (gaveUp && WhatsAppAssistantHandoffPolicy.Allowed(await agents.FindMainAsync(ct)))
                    contact.HandOff(WhatsAppConversationalLoadPolicy.ConfirmFailedHandoff, null, load.UpdatedAtUtc);
                if (gaveUp && tap is not null) await automatic.MarkChoiceAsync(tap, contactId, ct);
                return Result.Success(gaveUp);
            }, CommitPolicy.OnSuccess, cancellationToken));

    private static WhatsAppAssistantChoiceRow? Tap(WhatsAppConversationalLoad load) =>
        load.ConfirmingTapId is { } tapId && load.ConfirmingTapWaMessageId is { } waMessageId
            ? new WhatsAppAssistantChoiceRow(tapId, waMessageId, "", load.UpdatedAtUtc) : null;
}
