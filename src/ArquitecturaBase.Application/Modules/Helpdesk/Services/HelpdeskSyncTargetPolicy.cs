using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskSyncTargetPolicy(
    IHelpdeskRequestReader requests,
    HelpdeskAccessPolicy access,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public async Task<Result<Guid?>> FindActorAsync(Guid targetId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actor || await requests.FindSyncTargetAsync(targetId, actor, cancellationToken) is not { } target)
            return HelpdeskRequestErrors.NotFound;

        var open = HelpdeskRequest.IsOpenState(target.State, target.TicketKey, target.TicketStatus);
        if (!await access.CanSeeAsync(actor, target.RequesterUserId, target.IsFollowing, open, cancellationToken))
            return HelpdeskRequestErrors.NotFound;

        var check = target.TicketKey is not null && target.TicketStatus != HelpdeskTicketStatus.Deleted
            && (target.TicketCheckedAtUtc is not { } last || last + HelpdeskRequest.TicketCheckInterval <= timeProvider.GetUtcNow().UtcDateTime);
        return Result.Success<Guid?>(check ? actor : null);
    }
}
