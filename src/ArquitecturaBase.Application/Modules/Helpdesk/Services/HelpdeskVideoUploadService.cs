using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskVideoUploadService(
    ICurrentUser currentUser,
    IPrivateFileUploadGrantIssuer grantIssuer,
    TimeProvider timeProvider,
    ILogger<HelpdeskVideoUploadService> logger) : IHelpdeskVideoUploadService
{
    public Task<Result<HelpdeskVideoUploadGrantResponse>> CreateAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<HelpdeskVideoUploadGrantResponse>>(logger, "CreateHelpdeskVideoUploadGrant", async () =>
        {
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Creating a support video upload grant needs a signed-in user.");
            if (!grantIssuer.IsAvailable) return HelpdeskRequestErrors.VideoStorageUnavailable;

            var key = HelpdeskRequest.VideoKeyFor(userId, Guid.CreateVersion7());
            var expiresAtUtc = timeProvider.GetUtcNow().UtcDateTime.Add(IPrivateFileUploadGrantIssuer.MaxLifetime);
            var uploadUri = await grantIssuer.CreateUploadGrantAsync(key, expiresAtUtc, cancellationToken);
            return new HelpdeskVideoUploadGrantResponse(key, uploadUri.AbsoluteUri, expiresAtUtc);
        });
}
