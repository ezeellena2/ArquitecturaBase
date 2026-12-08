using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Users;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Services.Users;

/// <summary>
/// La lectura del perfil de la sesión. Va aparte de <see cref="ProfileService"/> porque juntas suman más de 8
/// dependencias: la fecha del último ingreso y los permisos solo los pide esta. No abre límite.
/// </summary>
internal sealed class ProfileQueryService(
    ICurrentUser currentUser,
    IUserReader users,
    IPermissionService permissionService,
    IPhoneNumberParser phoneNumbers,
    ILogger<ProfileQueryService> logger) : IProfileQueryService
{
    public Task<Result<CurrentUserResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<CurrentUserResponse>>(logger, "GetProfile", async () =>
        {
            var profile = currentUser.UserId is { } userId
                ? await users.FindProfileProjectionAsync(userId, cancellationToken)
                : null;

            if (profile is null)
            {
                return UserErrors.NotFound;
            }

            var permissions = await permissionService.GetPermissionsAsync(profile.Id, cancellationToken);

            // Sin número, Create falla y los dos quedan en null, igual que el número.
            var phone = PhoneNumber.Create(profile.PhoneNumber);

            return new CurrentUserResponse(
                profile.Id,
                profile.Email,
                profile.EmailConfirmed,
                profile.PhoneNumber,
                phone.IsSuccess ? phoneNumbers.FormatInternational(phone.Value) : null,
                phone.IsSuccess ? phoneNumbers.Mask(phone.Value) : null,
                profile.PhoneNumberConfirmed,
                profile.HasGoogleLogin,
                profile.DisplayName,
                profile.Culture,
                profile.TimeZoneId,
                [.. profile.Roles.Order(StringComparer.Ordinal)],
                [.. permissions.Order(StringComparer.Ordinal)],
                profile.LastSuccessfulLoginAtUtc,
                profile.Revision);
        });
}
