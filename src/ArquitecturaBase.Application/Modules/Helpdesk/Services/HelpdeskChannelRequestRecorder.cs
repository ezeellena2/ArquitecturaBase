using System.Globalization;
using System.Security.Cryptography;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskChannelRequestRecorder(
    IUserReader users,
    IPermissionService permissions,
    IPrivateFileStore files,
    IStoredFileRepository storedFiles,
    IHelpdeskRequestRepository requests,
    IHelpdeskRequestReader reader,
    IHelpdeskAppVersion appVersion,
    TimeProvider timeProvider)
{
    public SupportRequestLimits Limits() => new(
        files.IsAvailable ? HelpdeskRequest.MaxAttachments : 0,
        HelpdeskRequest.MaxAttachmentBytes,
        HelpdeskRequest.MaxTitleLength,
        HelpdeskRequest.MaxDescriptionLength);

    public async Task<bool> CanRequestAsync(Guid requesterUserId, CancellationToken cancellationToken)
    {
        if (requesterUserId == Guid.Empty) return false;
        if (await users.FindByIdAsync(requesterUserId, cancellationToken) is not { IsActive: true }) return false;
        return await permissions.HasPermissionAsync(requesterUserId, HelpdeskPermissions.Request, cancellationToken);
    }

    public static Result<HelpdeskRequestOrigin> ValidateInput(SupportRequestCreationRequest request)
    {
        if (request.RequesterUserId == Guid.Empty || request.ProposalId == Guid.Empty) return SupportRequestChannelErrors.Invalid;
        if (!Enum.IsDefined(request.Kind)) return SupportRequestChannelErrors.Invalid;
        if (HelpdeskRequestCodes.OriginOf(request.ChannelOrigin) is not { } origin || origin == HelpdeskRequestOrigin.App)
        {
            return SupportRequestChannelErrors.Invalid;
        }

        var trimmedTitle = request.Title?.Trim() ?? "";
        if (trimmedTitle.Length == 0 || trimmedTitle.Length > HelpdeskRequest.MaxTitleLength || !HelpdeskRequest.IsTitleText(trimmedTitle))
        {
            return SupportRequestChannelErrors.Invalid;
        }

        var trimmedDescription = request.Description?.Trim() ?? "";
        if (trimmedDescription.Length == 0
            || trimmedDescription.Length > HelpdeskRequest.MaxDescriptionLength
            || !StorableText.IsStorable(trimmedDescription))
        {
            return SupportRequestChannelErrors.Invalid;
        }

        if (request.Captures is null || request.Captures.Count > HelpdeskRequest.MaxAttachments)
        {
            return SupportRequestChannelErrors.Invalid;
        }

        foreach (var capture in request.Captures)
        {
            if (capture is null
                || string.IsNullOrWhiteSpace(capture.StorageKey)
                || capture.Size <= 0
                || capture.Size > HelpdeskRequest.MaxAttachmentBytes
                || !IsSha256Hex(capture.Sha256))
            {
                return SupportRequestChannelErrors.Invalid;
            }
        }

        return origin;
    }

    public async Task<Result<UserAccount>> AuthorizeAccountAsync(Guid requesterUserId, CancellationToken cancellationToken)
    {
        if (await users.FindByIdAsync(requesterUserId, cancellationToken) is not { IsActive: true } account)
        {
            return SupportRequestChannelErrors.Forbidden;
        }

        if (!await permissions.HasPermissionAsync(requesterUserId, HelpdeskPermissions.Request, cancellationToken))
        {
            return SupportRequestChannelErrors.Forbidden;
        }

        return account;
    }

    public async Task<Error?> CheckRateLimitAsync(Guid requesterUserId, int limitPerHour, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var recent = await reader.ListRecentCreationTimesAsync(requesterUserId, nowUtc.AddHours(-1), limitPerHour, cancellationToken);
        if (recent.Count < limitPerHour) return null;

        var oldestInWindow = recent[^1];
        var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((oldestInWindow.AddHours(1) - nowUtc).TotalSeconds));
        return SupportRequestChannelErrors.RateLimited(limitPerHour, retryAfterSeconds);
    }

    public async Task<Result<IReadOnlyList<StoredFile>>> CopyCapturesAsync(
        Guid requesterUserId,
        IReadOnlyList<SupportRequestCaptureDescriptor> captures,
        CancellationToken cancellationToken)
    {
        if (captures.Count == 0) return Array.Empty<StoredFile>();
        if (!files.IsAvailable) return SupportRequestChannelErrors.Invalid;

        var copied = new List<StoredFile>(captures.Count);
        for (var position = 0; position < captures.Count; position++)
        {
            var descriptor = captures[position];
            var bytes = await ReadBoundedAsync(descriptor.StorageKey, cancellationToken);
            if (bytes is null || bytes.LongLength != descriptor.Size) return SupportRequestChannelErrors.Invalid;

            var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(sha256, descriptor.Sha256, StringComparison.OrdinalIgnoreCase)) return SupportRequestChannelErrors.Invalid;
            if (HelpdeskRequest.AttachmentContentTypeOf(bytes) is not { } contentType) return SupportRequestChannelErrors.Invalid;

            var extension = contentType == "image/png" ? ".png" : ".jpg";
            var key = "helpdesk/" + Guid.CreateVersion7().ToString("N") + extension;
            await using (var target = new MemoryStream(bytes, writable: false))
            {
                await files.WriteOnceAsync(key, target, contentType, cancellationToken);
            }

            var name = "captura-" + (position + 1).ToString(CultureInfo.InvariantCulture) + extension;
            copied.Add(StoredFile.Create(requesterUserId, name, contentType, bytes.LongLength, sha256, key, null));
        }

        return copied;
    }

    public async Task<Result<HelpdeskRequest>> RecordInTransactionAsync(
        SupportRequestCreationRequest request,
        HelpdeskRequestOrigin origin,
        UserAccount account,
        IReadOnlyList<StoredFile> copiedFiles,
        int limitPerHour,
        CancellationToken cancellationToken)
    {
        await requests.LockRequesterAsync(request.RequesterUserId, cancellationToken);

        if (await reader.FindByProposalIdAsync(request.ProposalId, cancellationToken) is { } existing)
        {
            return existing.RequesterUserId == request.RequesterUserId
                ? SupportRequestChannelErrors.AlreadyCreated(existing.Id, existing.TicketKey)
                : SupportRequestChannelErrors.Invalid;
        }

        if (await CheckRateLimitAsync(request.RequesterUserId, limitPerHour, cancellationToken) is { } rateLimited)
        {
            return rateLimited;
        }

        foreach (var file in copiedFiles) storedFiles.Add(file);

        var type = request.Kind switch
        {
            SupportRequestKind.Problem => HelpdeskRequestType.Problem,
            SupportRequestKind.Improvement => HelpdeskRequestType.Improvement,
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, "Unknown support request kind."),
        };

        var created = HelpdeskRequest.CreateFromChannel(
            type,
            request.Title,
            request.Description,
            account.Id,
            account.DisplayName ?? "",
            account.Email ?? "",
            origin,
            request.ProposalId,
            appVersion.Version,
            [.. copiedFiles.Select(file => file.Id)],
            timeProvider.GetUtcNow().UtcDateTime);
        if (created.IsFailure) return SupportRequestChannelErrors.Invalid;

        requests.Add(created.Value);
        return created;
    }

    private async Task<byte[]?> ReadBoundedAsync(string storageKey, CancellationToken cancellationToken)
    {
        await using var source = await files.OpenReadAsync(storageKey, cancellationToken);
        if (source is null) return null;

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > HelpdeskRequest.MaxAttachmentBytes) return null;
            buffer.Write(chunk, 0, read);
        }

        return buffer.Length == 0 ? null : buffer.ToArray();
    }

    private static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != 64) return false;
        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character)) return false;
        }

        return true;
    }
}
