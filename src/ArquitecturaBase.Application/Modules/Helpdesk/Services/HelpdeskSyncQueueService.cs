using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskSyncQueueService(
    IHelpdeskSyncRepository syncs,
    IHelpdeskSyncReader reader,
    IHelpdeskSettingsReader settings,
    HelpdeskSyncTargetPolicy targets,
    IUnitOfWork unitOfWork,
    IMessageOutbox outbox,
    ILiveNoticeOutbox notices,
    TimeProvider timeProvider) : IHelpdeskSyncQueueService
{
    public async Task<Result<HelpdeskRefreshResponse>> RequestAsync(Guid? requestId, bool statusOnly, CancellationToken cancellationToken)
    {
        if (statusOnly)
        {
            var status = await reader.FindStatusAsync(cancellationToken);
            var pending = status.PendingRequestId is not null && HelpdeskSync.IsWithinPendingLifetime(status.RequestedAtUtc, timeProvider.GetUtcNow().UtcDateTime);
            return new HelpdeskRefreshResponse(status.SyncRevision, pending, status.LastQueryFailed);
        }

        Guid? actorUserId = null;
        if (requestId is { } targetId)
        {
            var actor = await targets.FindActorAsync(targetId, cancellationToken);
            if (actor.IsFailure) return actor.Error;
            actorUserId = actor.Value;
        }
        return await QueueAsync(actorUserId is null ? null : requestId, actorUserId, cancellationToken);
    }

    // M1: every two minutes only with a ticket sent or changed in the last day; without one, once an hour since the last query.
    public async Task RequestScheduledAsync(CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var current = await settings.FindAsync(cancellationToken);
        var status = await reader.FindStatusAsync(cancellationToken);
        var activeSinceUtc = HelpdeskSync.ScheduledActivitySince(status.QueriedAtUtc, nowUtc);
        if (await reader.ExistsScheduledTicketsAsync(nowUtc.AddDays(-current.ConfirmationDays), activeSinceUtc, cancellationToken))
        {
            await QueueAsync(null, null, cancellationToken);
        }
    }

    public async Task<bool> IsCurrentAsync(Guid messageId, CancellationToken cancellationToken) =>
        (await reader.FindStatusAsync(cancellationToken)).PendingRequestId == messageId;

    public Task<Result> CompleteAsync(Guid messageId, bool failed, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sync = await syncs.GetLockedAsync(ct);
            if (sync.FinishRequest(messageId, failed))
            {
                notices.Publish(LiveNotice.Permitted(HelpdeskLiveNotices.Sync));
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);

    private Task<Result<HelpdeskRefreshResponse>> QueueAsync(Guid? requestId, Guid? actorUserId, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskRefreshResponse>>(async ct =>
        {
            var sync = await syncs.GetLockedAsync(ct);
            var messageId = Guid.CreateVersion7();
            if (sync.TryRequest(messageId, timeProvider.GetUtcNow().UtcDateTime, requestId is not null))
            {
                outbox.Publish(new HelpdeskSyncPending(messageId, requestId, actorUserId));
            }

            return Status(sync);
        }, CommitPolicy.OnSuccess, cancellationToken);

    private HelpdeskRefreshResponse Status(HelpdeskSync sync) =>
        new(sync.SyncRevision, sync.IsPending(timeProvider.GetUtcNow().UtcDateTime), sync.LastQueryFailed);
}
