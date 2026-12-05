using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Quién puede ver todos los pedidos de la empresa y quién puede abrir un pedido concreto (detalle, capturas y adhesión):
/// quien lo pidió, quien lo sigue, quien tiene <c>helpdesk.readall</c> o, si el pedido está abierto, cualquiera con
/// <c>helpdesk.request</c>.
/// </summary>
internal sealed class HelpdeskAccessPolicy(IPermissionService permissions)
{
    public Task<bool> CanReadAllAsync(Guid userId, CancellationToken cancellationToken) =>
        permissions.HasPermissionAsync(userId, HelpdeskPermissions.ReadAll, cancellationToken);

    public Task<bool> CanSeeAsync(Guid userId, HelpdeskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CanSeeAsync(userId, request.RequesterUserId, request.IsFollowedBy(userId), request.IsOpen, cancellationToken);
    }

    public async Task<bool> CanSeeAsync(
        Guid userId,
        Guid? requesterUserId,
        bool isFollowing,
        bool isOpen,
        CancellationToken cancellationToken) =>
        requesterUserId == userId
        || isFollowing
        || await permissions.HasPermissionAsync(userId, HelpdeskPermissions.ReadAll, cancellationToken)
        || (isOpen && await permissions.HasPermissionAsync(userId, HelpdeskPermissions.Request, cancellationToken));
}
