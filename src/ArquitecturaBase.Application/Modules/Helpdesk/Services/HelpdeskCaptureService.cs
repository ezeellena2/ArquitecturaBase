using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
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
    ILogger<HelpdeskCaptureService> logger) : IHelpdeskCaptureService
{
    public async Task<Result<HelpdeskCaptureFileResponse>> OpenAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("Reading a support request needs a signed-in user.");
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The screenshot {FileId} of support request {RequestId} is not in the private storage")]
    private static partial void CaptureMissing(ILogger logger, Guid requestId, Guid fileId);
}
