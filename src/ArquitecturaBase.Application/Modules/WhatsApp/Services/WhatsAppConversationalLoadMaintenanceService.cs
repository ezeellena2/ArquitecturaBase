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
                var load = contact is null ? null : await conversations.GetLoadAsync(request.LoadId, ct);
                if (contact is null || load is null || load.ContactId != contact.Id || !load.IsActive) return WhatsAppConversationalLoadErrors.NotFound;
                if (load.Revision != request.ExpectedRevision) return WhatsAppConversationalLoadErrors.RevisionConflict;
                return load.Discard(actor, clock.GetUtcNow().UtcDateTime);
            }, CommitPolicy.OnSuccess, cancellationToken);
        });

    public Task<Result<int>> ExpireAsync(CancellationToken cancellationToken) =>
        OperationLog.RunRoundAsync<Result<int>>(logger, "ExpireWhatsAppConversationalLoads", () =>
            unitOfWork.ExecuteInTransactionAsync<Result<int>>(async ct =>
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                var expired = 0;
                // One contact at a time, in its lock and in order, as any change of a load.
                foreach (var contactId in (await loads.ListExpiredContactsAsync(nowUtc, ExpiryBatchSize, ct)).Order())
                {
                    if (await conversations.GetForUpdateAsync(contactId, ct) is null) continue;
                    if ((await conversations.GetActiveLoadAsync(contactId, ct))?.Expire(nowUtc) == true) expired++;
                }
                return Result.Success(expired);
            }, CommitPolicy.OnSuccess, cancellationToken));
}
