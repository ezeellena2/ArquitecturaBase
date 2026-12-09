using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskSyncRoundService(IHelpdeskSyncQueueService queue, IHelpdeskSyncService sync) : IHelpdeskSyncRoundService
{
    public async Task RunAsync(HelpdeskSyncPending message, CancellationToken cancellationToken)
    {
        if (!await queue.IsCurrentAsync(message.MessageId, cancellationToken)) return;

        var result = await sync.RefreshAsync(cancellationToken, message.RequestId, message.ActorUserId);
        await queue.CompleteAsync(message.MessageId, result.IsFailure, cancellationToken);
    }
}
