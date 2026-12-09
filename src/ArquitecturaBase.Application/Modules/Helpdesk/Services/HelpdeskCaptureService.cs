using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Abre una captura o el video de un pedido con la regla de <see cref="HelpdeskAccessPolicy"/> (quien pidió, quien sigue,
/// <c>helpdesk.readall</c> o, abierto, cualquiera con <c>helpdesk.request</c>); lo que no está en la base o en el
/// almacenamiento privado es <c>Helpdesk.Request.NotFound</c>. Se separó del detalle en la fase 6, que le sumó el plazo de
/// «¿Se arregló?».
/// </summary>
internal sealed partial class HelpdeskCaptureService(
    ICurrentUser currentUser,
    HelpdeskAccessPolicy access,
    IHelpdeskRequestReader reader,
    IPrivateFileStore files,
    IHelpdeskPlaybackToken playback,
    ILogger<HelpdeskCaptureService> logger) : IHelpdeskCaptureService
{
    public async Task<Result<HelpdeskCaptureFileResponse>> OpenAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        var capture = await FindVisibleAsync(ActorId(), requestId, fileId, cancellationToken);
        if (capture is null) return HelpdeskRequestErrors.NotFound;

        var content = await files.OpenReadAsync(capture.StorageKey, cancellationToken);
        if (content is null)
        {
            CaptureMissing(logger, requestId, fileId);
            return HelpdeskRequestErrors.NotFound;
        }

        return new HelpdeskCaptureFileResponse(content, capture.ContentType);
    }

    public async Task<Result<string>> IssuePlaybackAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        var actorId = ActorId();
        if (await FindVisibleAsync(actorId, requestId, fileId, cancellationToken) is not { IsVideo: true })
            return HelpdeskRequestErrors.NotFound;

        return playback.Issue(actorId, requestId, fileId);
    }

    private Guid ActorId() =>
        currentUser.UserId ?? throw new InvalidOperationException("Reading a support request needs a signed-in user.");

    private async Task<HelpdeskCaptureFileRow?> FindVisibleAsync(Guid userId, Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        if (await reader.FindCaptureAsync(requestId, fileId, userId, cancellationToken) is not { } capture)
        {
            return null;
        }

        var isOpen = HelpdeskRequest.IsOpenState(capture.State, capture.TicketKey, capture.TicketStatus);
        if (!await access.CanSeeAsync(userId, capture.RequesterUserId, capture.IsFollowing, isOpen, cancellationToken))
        {
            return null;
        }

        return capture;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The screenshot {FileId} of support request {RequestId} is not in the private storage")]
    private static partial void CaptureMissing(ILogger logger, Guid requestId, Guid fileId);
}
