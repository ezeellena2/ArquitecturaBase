using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Registra una respuesta dentro del límite abierto por <see cref="HelpdeskReplyService"/>: sólo quien pidió o quien sigue el
/// pedido puede responder, con el nombre actual de su cuenta y con el ticket ya creado. No guarda por su cuenta.
/// </summary>
internal sealed class HelpdeskReplyRecorder(
    IUserReader users,
    IHelpdeskRequestRepository requests,
    IHelpdeskReplyRepository replies,
    TimeProvider timeProvider)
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
}
