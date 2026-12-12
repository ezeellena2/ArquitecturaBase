using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Services.Notifications;

/// <summary>
/// Abre la suscripción de avisos en vivo de la cuenta autenticada (ADR 0043). Verifica que la cuenta exista y siga activa,
/// carga sus permisos efectivos una sola vez al conectar y delega la gestión del stream en <see cref="ILiveNoticeHub"/>.
/// </summary>
internal sealed class LiveNoticeService(
    ICurrentUser currentUser,
    IUserReader users,
    IPermissionService permissionService,
    ILiveNoticeHub hub,
    ILogger<LiveNoticeService> logger) : ILiveNoticeService
{
    public Task<Result<LiveNoticeStreamResponse>> OpenAsync(LiveNoticeResumePoint? resumeFrom, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<LiveNoticeStreamResponse>>(logger, "OpenLiveNotices", async () =>
        {
            // M14: checking the room is in memory; reading the account and its permissions is not, and every attempt the hub
            // turned away paid for it.
            if (currentUser.UserId is { } candidate && hub.CheckCapacity(candidate) is { IsFailure: true } full)
            {
                return full.Error;
            }

            var user = currentUser.UserId is { } userId
                ? await users.FindByIdAsync(userId, cancellationToken)
                : null;

            if (user is null || !user.IsActive)
            {
                return UserErrors.NotFound;
            }

            var granted = await permissionService.GetPermissionsAsync(user.Id, cancellationToken);
            var effectivePermissions = new HashSet<string>(granted, StringComparer.Ordinal);

            return hub.TryOpen(user.Id, effectivePermissions, currentUser.SessionExpiresAtUtc, resumeFrom);
        });
}
