using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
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
/// «Mis pedidos»: valida la consulta, lee los pedidos de quien pide o, con <c>scope=all</c> y <c>helpdesk.readall</c> (o
/// lo que lo incluye), los de todos con quién pidió cada uno. El nombre sólo va en «De todos» y lo nuevo sólo en los propios. El detalle de un pedido lo ve
/// quien pidió o quien tiene <c>helpdesk.readall</c>; a cualquier otra persona le responde como si no existiera. Abrir el
/// propio borra lo nuevo (el único límite que escribe); las capturas se abren sin tocarlo.
/// </summary>
internal sealed partial class HelpdeskRequestQueryService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    IPermissionService permissions,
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
        if (all && !await permissions.HasPermissionAsync(userId, HelpdeskPermissions.ReadAll, cancellationToken))
        {
            return HelpdeskRequestErrors.ReadAllForbidden;
        }

        var page = await reader.ListAsync(request, all ? null : userId, cancellationToken);
        return new PagedResult<HelpdeskRequestListItemResponse>(
            [.. page.Items.Select(row => new HelpdeskRequestListItemResponse(row.Id, row.TicketKey, HelpdeskRequestCodes.Of(row.Type), row.Title,
                row.CreatedAtUtc, HelpdeskRequestCodes.Shown(row.State, row.TicketStatus), all ? row.RequesterName : null,
                row.HasNews && row.RequesterUserId == userId))],
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<Result<HelpdeskRequestDetailResponse>> GetAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var userId = SignedInUser();
        if (await reader.FindDetailAsync(requestId, cancellationToken) is not { } row
            || !await CanSeeAsync(userId, row.RequesterUserId, cancellationToken))
        {
            return HelpdeskRequestErrors.NotFound;
        }

        var isMine = row.RequesterUserId == userId;
        if (isMine && row.NewsAtUtc is { } newsAt) await MarkSeenAsync(requestId, newsAt, cancellationToken);

        // The conversation by date; two messages of the same instant go by id so the order never changes between reads.
        var messages = row.SupportComments
            .Select(comment => new HelpdeskMessageResponse(comment.Id, HelpdeskRequestCodes.Support, comment.Text, comment.WrittenAtUtc, null))
            .Concat(row.Replies.Select(reply => new HelpdeskMessageResponse(reply.Id, HelpdeskRequestCodes.Requester, reply.Text,
                reply.CreatedAtUtc, HelpdeskRequestCodes.Of(reply.State))))
            .OrderBy(message => message.CreatedAtUtc).ThenBy(message => message.Id)
            .ToList();
        return new HelpdeskRequestDetailResponse(row.Id, row.TicketKey, HelpdeskRequestCodes.Of(row.Type), row.Title, row.CreatedAtUtc,
            HelpdeskRequestCodes.Shown(row.State, row.TicketStatus), row.RequesterName, isMine, row.Description,
            [.. row.Captures.Select(capture => new HelpdeskCaptureResponse(capture.FileId, capture.ContentType))], messages,
            row.Video is { } video ? new HelpdeskCaptureResponse(video.FileId, video.ContentType) : null,
            HelpdeskRequestCodes.DetailOrigin(row.Origin));
    }

    public async Task<Result<HelpdeskCaptureFileResponse>> OpenCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        var userId = SignedInUser();
        if (await reader.FindCaptureAsync(requestId, fileId, cancellationToken) is not { } capture
            || !await CanSeeAsync(userId, capture.RequesterUserId, cancellationToken))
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

    private async Task<bool> CanSeeAsync(Guid userId, Guid requesterUserId, CancellationToken cancellationToken) =>
        requesterUserId == userId || await permissions.HasPermissionAsync(userId, HelpdeskPermissions.ReadAll, cancellationToken);

    // Only the news the person is seeing: one that arrived between the read and this limit stays new.
    private async Task MarkSeenAsync(Guid requestId, DateTime seenNewsAtUtc, CancellationToken cancellationToken) =>
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (await requests.GetAsync(requestId, ct) is { } request && request.NewsAtUtc == seenNewsAtUtc) request.MarkSeen();
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The screenshot {FileId} of support request {RequestId} is not in the private storage")]
    private static partial void CaptureMissing(ILogger logger, Guid requestId, Guid fileId);
}
