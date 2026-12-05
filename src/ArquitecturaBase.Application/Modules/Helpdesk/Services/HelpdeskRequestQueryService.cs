using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// «Mis pedidos»: valida la consulta, lee los pedidos propios y los que sigue quien pide o, con <c>scope=all</c> y
/// <c>helpdesk.readall</c>, los de todos. <c>requesterName</c> y <c>authorName</c> van siempre que la cuenta tenga nombre, y
/// <c>hasNews</c> es de quien lista. El detalle y las
/// capturas los ve quien pidió, quien sigue, quien tiene <c>helpdesk.readall</c> o, si el pedido está abierto, cualquiera con
/// <c>helpdesk.request</c>; abrir un pedido propio o seguido borra lo nuevo de esa persona en su único límite.
/// </summary>
internal sealed partial class HelpdeskRequestQueryService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskAccessPolicy access,
    IHelpdeskRequestReader reader,
    IHelpdeskRequestRepository requests,
    IPrivateFileStore files,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskRequestQueryService> logger) : IHelpdeskRequestQueryService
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
                row.RequesterUserId == userId ? row.HasNews : row.FollowerHasNews))],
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

        var canJoin = isOpen && !isMine && !row.IsFollowing;
        var canReply = (isMine || row.IsFollowing) && row.TicketKey is not null;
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
            row.Video is { } video ? new HelpdeskCaptureResponse(video.FileId, video.ContentType) : null,
            HelpdeskRequestCodes.DetailOrigin(row.Origin),
            row.IsFollowing,
            canJoin,
            canReply);
    }

    public async Task<Result<HelpdeskCaptureFileResponse>> OpenCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        var userId = SignedInUser();
        if (await reader.FindCaptureAsync(requestId, fileId, userId, cancellationToken) is not { } capture)
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var isOpen = HelpdeskRequest.IsOpenState(capture.State, capture.TicketKey, capture.TicketStatus);
        if (!await access.CanSeeAsync(userId, capture.RequesterUserId, capture.IsFollowing, isOpen, cancellationToken))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var content = await files.OpenReadAsync(capture.StorageKey, cancellationToken);
        if (content is null)
        {
            CaptureMissing(logger, requestId, fileId);
            return HelpdeskRequestErrors.NotFound;
        }

        return new HelpdeskCaptureFileResponse(content, capture.ContentType);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The screenshot {FileId} of support request {RequestId} is not in the private storage")]
    private static partial void CaptureMissing(ILogger logger, Guid requestId, Guid fileId);
}
