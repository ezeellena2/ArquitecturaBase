namespace ArquitecturaBase.Application.Interfaces.Integrations.Identity;

/// <summary>Permisos efectivos de un usuario: la suma de los permisos de sus roles.</summary>
public interface IPermissionService
{
    Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Los permisos efectivos de varias cuentas a la vez, para quien relee a muchas juntas (el hub de avisos al editar un rol,
    /// M14). Cada cuenta pedida tiene su entrada, vacía si no tiene permisos o ya no está activa. Por defecto pregunta de a
    /// una; la implementación real lee todas en una sola consulta.
    /// </summary>
    async Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>> GetPermissionsForUsersAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var permissions = new Dictionary<Guid, IReadOnlyCollection<string>>();
        foreach (var userId in userIds.Distinct())
        {
            permissions[userId] = await GetPermissionsAsync(userId, cancellationToken);
        }

        return permissions;
    }

    Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken);
}
