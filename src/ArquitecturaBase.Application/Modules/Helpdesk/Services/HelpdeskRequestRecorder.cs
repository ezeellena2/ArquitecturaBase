using System.Globalization;
using System.Security.Cryptography;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Lo que entra en un pedido además de lo que escribió la persona: la cuenta, las capturas y la versión de la Api.
/// <see cref="PrepareAsync"/> corre antes del límite y sube las capturas con claves nuevas, como las fotos de la carga de un
/// formulario: si el límite no confirma, quedan sin <see cref="StoredFile"/> y las borra la limpieza diaria. Sin almacenamiento
/// privado el tope de capturas es 0, y una captura es un dato inválido de <c>files</c>.
/// <see cref="Record"/> corre adentro del límite de quien lo llama y no guarda.
/// </summary>
internal sealed class HelpdeskRequestRecorder(
    IUserReader users,
    IPrivateFileStore files,
    IStoredFileRepository storedFiles,
    IHelpdeskRequestRepository requests,
    IHelpdeskSettingsReader settings,
    IHelpdeskAppVersion appVersion,
    TimeProvider timeProvider)
{
    public async Task<Result<PreparedHelpdeskRequest>> PrepareAsync(Guid userId, IReadOnlyList<byte[]> captures,
        CancellationToken cancellationToken)
    {
        if (captures.Count > MaxCaptures) return FieldErrors.On(HelpdeskRequestErrors.AttachmentsUnavailable, "files");
        if (await users.FindByIdAsync(userId, cancellationToken) is not { } account) return UserErrors.NotFound;

        var uploaded = new List<StoredFile>(captures.Count);
        for (var position = 0; position < captures.Count; position++)
        {
            var content = captures[position];
            var contentType = HelpdeskRequest.AttachmentContentTypeOf(content)
                ?? throw new InvalidOperationException("The validator lets through only PNG or JPG screenshots.");
            var extension = contentType == "image/png" ? ".png" : ".jpg";
            var key = "helpdesk/" + Guid.CreateVersion7().ToString("N") + extension;
            await using (var stream = new MemoryStream(content, writable: false))
            {
                await files.WriteOnceAsync(key, stream, contentType, cancellationToken);
            }

            var name = "captura-" + (position + 1).ToString(CultureInfo.InvariantCulture) + extension;
            uploaded.Add(StoredFile.Create(userId, name, contentType, content.LongLength, Convert.ToHexStringLower(SHA256.HashData(content)), key, null));
        }

        return new PreparedHelpdeskRequest(account, uploaded);
    }

    /// <summary>Agrega los archivos y el pedido, con el nombre y el correo de la cuenta y la fecha del reloj.</summary>
    public Result<HelpdeskRequest> Record(CreateHelpdeskRequestRequest request, PreparedHelpdeskRequest prepared)
    {
        foreach (var file in prepared.Files) storedFiles.Add(file);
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
            timeProvider.GetUtcNow().UtcDateTime);
        if (created.IsSuccess) requests.Add(created.Value);
        return created;
    }

    /// <summary>Los topes del pedido: capturas y video dependen del almacenamiento privado; los topes del video, de Configuración.</summary>
    public async Task<Result<HelpdeskLimitsResponse>> LimitsAsync(CancellationToken cancellationToken)
    {
        var current = await settings.FindAsync(cancellationToken);
        var maxVideoBytes = files.IsAvailable ? current.MaxVideoMiB * 1024L * 1024L : 0L;
        return new HelpdeskLimitsResponse(
            MaxCaptures,
            HelpdeskRequest.MaxAttachmentBytes,
            HelpdeskRequest.AttachmentContentTypes,
            maxVideoBytes,
            current.MaxRecordingMinutes * 60,
            HelpdeskRequest.VideoContentTypes,
            HelpdeskRequest.MaxTitleLength,
            HelpdeskRequest.MaxDescriptionLength,
            appVersion.Version);
    }

    // The validator already capped the count at the entity's limit; without private storage, none.
    private int MaxCaptures => files.IsAvailable ? HelpdeskRequest.MaxAttachments : 0;
}

/// <summary>La cuenta de quien pide y las capturas ya subidas, sin confirmar todavía.</summary>
internal sealed record PreparedHelpdeskRequest(UserAccount Account, IReadOnlyList<StoredFile> Files)
{
    public override string ToString() => $"PreparedHelpdeskRequest {{ Files = {Files.Count}, Content = [REDACTED] }}";
}
