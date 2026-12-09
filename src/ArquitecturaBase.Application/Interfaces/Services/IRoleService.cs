using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Roles;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

public interface IRoleService
{
    /// <summary>El catálogo completo de roles, con conteo de cuentas y permisos.</summary>
    Task<Result<IReadOnlyCollection<RoleResponse>>> GetRolesAsync(CancellationToken cancellationToken);

    /// <summary>Opciones livianas de roles ordenadas por nombre, para poblar selectores sin conteos ni claims.</summary>
    Task<Result<IReadOnlyCollection<RoleSummaryResponse>>> GetRoleOptionsAsync(CancellationToken cancellationToken);

    /// <summary>El listado paginado, con búsqueda y orden.</summary>
    Task<Result<PagedResult<RoleResponse>>> ListRolesAsync(ListRolesRequest request, CancellationToken cancellationToken);

    Task<Result<RoleResponse>> GetRoleAsync(Guid roleId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyCollection<PermissionGroupResponse>>> GetPermissionsAsync(CancellationToken cancellationToken);

    Task<Result<Guid>> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken);

    Task<Result> UpdateAsync(UpdateRoleRequest request, CancellationToken cancellationToken);

    Task<Result> DeleteAsync(DeleteRoleRequest request, CancellationToken cancellationToken);
}
