using System.Globalization;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El envío de un pedido a Jira sin duplicar (ADR 0018), en tres pasos que el worker corre cada uno en su scope. La reserva
/// toma la fila sin esperar a nadie (<c>FOR NO KEY UPDATE SKIP LOCKED</c>) y le pone un dueño nuevo y un vencimiento mayor
/// que el peor caso del HTTP; guarda con <see cref="CommitPolicy.OnAnyResult"/>, porque una reserva vencida cuenta un intento
/// aunque no lo tome. El efecto corre sin transacción: busca antes de crear si el intento anterior quedó incierto, guarda la
/// clave apenas existe en su propio límite y sube sólo las capturas que el ticket no tiene. La confirmación guarda el
/// resultado sólo si la reserva sigue siendo propia. Los logs llevan el id del pedido, la clave y los códigos, nunca el
/// contenido, el nombre ni el correo. Antes del efecto, el worker corre la clasificación con IA (fase 5,
/// <see cref="IHelpdeskClassificationService"/>): la reserva lleva en qué iba y el borrador, la guardada; la confirmación suelta
/// sin contar un intento el pedido que espera a la IA, y el que Jira rechazó por la clasificación queda sin ella y vuelve a
/// tocarle enseguida.
/// </summary>
internal sealed partial class HelpdeskDispatchService(
    IHelpdeskRequestRepository requests,
    IHelpdeskRequestReader reader,
    IHelpdeskTicketClient tickets,
    IPrivateFileStore files,
    IOptions<HelpdeskOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskDispatchService> logger) : IHelpdeskDispatchService
{
    /// <summary>
    /// Lo que dura una reserva: más que el peor caso del efecto, que incluye buscar, crear, listar, cinco capturas de 30 s y
    /// un video de hasta 10 minutos (<see cref="VideoUploadTimeout"/>).
    /// </summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(30);

    /// <summary>Lo que espera la subida del video a Jira, sin cargarlo entero en memoria.</summary>
    public static readonly TimeSpan VideoUploadTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Cuántos pedidos lee el worker en cada vuelta.</summary>
    public const int DueBatchSize = 20;

    public async Task<IReadOnlyList<Guid>> ListDueIdsAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled) return [];
        OperationLog.Handling(logger, "ListDueHelpdeskRequests");
        var ids = await reader.ListDueIdsAsync(timeProvider.GetUtcNow().UtcDateTime, DueBatchSize, cancellationToken);
        OperationLog.Handled(logger, "ListDueHelpdeskRequests");
        return ids;
    }

    public Task<HelpdeskDispatchWorkResponse?> ReserveAsync(Guid requestId, CancellationToken cancellationToken) =>
        ReserveAsync(requestId, classificationCompleted: false, cancellationToken);

    public async Task<HelpdeskDispatchWorkResponse?> ReserveAsync(Guid requestId, bool classificationCompleted,
        CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled) return null;
        OperationLog.Handling(logger, "ReserveHelpdeskRequest");

        // Not taking the request is the common answer (another host has it, or it is not due): it is not a failure to log.
        var reserved = await unitOfWork.ExecuteInTransactionAsync(ct => ReserveCoreAsync(requestId, classificationCompleted, ct),
            CommitPolicy.OnAnyResult, cancellationToken);
        OperationLog.Handled(logger, "ReserveHelpdeskRequest");
        return reserved.IsSuccess ? reserved.Value : null;
    }

    public async Task<HelpdeskSendResponse> SendAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        OperationLog.Handling(logger, "SendHelpdeskRequest");
        var outcome = await SendCoreAsync(work, cancellationToken);
        OperationLog.Handled(logger, "SendHelpdeskRequest");
        return new HelpdeskSendResponse(outcome);
    }

    public Task<Result> CompleteAsync(HelpdeskDispatchWorkResponse work, HelpdeskSendResponse sent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(sent);
        return OperationLog.RunAsync(logger, "CompleteHelpdeskRequest", () => unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var request = await requests.GetAsync(work.RequestId, ct);
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            if (request is null || !request.IsReservedBy(work.Owner, nowUtc)) return HelpdeskRequestErrors.Reserved;

            switch (sent.Outcome)
            {
                case HelpdeskDispatchOutcome.Delivered:
                    return request.MarkReceived();
                case HelpdeskDispatchOutcome.Uncertain:
                    request.RecordUncertain(nowUtc);
                    return Result.Success();
                case HelpdeskDispatchOutcome.Failed:
                    request.RecordFailure(nowUtc);
                    return Result.Success();
                case HelpdeskDispatchOutcome.Waiting:
                    return request.AwaitClassification(nowUtc);
                case HelpdeskDispatchOutcome.ClassificationRejected:
                    return request.RecordClassificationRejected(nowUtc);
                default:
                    throw new ArgumentOutOfRangeException(nameof(sent), sent.Outcome, "Unknown dispatch outcome.");
            }
        }, CommitPolicy.OnSuccess, cancellationToken));
    }

    /// <summary>El nombre estable de una captura en Jira: su orden desde 1, el archivo guardado y la extensión de su tipo.</summary>
    internal static string CaptureFileName(int position, Guid storedFileId, string contentType) =>
        "captura-" + (position + 1).ToString(CultureInfo.InvariantCulture) + "-" + storedFileId.ToString("D")
        + (contentType == "image/png" ? ".png" : ".jpg");

    /// <summary>El nombre estable del video en Jira: <c>video-&lt;id del StoredFile&gt;.&lt;extensión&gt;</c>.</summary>
    internal static string VideoFileName(Guid storedFileId, string contentType) =>
        "video-" + storedFileId.ToString("D") + contentType switch
        {
            "video/mp4" => ".mp4",
            "video/quicktime" => ".mov",
            "video/webm" => ".webm",
            _ => throw new ArgumentOutOfRangeException(nameof(contentType), contentType, "Unsupported video content type."),
        };

    private async Task<Result<HelpdeskDispatchWorkResponse?>> ReserveCoreAsync(Guid requestId, bool classificationCompleted,
        CancellationToken ct)
    {
        if (await requests.GetForDispatchAsync(requestId, ct) is not { } request || request.State == HelpdeskRequestState.Received)
        {
            return Result.Success<HelpdeskDispatchWorkResponse?>(null);
        }

        // A new owner per reservation: a late result of an earlier reservation, even from this host, is never taken as its own.
        var owner = Guid.CreateVersion7();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var reserved = request.Reserve(owner, nowUtc.Add(LeaseDuration), nowUtc, classificationCompleted);
        if (reserved.IsFailure) return reserved.Error;

        var captures = await reader.ListAttachmentFilesAsync(request.Id, ct);
        var video = request.VideoFileId is not null ? await reader.FindVideoFileAsync(request.Id, ct) : null;
        return new HelpdeskDispatchWorkResponse(
            request.Id,
            owner,
            request.TicketKey,
            request.LastAttemptUncertain,
            Draft(request),
            [.. captures.Select(file => new HelpdeskDispatchCapture(
                CaptureFileName(file.Position, file.StoredFileId, file.ContentType), file.StorageKey, file.ContentType))],
            video is null
                ? null
                : new HelpdeskDispatchCapture(VideoFileName(video.StoredFileId, video.ContentType), video.StorageKey, video.ContentType))
        {
            ClassificationState = request.ClassificationState,
            ClassificationOperation = request is { TicketKey: null, ClassificationState: HelpdeskClassificationState.Requested }
                ? HelpdeskClassificationRequestPolicy.Request(request)
                : null,
        };
    }

    private HelpdeskTicketDraft Draft(HelpdeskRequest request) => new(
        request.Type,
        request.Title,
        request.Description,
        [options.Value.CustomerLabel ?? throw new InvalidOperationException("The validator requires the customer label with Helpdesk on."),
            HelpdeskTicketDraft.RequestLabel(request.Id), .. request.Origin == HelpdeskRequestOrigin.System ? [HelpdeskTicketDraft.SystemLabel] : (string[])[]],
        new HelpdeskTicketHeader(request.RequesterName, request.RequesterEmail, request.ScreenName, request.ScreenPath,
            request.AppVersion, request.LastTraceId, request.Origin),
        HelpdeskTicketClassification.Of(request));

    private async Task<HelpdeskDispatchOutcome> SendCoreAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken)
    {
        var key = work.TicketKey;
        if (key is null)
        {
            var found = await FindOrCreateAsync(work, cancellationToken);
            if (found.Key is not { } created) return found.Outcome;

            // The key is saved right away, in its own boundary, even if the reservation expired meanwhile: the ticket exists.
            var recorded = await unitOfWork.ExecuteInTransactionAsync(async ct =>
                await requests.GetAsync(work.RequestId, ct) is { } request ? request.RecordTicket(created) : HelpdeskRequestErrors.TicketMissing,
                CommitPolicy.OnSuccess, cancellationToken);
            if (recorded.IsFailure)
            {
                TicketKeyNotRecorded(logger, work.RequestId, created, recorded.Error.Code);
                return HelpdeskDispatchOutcome.Uncertain;
            }

            key = created;
        }

        return await AttachMissingAsync(work, key, cancellationToken);
    }

    private async Task<(string? Key, HelpdeskDispatchOutcome Outcome)> FindOrCreateAsync(HelpdeskDispatchWorkResponse work,
        CancellationToken cancellationToken)
    {
        if (work.SearchFirst)
        {
            switch (await tickets.FindByLabelAsync(HelpdeskTicketDraft.RequestLabel(work.RequestId), cancellationToken))
            {
                case HelpdeskTicketFindResult.Found found:
                    TicketFound(logger, work.RequestId, found.Key);
                    return (found.Key, HelpdeskDispatchOutcome.Delivered);
                case HelpdeskTicketFindResult.Uncertain:
                    SearchUncertain(logger, work.RequestId);
                    return (null, HelpdeskDispatchOutcome.Uncertain);
            }
        }

        switch (await tickets.CreateAsync(work.Draft, cancellationToken))
        {
            case HelpdeskTicketCreateResult.Created created:
                TicketCreated(logger, work.RequestId, created.Key);
                return (created.Key, HelpdeskDispatchOutcome.Delivered);
            case HelpdeskTicketCreateResult.Rejected rejected:
                CreateRejected(logger, work.RequestId, rejected.StatusCode);
                return (null, HelpdeskDispatchOutcome.Failed);
            case HelpdeskTicketCreateResult.ClassificationRejected:
                // Certain: there is no ticket. The confirmation saves it unclassified and the create is repeated at once without them.
                ClassificationRejected(logger, work.RequestId);
                return (null, HelpdeskDispatchOutcome.ClassificationRejected);
            default:
                CreateUncertain(logger, work.RequestId);
                return (null, HelpdeskDispatchOutcome.Uncertain);
        }
    }

    // A failure here keeps the key: the next attempt lists the ticket again and uploads only what is missing.
    private async Task<HelpdeskDispatchOutcome> AttachMissingAsync(HelpdeskDispatchWorkResponse work, string key,
        CancellationToken cancellationToken)
    {
        if (work.Captures.Count == 0 && work.Video is null) return HelpdeskDispatchOutcome.Delivered;
        if (await tickets.ListAttachmentNamesAsync(key, cancellationToken) is not HelpdeskTicketAttachmentsResult.Listed listed)
        {
            AttachmentsNotListed(logger, work.RequestId, key);
            return HelpdeskDispatchOutcome.Failed;
        }

        var present = listed.FileNames.ToHashSet(StringComparer.Ordinal);
        foreach (var capture in work.Captures.Where(capture => !present.Contains(capture.FileName)))
        {
            if (!await AttachFileAsync(work.RequestId, key, capture, timeout: null, cancellationToken))
            {
                return HelpdeskDispatchOutcome.Failed;
            }
        }

        if (work.Video is { } video && !present.Contains(video.FileName)
            && !await AttachFileAsync(work.RequestId, key, video, VideoUploadTimeout, cancellationToken))
        {
            return HelpdeskDispatchOutcome.Failed;
        }

        return HelpdeskDispatchOutcome.Delivered;
    }

    private async Task<bool> AttachFileAsync(Guid requestId, string key, HelpdeskDispatchCapture file, TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        await using var content = await files.OpenReadAsync(file.StorageKey, cancellationToken);
        if (content is null)
        {
            CaptureMissing(logger, requestId, file.FileName);
            return false;
        }

        if (await tickets.AttachAsync(key, file.FileName, file.ContentType, content, cancellationToken, timeout)
            is not HelpdeskTicketAttachResult.Attached)
        {
            CaptureNotAttached(logger, requestId, key, file.FileName);
            return false;
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} created ticket {TicketKey}")]
    private static partial void TicketCreated(ILogger logger, Guid requestId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} found its ticket {TicketKey} after an uncertain attempt")]
    private static partial void TicketFound(ILogger logger, Guid requestId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk request {RequestId} got no certain answer creating its ticket; the next attempt searches first")]
    private static partial void CreateUncertain(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk request {RequestId} got no certain answer searching its ticket; nothing was created")]
    private static partial void SearchUncertain(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira rejected the ticket of helpdesk request {RequestId} with status {StatusCode}")]
    private static partial void CreateRejected(ILogger logger, Guid requestId, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira rejected the component or the priority of helpdesk request {RequestId}; its ticket is created again without them")]
    private static partial void ClassificationRejected(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Helpdesk request {RequestId} could not record ticket {TicketKey}: {ErrorCode}")]
    private static partial void TicketKeyNotRecorded(ILogger logger, Guid requestId, string ticketKey, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The attachments of ticket {TicketKey} for helpdesk request {RequestId} could not be listed")]
    private static partial void AttachmentsNotListed(ILogger logger, Guid requestId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Screenshot {FileName} of ticket {TicketKey} for helpdesk request {RequestId} was not attached")]
    private static partial void CaptureNotAttached(ILogger logger, Guid requestId, string ticketKey, string fileName);

    [LoggerMessage(Level = LogLevel.Error, Message = "Screenshot {FileName} of helpdesk request {RequestId} is missing from the private storage")]
    private static partial void CaptureMissing(ILogger logger, Guid requestId, string fileName);
}
