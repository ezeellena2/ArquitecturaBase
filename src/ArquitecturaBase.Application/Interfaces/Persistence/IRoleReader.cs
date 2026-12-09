using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Roles;

namespace ArquitecturaBase.Application.Interfaces.Persistence;

/// <summary>Consultas de roles usadas por la administración y la validación de nombres.</summary>
public interface IRoleReader
{
    Task<RoleRow?> FindByNameAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyCollection<string>> ListRoleNamesAsync(CancellationToken cancellationToken);

    /// <summary>Resúmenes livianos ordenados por nombre para selectores, sin conteo de cuentas ni permisos.</summary>
    Task<IReadOnlyCollection<RoleSummaryRow>> ListRoleSummariesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Los permisos de los roles pedidos por nombre normalizado, en una sola consulta y sin contar usuarios.
    /// </summary>
    Task<IReadOnlyCollection<RolePermissionsRow>> ListPermissionsByRoleNamesAsync(
        IReadOnlyCollection<string> roleNames,
        CancellationToken cancellationToken);

    /// <summary>El catálogo completo, ordenado por nombre, con conteo de cuentas y permisos.</summary>
    Task<IReadOnlyCollection<RoleRow>> ListAllRolesAsync(CancellationToken cancellationToken);

    /// <summary>Una página del listado, con la búsqueda y el orden del pedido.</summary>
    Task<PagedResult<RoleRow>> ListRolesAsync(ListRolesRequest request, CancellationToken cancellationToken);

    Task<RoleRow?> FindByIdAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>
    /// Los roles de una cuenta, con sus permisos y sin contar usuarios, en una sola consulta (y opcionalmente incluyendo el
    /// rol base <c>User</c> en la misma sentencia para resolver permisos efectivos del actor sin una segunda lectura). La
    /// regla de no dar lo que no se tiene (N1) compara por id lo que una cuenta tenía con lo que le quedó: un rol renombrado
    /// entre dos lecturas no cambia de permisos.
    /// </summary>
    Task<IReadOnlyCollection<RolePermissionsRow>> ListRolesForUserAsync(
        Guid userId,
        CancellationToken cancellationToken,
        bool includeDefaultUserRole = false);

    Task<bool> ExistsByNameAsync(string name, Guid? excludedRoleId, CancellationToken cancellationToken);
}
