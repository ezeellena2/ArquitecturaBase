using System.Globalization;
using System.Security.Cryptography;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Lo que entra en un pedido además de lo que escribió la persona: la cuenta, las capturas, el video opcional y la versión de
/// la Api. <see cref="PrepareAsync"/> corre antes del límite, valida primero el video ya subido en el Storage (sin bajarlo
/// entero) y después sube las capturas con claves nuevas: si algo falla o el límite no confirma, lo no referenciado queda para
/// la limpieza diaria. <see cref="Record"/> corre adentro del límite de quien lo llama y no guarda.
/// </summary>
internal sealed class HelpdeskRequestRecorder(
    IUserReader users,
    IPrivateFileStore files,
    IStoredFileReader storedFileReader,
    IStoredFileRepository storedFiles,
    IHelpdeskRequestRepository requests,
    IHelpdeskSettingsReader settings,
    IHelpdeskAppVersion appVersion,
    TimeProvider timeProvider)
{

    public async Task<Result<PreparedHelpdeskRequest>> PrepareAsync(Guid userId, IReadOnlyList<HelpdeskCaptureUpload> captures,
        string? videoKey, CancellationToken cancellationToken)
    {
        if (captures.Count > MaxCaptures) return FieldErrors.On(HelpdeskRequestErrors.AttachmentsUnavailable, "files");

        var inspected = await InspectCapturesAsync(captures, cancellationToken);
        if (inspected.IsFailure) return inspected.Error;

        StoredFile? video = null;
        if (videoKey is not null)
        {
            if (!files.IsAvailable) return FieldErrors.On(HelpdeskRequestErrors.VideoUnavailable, "videoKey");
            if (!HelpdeskRequest.TryParseVideoKey(videoKey, out var keyOwnerId) || keyOwnerId != userId)
            {
                return FieldErrors.On(HelpdeskRequestErrors.VideoKeyInvalid, "videoKey");
            }

            if ((await storedFileReader.ListReferencedKeysAsync([videoKey], cancellationToken)).Count > 0)
            {
                return FieldErrors.On(HelpdeskRequestErrors.VideoKeyInvalid, "videoKey");
            }

            var currentSettings = await settings.FindAsync(cancellationToken);
            var maxVideoBytes = currentSettings.MaxVideoMiB * 1024L * 1024L;
            var header = await files.ReadHeaderAsync(videoKey, HelpdeskRequest.VideoHeaderBytes, cancellationToken);
            if (header is null) return FieldErrors.On(HelpdeskRequestErrors.VideoMissing, "videoKey");
            if (header.Size <= 0 || header.Size > maxVideoBytes) return FieldErrors.On(HelpdeskRequestErrors.VideoTooLarge, "videoKey");
            if (HelpdeskRequest.VideoContentTypeOf(header.Header) is not { } videoType)
            {
                return FieldErrors.On(HelpdeskRequestErrors.VideoTypeInvalid, "videoKey");
            }

            video = StoredFile.Create(userId, HelpdeskRequest.VideoFileNameOf(videoType), videoType, header.Size, "", videoKey, null);
        }

        if (await users.FindByIdAsync(userId, cancellationToken) is not { } account) return UserErrors.NotFound;

        var uploaded = new List<StoredFile>(captures.Count);
        for (var position = 0; position < captures.Count; position++)
        {
            var capture = captures[position];
            var (contentType, hash) = inspected.Value[position];
            var extension = contentType == "image/png" ? ".png" : ".jpg";
            var key = "helpdesk/" + Guid.CreateVersion7().ToString("N") + extension;
            await using (var stream = capture.OpenRead())
            {
                await files.WriteOnceAsync(key, stream, contentType, cancellationToken);
            }

            var name = "captura-" + (position + 1).ToString(CultureInfo.InvariantCulture) + extension;
            uploaded.Add(StoredFile.Create(userId, name, contentType, capture.Length, hash, key, null));
        }

        return new PreparedHelpdeskRequest(account, uploaded, video);
    }

    // Inspect every capture before uploading any. The form already owns the buffered content and opens it on demand.
    private static async Task<Result<(string ContentType, string Hash)[]>> InspectCapturesAsync(
        IReadOnlyList<HelpdeskCaptureUpload> captures, CancellationToken cancellationToken)
    {
        var inspected = new (string ContentType, string Hash)[captures.Count];
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        var header = new byte[HelpdeskRequest.AttachmentHeaderBytes];
        for (var position = 0; position < captures.Count; position++)
        {
            await using var content = captures[position].OpenRead();
            var read = await content.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
            if (HelpdeskRequest.AttachmentContentTypeOf(header.AsSpan(0, read)) is not { } contentType)
            {
                return FieldErrors.On(HelpdeskRequestErrors.AttachmentTypeInvalid, "files");
            }

            content.Position = 0;
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, cancellationToken));
            if (!hashes.Add(hash)) return FieldErrors.On(HelpdeskRequestErrors.AttachmentRepeated, "files");

            inspected[position] = (contentType, hash);
        }

        return inspected;
    }

    /// <summary>Agrega los archivos y el pedido, con el nombre y el correo de la cuenta y la fecha del reloj.</summary>
    public Result<HelpdeskRequest> Record(CreateHelpdeskRequestRequest request, PreparedHelpdeskRequest prepared)
    {
        foreach (var file in prepared.Files) storedFiles.Add(file);
        if (prepared.Video is { } video) storedFiles.Add(video);
        var created = HelpdeskRequest.Create(
            HelpdeskRequestCodes.TypeOf(request.Type) ?? throw new InvalidOperationException("The validator lets through only known types."),
            request.Title!,
            request.Description!,
            prepared.Account.Id,
            prepared.Account.DisplayName ?? "",
            prepared.Account.Email ?? "",
            request.ScreenName!,
            request.ScreenPath!,
            request.LastTraceId,
            appVersion.Version,
            [.. prepared.Files.Select(file => file.Id)],
            timeProvider.GetUtcNow().UtcDateTime,
            prepared.Video?.Id);
        if (created.IsSuccess) requests.Add(created.Value);
        return created;
    }

    // The validator already capped the count at the entity's limit; without private storage, none: what the limits announce.
    private int MaxCaptures => HelpdeskLimitsService.MaxCapturesWith(files);
}

/// <summary>La cuenta de quien pide, las capturas ya subidas y el video verificado, sin confirmar todavía.</summary>
internal sealed record PreparedHelpdeskRequest(UserAccount Account, IReadOnlyList<StoredFile> Files, StoredFile? Video)
{
    public override string ToString() =>
        $"PreparedHelpdeskRequest {{ Files = {Files.Count}, HasVideo = {Video is not null}, Content = [REDACTED] }}";
}
