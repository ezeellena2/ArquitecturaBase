using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Infrastructure.Identity;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Persistence.Repositories;

/// <summary>
/// Escrituras de roles sobre el contexto compartido de la unidad de trabajo. En el alta y la edición aplica los cambios de
/// rol y de claims (<c>RoleClaims.RemoveRange</c> / <c>AddRange</c>) en lote sin autoguardados por claim (<c>0 SAVEPOINT</c>),
/// dejando que todo baje en el único <c>SaveChangesAsync</c> de <c>UnitOfWork</c>. No abre transacción: exige la del caso de
/// uso.
/// </summary>
internal sealed class RoleRepository(
    RoleManager<ApplicationRole> roleManager,
    ApplicationDbContext dbContext,
    ILiveNoticeOutbox? liveNotices = null) : IRoleRepository
{
    public async Task<Guid> CreateAsync(
        string name,
        string? description,
        IReadOnlyCollection<string> permissions,
        CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        ValidatePermissions(permissions);

        var role = new ApplicationRole(name)
        {
            Description = description,
            ConcurrencyStamp = Guid.NewGuid().ToString(),
        };
        (await roleManager.SetRoleNameAsync(role, name)).EnsureSucceeded("create the role");
        dbContext.Roles.Add(role);

        var distinctPermissions = permissions.Distinct(StringComparer.Ordinal).ToArray();
        if (distinctPermissions.Length > 0)
        {
            dbContext.RoleClaims.AddRange(distinctPermissions.Select(permission => new IdentityRoleClaim<Guid>
            {
                RoleId = role.Id,
                ClaimType = Permissions.ClaimType,
                ClaimValue = permission,
            }));
        }

        return role.Id;
    }

    public async Task UpdateAsync(
        Guid roleId,
        string name,
        string? description,
        IReadOnlyCollection<string> permissions,
        CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        ValidatePermissions(permissions);

        var role = await RequireRoleAsync(roleId, cancellationToken);
        var currentClaims = await dbContext.RoleClaims
            .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType)
            .ToListAsync(cancellationToken);

        var current = currentClaims
            .Where(claim => claim.ClaimValue is not null)
            .Select(claim => claim.ClaimValue!)
            .ToHashSet(StringComparer.Ordinal);
        var desired = permissions.ToHashSet(StringComparer.Ordinal);
        var permissionsChanged = !current.SetEquals(desired);
        var metadataChanged = !string.Equals(role.Name, name, StringComparison.Ordinal)
            || !string.Equals(role.Description, description, StringComparison.Ordinal);

        // Guardar lo mismo no avanza la revisión: daría un conflicto falso a quien tiene el rol abierto.
        if (metadataChanged || permissionsChanged)
        {
            role.AdvanceRevision();
            role.ConcurrencyStamp = Guid.NewGuid().ToString();
        }

        role.Description = description;
        (await roleManager.SetRoleNameAsync(role, name)).EnsureSucceeded("rename the role");

        SetRolePermissions(role.Id, currentClaims, current, desired);

        if (permissionsChanged)
        {
            liveNotices?.NotifyPermissionsChanged();
        }
    }

    public async Task DeleteAsync(Guid roleId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        (await roleManager.DeleteAsync(await RequireRoleAsync(roleId, cancellationToken)))
            .EnsureSucceeded("delete the role");
        liveNotices?.NotifyPermissionsChanged();
    }

    public async Task LockAsync(Guid roleId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"AspNetRoles\" WHERE \"Id\" = {roleId} FOR UPDATE", cancellationToken);
    }

    public async Task LockForAssignmentAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        dbContext.RequireTransaction();

        // FOR KEY SHARE no choca consigo mismo: dos asignaciones de los mismos roles no se esperan.
        string[] normalized = [.. names.Select(name => roleManager.NormalizeKey(name)!).Distinct(StringComparer.Ordinal)];
        if (normalized.Length == 0)
        {
            return;
        }

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"AspNetRoles\" WHERE \"NormalizedName\" = ANY({normalized}) FOR KEY SHARE", cancellationToken);
    }

    private void SetRolePermissions(
        Guid roleId,
        List<IdentityRoleClaim<Guid>> currentClaims,
        HashSet<string> current,
        HashSet<string> desired)
    {
        var removed = currentClaims
            .Where(claim => claim.ClaimValue is null || !desired.Contains(claim.ClaimValue))
            .ToArray();
        if (removed.Length > 0)
        {
            dbContext.RoleClaims.RemoveRange(removed);
        }

        var added = desired
            .Where(permission => !current.Contains(permission))
            .Select(permission => new IdentityRoleClaim<Guid>
            {
                RoleId = roleId,
                ClaimType = Permissions.ClaimType,
                ClaimValue = permission,
            })
            .ToArray();
        if (added.Length > 0)
        {
            dbContext.RoleClaims.AddRange(added);
        }
    }

    private static void ValidatePermissions(IReadOnlyCollection<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        foreach (var permission in permissions)
        {
            ArgumentNullException.ThrowIfNull(permission);
        }
    }

    private async Task<ApplicationRole> RequireRoleAsync(Guid roleId, CancellationToken cancellationToken) =>
        await roleManager.Roles.FirstOrDefaultAsync(role => role.Id == roleId, cancellationToken)
            ?? throw new InvalidOperationException("The role does not exist.");
}
