using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338: what ends a load without the person: an operator discards it from Atención manual (CC-D9), or the retention expires it
/// (CC-D8). One unit of work each, every load under the lock of its contact.
/// </summary>
internal sealed class WhatsAppConversationalLoadMaintenanceService(IWhatsAppConversationRepository conversations, IWhatsAppConversationalLoadReader loads,
    IUnitOfWork unitOfWork, WhatsAppManualSendGuard operators, ICurrentUser currentUser, TimeProvider clock,
    ILogger<WhatsAppConversationalLoadMaintenanceService> logger) : IWhatsAppConversationalLoadMaintenanceService
{
    internal const int ExpiryBatchSize = 100;

    public Task<Result> DiscardAsync(DiscardWhatsAppConversationalLoadRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "DiscardWhatsAppConversationalLoad", async () =>
        {
            if (currentUser.UserId is not { } actor) return WhatsAppChatErrors.SessionRequired;
            return await unitOfWork.ExecuteInTransactionAsync<Result>(async ct =>
            {
                // CC-D9 and rule 5: the permission of taking the conversation, read on every request.
                if (!await operators.HasPermissionAsync(actor, WhatsAppPermissions.Send, ct)) return WhatsAppChatErrors.Forbidden;
                var contact = await conversations.GetForUpdateAsync(request.ContactId, ct);
                var load = contact is null ? null : await conversations.GetLoadAsync(contact.Id, request.LoadId, ct);
                // One whose time ran out is no load any more, although the retention has not marked it yet, as «Ver la carga» says.
                if (contact is null || load is null || !load.IsActive || load.State != WhatsAppConversationalLoadState.Confirming
                    && !load.ReceiptUncertain && clock.GetUtcNow().UtcDateTime >= load.ExpiresAtUtc) return WhatsAppConversationalLoadErrors.NotFound;
                if (load.Revision != request.ExpectedRevision) return WhatsAppConversationalLoadErrors.RevisionConflict;
                return load.Discard(actor, clock.GetUtcNow().UtcDateTime);
            }, CommitPolicy.OnSuccess, cancellationToken);
        });

    public async Task<IReadOnlyList<Guid>> ListExpiredAsync(CancellationToken cancellationToken) =>
        await loads.ListExpiredContactsAsync(clock.GetUtcNow().UtcDateTime, ExpiryBatchSize, cancellationToken);

    // One contact per unit of work, in its lock, as any change of a load: a long batch never holds the locks of the others.
    public Task<Result<bool>> ExpireAsync(Guid contactId, CancellationToken cancellationToken) =>
        OperationLog.RunRoundAsync<Result<bool>>(logger, "ExpireWhatsAppConversationalLoad", () =>
            unitOfWork.ExecuteInTransactionAsync<Result<bool>>(async ct =>
            {
                if (await conversations.GetForUpdateAsync(contactId, ct) is null) return Result.Success(false);
                return Result.Success((await conversations.GetActiveLoadAsync(contactId, ct))?.Expire(clock.GetUtcNow().UtcDateTime) == true);
            }, CommitPolicy.OnSuccess, cancellationToken));
}
