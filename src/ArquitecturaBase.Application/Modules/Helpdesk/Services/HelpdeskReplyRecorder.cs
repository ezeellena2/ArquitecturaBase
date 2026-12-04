using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Registra una respuesta o una adhesión dentro del límite abierto por <see cref="HelpdeskReplyService"/> o
/// <see cref="HelpdeskJoinService"/>, leyendo la cuenta actual y la versión del host. No guarda por su cuenta.
/// </summary>
internal sealed class HelpdeskReplyRecorder(
    IUserReader users,
    IHelpdeskRequestRepository requests,
    IHelpdeskReplyRepository replies,
    TimeProvider timeProvider,
    HelpdeskAccessPolicy? access = null,
    IHelpdeskAppVersion? appVersion = null)
{
    public async Task<Result<HelpdeskMessageResponse>> RecordAsync(
        Guid requestId,
        Guid userId,
        string? text,
        CancellationToken cancellationToken)
    {
        if (await requests.GetAsync(requestId, cancellationToken) is not { } found
            || (found.RequesterUserId != userId && !found.IsFollowedBy(userId)))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        if (await users.FindByIdAsync(userId, cancellationToken) is not { } account) return UserErrors.NotFound;

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var reply = HelpdeskReply.Create(found, userId, account.DisplayName ?? "", text, nowUtc);
        if (reply.IsFailure) return reply.Error;

        replies.Add(reply.Value);
        return new HelpdeskMessageResponse(
            reply.Value.Id,
            HelpdeskRequestCodes.Requester,
            reply.Value.Text,
            nowUtc,
            HelpdeskRequestCodes.Of(reply.Value.State),
            reply.Value.AuthorName,
            IsMine: true);
    }

    public async Task<Result<HelpdeskMessageResponse>> RecordJoinAsync(
        Guid requestId,
        Guid userId,
        JoinHelpdeskRequestRequest request,
        CancellationToken cancellationToken)
    {
        var policy = access ?? throw new InvalidOperationException("Joining a support request requires HelpdeskAccessPolicy.");
        var version = appVersion ?? throw new InvalidOperationException("Joining a support request requires IHelpdeskAppVersion.");

        if (await requests.GetAsync(requestId, cancellationToken) is not { } found
            || !await policy.CanSeeAsync(userId, found, cancellationToken))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        if (await users.FindByIdAsync(userId, cancellationToken) is not { } account) return UserErrors.NotFound;

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var joined = found.Join(
            userId,
            account.DisplayName ?? "",
            account.Email ?? "",
            request.ScreenName!,
            request.ScreenPath!,
            request.LastTraceId,
            version.Version,
            request.Text,
            nowUtc);
        if (joined.IsFailure) return joined.Error;

        replies.Add(joined.Value);
        return new HelpdeskMessageResponse(
            joined.Value.Id,
            HelpdeskRequestCodes.Requester,
            joined.Value.Text,
            nowUtc,
            HelpdeskRequestCodes.Of(joined.Value.State),
            joined.Value.AuthorName,
            IsMine: true,
            HelpdeskRequestCodes.MeToo);
    }
}
