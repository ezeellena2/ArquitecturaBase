using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantSupportService(
    IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests,
    IWhatsAppConversationRepository conversations,
    IUnitOfWork unitOfWork,
    WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppAssistantSupportPolicy support,
    TimeProvider clock,
    ILogger<WhatsAppAssistantSupportService> logger) : IWhatsAppAssistantSupportService
{
    public Task<Result> ProcessTapAsync(Guid contactId, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "ProcessWhatsAppSupportTap", async () =>
        {
            var tap = await reader.FindLatestSupportTapAsync(contactId, ct);
            if (tap is null) return Result.Success();
            var outcome = await support.ReplyTapAsync(contactId, tap, ct);
            if (outcome.LeaveUnprocessed) return Result.Success();
            return await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, token);
                var current = await reader.FindLatestSupportTapAsync(contactId, token);
                if (contact is null || current?.Id != tap.Id || current.ReplyId != tap.ReplyId) return Result.Success();
                await automatic.MarkChoiceAsync(tap, contactId, token);
                if (outcome.LinkChanged)
                {
                    return await support.QueueLinkChangedNoticeAsync(contact, outcome, token)
                        ? Result.Success()
                        : throw new InvalidOperationException("The WhatsApp queue did not take the support notice; the tap stays pending for the next round.");
                }
                if (outcome.Reference is not { ActorUserId: { } actor, ContextJson: { } contextJson, ProposalId: { } proposalId } reference
                    || outcome.Body is null
                    || contact.Mode != WhatsAppConversationMode.Assistant
                    || contact.WaId is null
                    || contact.UserId != reference.SubjectUserId
                    || contact.LinkRevision != reference.LinkRevision
                    || await requests.GetBySourceAsync(contactId, tap.Id, WhatsAppAssistantRequestKind.Automatic, token) is not null)
                {
                    return Result.Success();
                }

                var nowUtc = clock.GetUtcNow().UtcDateTime;
                var row = WhatsAppAssistantRequest.Create(
                    Guid.CreateVersion7(),
                    contactId,
                    tap.Id,
                    actor,
                    reference.SubjectUserId,
                    WhatsAppAssistantRequestKind.Automatic,
                    contact.ModeRevision,
                    contact.LinkRevision,
                    contextJson,
                    nowUtc,
                    nowUtc.AddDays(1));
                if (outcome.ChangeRequestId is { } change && !row.AwaitChange(change)) return WhatsAppAssistantErrors.StateConflict;
                requests.Add(row);
                var effectiveProposalId = outcome.StaleNotice ? row.RequestId : proposalId;
                return automatic.AcceptTerminal(contact, row, new WhatsAppAssistantTerminalResponse(effectiveProposalId, outcome.Body, outcome.Culture))
                    ? Result.Success()
                    : WhatsAppAssistantErrors.StateConflict;
            }, CommitPolicy.OnSuccess, ct);
        });
}
