using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Roles;
using ArquitecturaBase.Application.Services.Users;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Services.Roles;

/// <summary>
/// Lecturas y cambios de roles, con sus reglas. Es el área de referencia del límite transaccional: cada escritura valida
/// afuera y corre en un solo ExecuteInTransactionAsync. Los permisos no tienen caché que invalidar: cada pedido los lee de
/// la base (N9 y N33, 2026-11-16). Quien pide sólo da o quita los permisos que tiene, y los de User sólo los cambia Admin
/// (<see cref="PermissionDelegationGuard"/>, que sabe quién pide y lee sus permisos de la base adentro del límite). Cada
/// alta, edición o borrado deja su historia en el mismo límite (<see cref="AdministrativeChangeRecorder"/>, N13). Un rol
/// se guarda con lo que incluye cada permiso pedido (<see cref="IPermissionCatalog.Effective"/>). Al editar, conserva
/// las asignaciones que quedaron fuera del catálogo activo.
/// </summary>
internal sealed class RoleService(
    IRoleReader roles,
    IRoleRepository repository,
    IRequestValidator validator,
    IUnitOfWork unitOfWork,
    IPermissionCatalog catalog,
    PermissionDelegationGuard delegation,
    AdministrativeChangeRecorder changes,
    ILogger<RoleService> logger) : IRoleService
{
    public Task<Result<IReadOnlyCollection<RoleResponse>>> GetRolesAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<IReadOnlyCollection<RoleResponse>>>(logger, "GetRoles", async () =>
        {
            var items = await roles.ListAllRolesAsync(cancellationToken);
            IReadOnlyCollection<RoleResponse> response = [.. items.Select(ToResponse)];

            return Result.Success(response);
        });

    public Task<Result<IReadOnlyCollection<RoleSummaryResponse>>> GetRoleOptionsAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<IReadOnlyCollection<RoleSummaryResponse>>>(logger, "GetRoleOptions", async () =>
        {
            var items = await roles.ListRoleSummariesAsync(cancellationToken);
            IReadOnlyCollection<RoleSummaryResponse> response =
                [.. items.Select(role => new RoleSummaryResponse(role.Id, role.Name, role.Description, role.IsSystemRole))];

            return Result.Success(response);
        });

    // Una consulta: valida afuera y no abre límite.
    public Task<Result<PagedResult<RoleResponse>>> ListRolesAsync(
        ListRolesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return OperationLog.RunAsync<Result<PagedResult<RoleResponse>>>(logger, "ListRoles", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError)
            {
                return validationError;
            }

            var page = await roles.ListRolesAsync(request, cancellationToken);
            return new PagedResult<RoleResponse>(
                [.. page.Items.Select(ToResponse)], page.Page, page.PageSize, page.TotalCount);
        });
    }

    // Una consulta: no valida nada ni abre límite.
    public Task<Result<RoleResponse>> GetRoleAsync(Guid roleId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<RoleResponse>>(logger, "GetRole", async () =>
        {
            if (await roles.FindByIdAsync(roleId, cancellationToken) is not { } role)
            {
                return RoleErrors.NotFound;
            }

            return ToResponse(role);
        });

    public Task<Result<IReadOnlyCollection<PermissionGroupResponse>>> GetPermissionsAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<IReadOnlyCollection<PermissionGroupResponse>>>(logger, "GetPermissions", () =>
        {
            // El catálogo compone el núcleo y los módulos: áreas y permisos quedan en el orden en que se declaran, con los textos
            // de Permissions.resx en el idioma del pedido.
            IReadOnlyCollection<PermissionGroupResponse> groups =
            [
                .. catalog.All
                    .GroupBy(AreaOf, StringComparer.Ordinal)
                    .Select(group => new PermissionGroupResponse(
                        group.Key,
                        catalog.Area(group.Key),
                        [.. group.Select(permission => new PermissionItem(
                            permission,
                            catalog.Name(permission),
                            catalog.Description(permission),
                            catalog.Includes(permission)))])),
            ];

            return Task.FromResult(Result.Success(groups));
        });

    public Task<Result<Guid>> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return OperationLog.RunAsync<Result<Guid>>(logger, "CreateRole", async () =>
        {
            // Afuera: un pedido inválido no abre transacción.
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError)
            {
                return validationError;
            }

            return await unitOfWork.ExecuteInTransactionAsync(
                ct => CreateCoreAsync(request, ct), CommitPolicy.OnSuccess, cancellationToken);
        });
    }

    public Task<Result> UpdateAsync(UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return OperationLog.RunAsync<Result>(logger, "UpdateRole", async () =>
        {
            // 1. Afuera: validar el pedido. Un pedido inválido no abre transacción ni toma locks.
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError)
            {
                return validationError;
            }

            // 2. Un solo límite, con la política escrita: un error de negocio no deja nada. Lo confirmado vale desde el
            //    pedido siguiente, que lee los permisos de la base.
            return await unitOfWork.ExecuteInTransactionAsync(
                ct => UpdateCoreAsync(request, ct), CommitPolicy.OnSuccess, cancellationToken);
        });
    }

    public Task<Result> DeleteAsync(DeleteRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return OperationLog.RunAsync<Result>(logger, "DeleteRole", () =>
            unitOfWork.ExecuteInTransactionAsync(
                ct => DeleteCoreAsync(request, ct), CommitPolicy.OnSuccess, cancellationToken));
    }

    // Adentro va todo lo que lee para decidir y todo lo que escribe, sin logs de éxito ni efectos que dependan del commit.
    private async Task<Result<Guid>> CreateCoreAsync(CreateRoleRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name!.Trim();
        if (await roles.ExistsByNameAsync(name, excludedRoleId: null, cancellationToken))
        {
            return RoleErrors.AlreadyExists;
        }

        // Lo pedido más lo que incluye: «Administrar usuarios» se guarda con «Ver usuarios».
        IReadOnlyCollection<string> permissions =
            [.. catalog.Effective(request.Permissions ?? []).Order(StringComparer.Ordinal)];
        var delegated = await delegation.EnsureCanChangePermissionsAsync(permissions, cancellationToken);
        if (delegated.IsFailure)
        {
            return delegated.Error;
        }

        // RoleManager autoguarda el rol y cada claim: dentro de la transacción, o se guarda todo o no se guarda nada.
        var roleId = await repository.CreateAsync(name, request.Description, permissions, cancellationToken);
        changes.RoleCreated(roleId, name, request.Description, permissions);
        return roleId;
    }

    private async Task<Result> UpdateCoreAsync(UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        // La fila primero y la lectura después: dos ediciones del mismo rol pasan de a una, y la segunda ve la revisión
        // que dejó la primera (N2).
        await repository.LockAsync(request.RoleId, cancellationToken);
        var role = await roles.FindByIdAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return RoleErrors.NotFound;
        }

        if (role.Revision != request.ExpectedRevision)
        {
            return RoleErrors.RevisionConflict;
        }

        var name = request.Name!.Trim();
        IReadOnlyCollection<string> permissions =
            [.. catalog.Effective(request.Permissions ?? []).Order(StringComparer.Ordinal)];

        // Lo que el rol permitía, con lo incluido y sólo del catálogo (B3): el pedido no puede traer el permiso de un
        // módulo quitado, que Admin todavía guarda, y un rol guardado sin lo que incluye ya lo permitía.
        var allowed = catalog.Effective(role.Permissions);

        // Admin y User no se renombran; Admin conserva siempre todos sus permisos.
        if (role.IsSystemRole && !string.Equals(role.Name, name, StringComparison.Ordinal))
        {
            return RoleErrors.SystemRoleCannotChange;
        }

        if (string.Equals(role.Name, SystemRoles.Admin, StringComparison.Ordinal)
            && !permissions.SequenceEqual(allowed.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            return RoleErrors.SystemRoleCannotChange;
        }

        // Lo que se da o se quita es la diferencia entre lo que permitía y lo que permite: un claim de un módulo quitado
        // no cuenta como cambio, y lo incluido que el rol no guardaba tampoco.
        string[] changed =
        [
            .. permissions.Except(allowed, StringComparer.Ordinal)
                .Concat(allowed.Except(permissions, StringComparer.Ordinal)),
        ];

        // User lo recibe toda cuenta nueva: darle un permiso es dárselo a cualquiera que se registre.
        if (changed.Length > 0
            && string.Equals(role.Name, SystemRoles.User, StringComparison.Ordinal)
            && !await delegation.IsAdminAsync(cancellationToken))
        {
            return RoleErrors.UserRoleAdminOnly;
        }

        var delegated = await delegation.EnsureCanChangePermissionsAsync(changed, cancellationToken);
        if (delegated.IsFailure)
        {
            return delegated;
        }

        if (await roles.ExistsByNameAsync(name, role.Id, cancellationToken))
        {
            return RoleErrors.AlreadyExists;
        }

        // Una fuente apagada deja sus permisos inactivos. Conservá sólo las asignaciones que ya estaban guardadas.
        string[] permissionsToSave =
        [
            .. permissions
                .Concat(role.Permissions.Where(permission => permission is not null && !catalog.Contains(permission)))
                .Order(StringComparer.Ordinal),
        ];

        await repository.UpdateAsync(role.Id, name, request.Description, permissionsToSave, cancellationToken);
        changes.RoleUpdated(role, name, request.Description, permissionsToSave);
        return Result.Success();
    }

    private async Task<Result> DeleteCoreAsync(DeleteRoleRequest request, CancellationToken cancellationToken)
    {
        // FOR UPDATE antes de contar: una asignación del rol en curso (que lo bloquea para asignarlo) termina antes y se
        // cuenta, o espera al borrado y no lo encuentra. Sin el lock, la cascada borraba la asignación en silencio (N2).
        await repository.LockAsync(request.RoleId, cancellationToken);
        var role = await roles.FindByIdAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return RoleErrors.NotFound;
        }

        if (role.IsSystemRole)
        {
            return RoleErrors.SystemRoleCannotChange;
        }

        if (role.UserCount > 0)
        {
            return RoleErrors.HasUsers(role.UserCount);
        }

        // El borrado es físico y se lleva los permisos: la historia guarda los que tenía.
        await repository.DeleteAsync(role.Id, cancellationToken);
        changes.RoleDeleted(role);
        return Result.Success();
    }

    // El detalle y cada ítem del catálogo y del listado tienen la misma forma.
    private static RoleResponse ToResponse(RoleRow role) =>
        new(role.Id, role.Name, role.Description, role.IsSystemRole, role.UserCount, role.Permissions, role.Revision);

    private static string AreaOf(string permission) => permission[..permission.IndexOf('.', StringComparison.Ordinal)];
}
