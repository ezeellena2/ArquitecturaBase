using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// «Mis pedidos»: valida la consulta, lee los pedidos propios y los que sigue quien pide o, con <c>scope=all</c> y
/// <c>helpdesk.readall</c>, los de todos. <c>requesterName</c> y <c>authorName</c> van siempre que la cuenta tenga nombre, y
/// <c>hasNews</c> es de quien lista. El detalle y las
/// capturas los ve quien pidió, quien sigue, quien tiene <c>helpdesk.readall</c> o, si el pedido está abierto, cualquiera con
/// <c>helpdesk.request</c>; abrir un pedido propio o seguido borra lo nuevo de esa persona en su único límite. Un pedido
/// «Sistema» no se suma ni se responde; uno «Eliminado en Jira» tampoco se responde, y <c>canConfirm</c> es <c>CanConfirm</c> con
/// los días de Configuración › Soporte.
/// </summary>
internal sealed class HelpdeskRequestQueryService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskAccessPolicy access,
    IHelpdeskRequestReader reader,
    IHelpdeskRequestRepository requests,
    IHelpdeskSettingsReader settings,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IHelpdeskRequestQueryService
{
    public async Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
        var userId = currentUser.UserId ?? throw new InvalidOperationException("Listing support requests needs a signed-in user.");
        var all = request.Scope == ListHelpdeskRequestsRequest.AllScope;
        if (all && !await access.CanReadAllAsync(userId, cancellationToken))
        {
            return HelpdeskRequestErrors.ReadAllForbidden;
        }

        var page = await reader.ListAsync(request, all ? null : userId, userId, cancellationToken);
        return new PagedResult<HelpdeskRequestListItemResponse>(
            [.. page.Items.Select(row => new HelpdeskRequestListItemResponse(
                row.Id,
                row.TicketKey,
                HelpdeskRequestCodes.Of(row.Type),
                row.Title,
                row.CreatedAtUtc,
                HelpdeskRequestCodes.Shown(row.State, row.TicketStatus),
                HelpdeskRequestCodes.ShownName(row.RequesterName),
                row.RequesterUserId == userId ? row.HasNews : row.FollowerHasNews,
                HelpdeskRequestCodes.DetailOrigin(row.Origin)))],
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<Result<HelpdeskRequestDetailResponse>> GetAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var userId = SignedInUser();
        if (await reader.FindDetailAsync(requestId, userId, cancellationToken) is not { } row)
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var isOpen = HelpdeskRequest.IsOpenState(row.State, row.TicketKey, row.TicketStatus);
        if (!await access.CanSeeAsync(userId, row.RequesterUserId, row.IsFollowing, isOpen, cancellationToken))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var isMine = row.RequesterUserId == userId;
        var seenNewsAt = isMine ? row.NewsAtUtc : row.IsFollowing ? row.FollowerNewsAtUtc : null;
        if (seenNewsAt is { } newsAt)
        {
            await MarkSeenAsync(requestId, userId, isFollower: !isMine, newsAt, cancellationToken);
        }

        // The conversation by date; two messages of the same instant go by id so the order never changes between reads.
        var messages = row.SupportComments
            .Select(comment => new HelpdeskMessageResponse(comment.Id, HelpdeskRequestCodes.Support, comment.Text, comment.WrittenAtUtc, null))
            .Concat(row.Replies.Select(reply => new HelpdeskMessageResponse(
                reply.Id,
                HelpdeskRequestCodes.Requester,
                reply.Text,
                reply.CreatedAtUtc,
                HelpdeskRequestCodes.Of(reply.State),
                HelpdeskRequestCodes.ShownName(reply.AuthorName),
                reply.AuthorUserId == userId,
                HelpdeskRequestCodes.DetailKind(reply.Kind))))
            .OrderBy(message => message.CreatedAtUtc).ThenBy(message => message.Id)
            .ToList();

        // Nobody asked for a «Sistema» request: nobody joins it, answers it or is asked «¿Se arregló?».
        var isSystem = row.Origin == HelpdeskRequestOrigin.System;
        var canJoin = isOpen && !isMine && !row.IsFollowing && !isSystem;
        var canReply = (isMine || row.IsFollowing) && row.TicketKey is not null && row.TicketStatus != HelpdeskTicketStatus.Deleted && !isSystem;
        var canConfirm = isMine && await IsAwaitingConfirmationAsync(row, cancellationToken);
        return new HelpdeskRequestDetailResponse(
            row.Id,
            row.TicketKey,
            HelpdeskRequestCodes.Of(row.Type),
            row.Title,
            row.CreatedAtUtc,
            HelpdeskRequestCodes.Shown(row.State, row.TicketStatus),
            HelpdeskRequestCodes.ShownName(row.RequesterName),
            isMine,
            row.Description,
            [.. row.Captures.Select(capture => new HelpdeskCaptureResponse(capture.FileId, capture.ContentType))],
            messages,
            row.Video is { } video ? new HelpdeskVideoResponse(video.FileId, video.ContentType, video.Size) : null,
            HelpdeskRequestCodes.DetailOrigin(row.Origin),
            row.IsFollowing,
            canJoin,
            canReply,
            canConfirm);
    }

    // CanConfirm of the request on the row of the reader: the person is the one who asked, and the days are those of the settings.
    private async Task<bool> IsAwaitingConfirmationAsync(HelpdeskRequestDetailRow row, CancellationToken cancellationToken)
    {
        if (row.Type != HelpdeskRequestType.Problem || row.TicketStatus != HelpdeskTicketStatus.Done) return false;
        var confirmationDays = (await settings.FindAsync(cancellationToken)).ConfirmationDays;
        return HelpdeskRequest.IsAwaitingConfirmationState(row.Origin, row.Type, row.State, row.TicketStatus, row.ClosedAtUtc,
            row.ConfirmedAtUtc, confirmationDays, timeProvider.GetUtcNow().UtcDateTime);
    }

    private Guid SignedInUser() =>
        currentUser.UserId ?? throw new InvalidOperationException("Reading a support request needs a signed-in user.");

    // Only the news the person is seeing: one that arrived between the read and this limit stays new.
    private async Task MarkSeenAsync(Guid requestId, Guid viewerUserId, bool isFollower, DateTime seenNewsAtUtc, CancellationToken cancellationToken) =>
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (await requests.GetAsync(requestId, ct) is not { } request) return Result.Success();
            if (isFollower)
            {
                if (request.Followers.FirstOrDefault(follower => follower.UserId == viewerUserId)?.NewsAtUtc == seenNewsAtUtc)
                {
                    request.MarkSeenBy(viewerUserId);
                }
            }
            else if (request.NewsAtUtc == seenNewsAtUtc)
            {
                request.MarkSeen();
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
}
