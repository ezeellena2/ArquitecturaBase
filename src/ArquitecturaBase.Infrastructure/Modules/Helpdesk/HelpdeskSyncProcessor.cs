using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

internal sealed class HelpdeskSyncProcessor(IServiceScopeFactory scopes) : IHelpdeskSyncRoundService
{
    public async Task RunAsync(HelpdeskSyncPending message, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<IHelpdeskSyncQueueService>();
        if (!await queue.IsCurrentAsync(message.MessageId, cancellationToken)) return;

        var round = scope.ServiceProvider.GetRequiredService<IHelpdeskSyncService>();
        var result = await round.RefreshAsync(cancellationToken, message.RequestId, message.ActorUserId);
        await queue.CompleteAsync(message.MessageId, result.IsFailure, cancellationToken);
    }
}
