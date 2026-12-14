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
/// receipt of its revision («confirmando»); completing saves what the owner answered, answers the tap that confirmed and marks it.
/// </summary>
internal sealed class WhatsAppConversationalLoadStateService(IWhatsAppConversationRepository conversations, IWhatsAppAssistantReader reader,
    IUnitOfWork unitOfWork, WhatsAppAssistantAutomaticPolicy automatic, WhatsAppConversationalLoadPolicy loads,
    ILogger<WhatsAppConversationalLoadStateService> logger) : IWhatsAppConversationalLoadStateService
{
    public Task<Result<bool>> AttendTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "AttendWhatsAppConversationalLoadTap", () =>
            unitOfWork.ExecuteInTransactionAsync<Result<bool>>(async ct =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, ct);
                var current = await reader.FindPendingConversationalLoadTapAsync(contactId, ct);
                if (contact is null || current?.Id != tap.Id || current.ReplyId != tap.ReplyId) return Result.Success(false);
                var confirming = await loads.ResolveAsync(contact, tap, ct);
                if (!confirming) await automatic.MarkChoiceAsync(tap, contactId, ct);
                return Result.Success(confirming);
            }, CommitPolicy.OnSuccess, cancellationToken));

    public Task<Result> CompleteAsync(Guid contactId, WhatsAppConversationalLoadOutcome outcome, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "CompleteWhatsAppConversationalLoad", () =>
            unitOfWork.ExecuteInTransactionAsync<Result>(async ct =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, ct);
                var load = await conversations.GetLoadAsync(outcome.LoadId, ct);
                // Another round completed it first: what it answered stands.
                if (contact is null || load is null || load.ContactId != contactId || load.State != WhatsAppConversationalLoadState.Confirming
                    || load.ReceiptId != outcome.ReceiptId) return Result.Success();
                var tap = load.ConfirmingTapId is { } tapId && load.ConfirmingTapWaMessageId is { } waMessageId
                    ? new WhatsAppAssistantChoiceRow(tapId, waMessageId, "", load.UpdatedAtUtc) : null;
                await loads.CompleteAsync(contact, load, outcome, ct);
                if (tap is not null) await automatic.MarkChoiceAsync(tap, contactId, ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, cancellationToken));
}
