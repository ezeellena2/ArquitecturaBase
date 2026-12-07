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
/// <see cref="HelpdeskJoinService"/>, leyendo la cuenta actual y la versión del host. No guarda por su cuenta. La respuesta
/// lleva el nombre de la cuenta sólo si lo tiene.
/// </summary>
internal sealed class HelpdeskReplyRecorder(
    IUserReader users,
    IHelpdeskRequestRepository requests,
    IHelpdeskReplyRepository replies,
    TimeProvider timeProvider,
    HelpdeskAccessPolicy access,
    IHelpdeskAppVersion appVersion,
    IHelpdeskSettingsReader settings)
{
    public async Task<Result<HelpdeskMessageResponse>> RecordAsync(
        Guid requestId,
        Guid userId,
        string? text,
        CancellationToken cancellationToken)
    {
        await requests.LockAsync(requestId, cancellationToken);

        // Nobody answers a «Sistema» request: nobody asked for it.
        if (await requests.GetAsync(requestId, cancellationToken) is not { } found
            || found.Origin == HelpdeskRequestOrigin.System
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
            HelpdeskRequestCodes.ShownName(reply.Value.AuthorName),
            IsMine: true);
    }

    /// <summary>
    /// «Se arregló» o «Sigue pasando» (fase 6): el pedido que <paramref name="userId"/> puede ver, con la regla de
    /// <c>CanConfirm</c> y los días de Configuración › Soporte; la respuesta lleva el nombre de quien pidió. Toma la fila antes de
    /// leerla: de dos confirmaciones a la vez, la segunda lee el <c>ConfirmedAtUtc</c> de la primera y responde 409, y a Jira va una.
    /// </summary>
    public async Task<Result<HelpdeskMessageResponse>> RecordConfirmationAsync(
        Guid requestId,
        Guid userId,
        bool @fixed,
        string? text,
        CancellationToken cancellationToken)
    {
        await requests.LockAsync(requestId, cancellationToken);
        if (await requests.GetAsync(requestId, cancellationToken) is not { } found
            || !await access.CanSeeAsync(userId, found, cancellationToken))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var confirmationDays = (await settings.FindAsync(cancellationToken)).ConfirmationDays;
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var reply = found.Confirm(userId, @fixed, text, confirmationDays, nowUtc);
        if (reply.IsFailure) return reply.Error;

        replies.Add(reply.Value);
        return new HelpdeskMessageResponse(
            reply.Value.Id,
            HelpdeskRequestCodes.Requester,
            reply.Value.Text,
            nowUtc,
            HelpdeskRequestCodes.Of(reply.Value.State),
            HelpdeskRequestCodes.ShownName(reply.Value.AuthorName),
            IsMine: true,
            HelpdeskRequestCodes.DetailKind(reply.Value.Kind));
    }

    public async Task<Result<HelpdeskMessageResponse>> RecordJoinAsync(
        Guid requestId,
        Guid userId,
        JoinHelpdeskRequestRequest request,
        CancellationToken cancellationToken)
    {
        if (await requests.GetAsync(requestId, cancellationToken) is not { } found
            || found.Origin == HelpdeskRequestOrigin.System
            || !await access.CanSeeAsync(userId, found, cancellationToken))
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
            appVersion.Version,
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
            HelpdeskRequestCodes.ShownName(joined.Value.AuthorName),
            IsMine: true,
            HelpdeskRequestCodes.MeToo);
    }
}
