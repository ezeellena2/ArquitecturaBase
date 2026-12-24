using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Roles;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Infrastructure.Identity;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Persistence.Readers;

/// <summary>
/// El lector de referencia: el catálogo (todo, para los selectores), el detalle y la página del listado comparten una
/// sola proyección (<see cref="Project"/>) y un solo armado de la fila (<see cref="ToRow"/>).
/// </summary>
internal sealed class RoleReader(ApplicationDbContext dbContext, RoleManager<ApplicationRole> roleManager,
    IPermissionCatalog permissionCatalog) : IRoleReader
{
    public async Task<RoleRow?> FindByNameAsync(string name, CancellationToken cancellationToken)
    {
        var normalized = roleManager.NormalizeKey(name.Trim());
        var data = await Project(dbContext.Roles.AsNoTracking().Where(role => role.NormalizedName == normalized))
            .FirstOrDefaultAsync(cancellationToken);
        return data is null ? null : ToRow(data);
    }

    // Lista blanca: los mismos nombres que ListRolesRequest.SortableFields, el id de cada columna de la tabla (OT1-C).
    // UserCount y PermissionCount se proyectan antes de ordenar para que PostgreSQL no evalúe dos veces la subconsulta
    // correlacionada cuando se ordena por conteo.
    private static readonly Dictionary<string, Expression<Func<RoleListProjection, object?>>> SortMap = new()
    {
        ["name"] = role => role.Name,
        ["description"] = role => role.Description,
        ["userCount"] = role => role.UserCount,
        // La cantidad de permisos del rol, como la muestra la tabla.
        ["permissions"] = role => role.PermissionCount,
        ["createdAtUtc"] = role => role.CreatedAtUtc,
    };

    private static readonly SortDescriptor DefaultSort = new("name", Descending: false);

    public async Task<IReadOnlyCollection<string>> ListRoleNamesAsync(CancellationToken cancellationToken) =>
        await dbContext.Roles
            .AsNoTracking()
            .Select(role => role.Name!)
            .OrderBy(name => name)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyCollection<RoleSummaryRow>> ListRoleSummariesAsync(CancellationToken cancellationToken)
    {
        var rows = await dbContext.Roles
            .AsNoTracking()
            .OrderBy(role => role.Name)
            .Select(role => new { role.Id, Name = role.Name!, role.Description })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(role => new RoleSummaryRow(
                role.Id,
                role.Name,
                role.Description,
                SystemRoles.All.Contains(role.Name, StringComparer.Ordinal))),
        ];
    }

    public async Task<IReadOnlyCollection<RolePermissionsRow>> ListPermissionsByRoleNamesAsync(
        IReadOnlyCollection<string> roleNames,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        string[] normalized =
        [
            .. roleNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => roleManager.NormalizeKey(name.Trim())!)
                .Distinct(StringComparer.Ordinal),
        ];

        if (normalized.Length == 0)
        {
            return [];
        }

        var rows = await dbContext.Roles
            .AsNoTracking()
            .Where(role => role.NormalizedName != null && normalized.Contains(role.NormalizedName))
            .OrderBy(role => role.Name)
            .Select(role => new
            {
                role.Id,
                Name = role.Name!,
                Permissions = dbContext.RoleClaims
                    .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType)
                    .Select(claim => claim.ClaimValue!)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new RolePermissionsRow(
                row.Id,
                row.Name,
                [.. row.Permissions.Order(StringComparer.Ordinal)])),
        ];
    }

    public async Task<IReadOnlyCollection<RoleRow>> ListAllRolesAsync(CancellationToken cancellationToken) =>
        await LoadRolesAsync(roleId: null, cancellationToken);

    public async Task<PagedResult<RoleRow>> ListRolesAsync(ListRolesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var page = await ListQuery(request).ToPagedResultAsync(request, cancellationToken);

        return new PagedResult<RoleRow>([.. page.Items.Select(ToRow)], page.Page, page.PageSize, page.TotalCount);
    }

    // La búsqueda, el orden y la proyección del listado, sin ejecutarlos.
    private IQueryable<RoleData> ListQuery(ListRolesRequest request)
    {
        var query = dbContext.Roles.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // "%" y "_" del texto buscado son literales, no comodines. Los "!= null" no son adorno: Name y Description
            // son string?, y un rol sin descripción tiene que seguir apareciendo si el nombre coincide.
            var pattern = LikePatterns.Contains(request.Search.Trim());

            query = query.Where(role =>
                (role.Name != null && EF.Functions.ILike(role.Name, pattern, LikePatterns.EscapeCharacter))
                || (role.Description != null && EF.Functions.ILike(role.Description, pattern, LikePatterns.EscapeCharacter)));
        }

        var sort = SortDescriptor.Parse(request.Sort);
        var sortsByPermissions = sort is not null && string.Equals(sort.Field, "permissions", StringComparison.OrdinalIgnoreCase);

        // El conteo de usuarios se proyecta una sola vez sobre una subconsulta (Distinct sobre la PK Id mantiene las filas
        // exactas y evita que EF Core vuelva a inyectar la subconsulta correlacionada en el ORDER BY).
        //
        // El listado muestra y ordena por los permisos que existen: el de un módulo apagado queda guardado en el rol, para
        // cuando vuelva, pero ni el editor lo muestra ni permite nada (AB-397). El detalle los trae todos.
        var codes = permissionCatalog.All.ToArray();
        var projected = query
            .Select(role => new RoleListProjection
            {
                Id = role.Id,
                Name = role.Name!,
                Description = role.Description,
                CreatedAtUtc = role.CreatedAtUtc,
                Revision = role.Revision,
                UserCount = dbContext.Users.Count(user =>
                    dbContext.UserRoles.Any(userRole => userRole.RoleId == role.Id && userRole.UserId == user.Id)),
                PermissionCount = sortsByPermissions
                    ? dbContext.RoleClaims.Count(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType
                        && codes.Contains(claim.ClaimValue))
                    : 0,
            })
            .Distinct();

        return projected
            .ApplySort(sort, SortMap, DefaultSort, role => role.Id)
            .Select(role => new RoleData(
                role.Id,
                role.Name,
                role.Description,
                role.UserCount,
                dbContext.RoleClaims
                    .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType && codes.Contains(claim.ClaimValue))
                    .Select(claim => claim.ClaimValue!)
                    .ToList(),
                role.Revision));
    }

    public async Task<RoleRow?> FindByIdAsync(Guid roleId, CancellationToken cancellationToken) =>
        (await LoadRolesAsync(roleId, cancellationToken)).FirstOrDefault();

    // Una sola sentencia, sin contar usuarios: los roles de la cuenta (y opcionalmente User) con sus permisos salen juntos.
    public async Task<IReadOnlyCollection<RolePermissionsRow>> ListRolesForUserAsync(
        Guid userId,
        CancellationToken cancellationToken,
        bool includeDefaultUserRole = false)
    {
        var normalizedUser = includeDefaultUserRole ? roleManager.NormalizeKey(SystemRoles.User) : null;
        var rows = await dbContext.Roles
            .AsNoTracking()
            .Where(role => (includeDefaultUserRole && role.NormalizedName == normalizedUser)
                || dbContext.UserRoles.Any(userRole => userRole.UserId == userId && userRole.RoleId == role.Id))
            .OrderBy(role => role.Name)
            .Select(role => new
            {
                role.Id,
                Name = role.Name!,
                Permissions = dbContext.RoleClaims
                    .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType)
                    .Select(claim => claim.ClaimValue!)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new RolePermissionsRow(
            row.Id,
            row.Name,
            [.. row.Permissions.Order(StringComparer.Ordinal)]))];
    }

    public Task<bool> ExistsByNameAsync(string name, Guid? excludedRoleId, CancellationToken cancellationToken)
    {
        var normalized = roleManager.NormalizeKey(name);

        return dbContext.Roles.AnyAsync(
            role => role.NormalizedName == normalized && (excludedRoleId == null || role.Id != excludedRoleId),
            cancellationToken);
    }

    // El catálogo, ordenado por nombre, o solo el rol pedido.
    private async Task<List<RoleRow>> LoadRolesAsync(Guid? roleId, CancellationToken cancellationToken)
    {
        var query = dbContext.Roles.AsNoTracking();

        if (roleId is { } id)
        {
            query = query.Where(role => role.Id == id);
        }

        var rows = await Project(query.OrderBy(role => role.Name)).ToListAsync(cancellationToken);

        return [.. rows.Select(ToRow)];
    }

    /// <summary>
    /// La misma forma para el catálogo, el detalle y el listado. UserCount cuenta sobre dbContext.Users, que arrastra el
    /// filtro global: un usuario borrado no mantiene vivo a un rol. Es de instancia porque la expresión usa dbContext.
    /// </summary>
    private IQueryable<RoleData> Project(IQueryable<ApplicationRole> roles) =>
        roles.Select(role => new RoleData(
            role.Id,
            role.Name!,
            role.Description,
            dbContext.Users.Count(user =>
                dbContext.UserRoles.Any(userRole => userRole.RoleId == role.Id && userRole.UserId == user.Id)),
            dbContext.RoleClaims
                .Where(claim => claim.RoleId == role.Id && claim.ClaimType == Permissions.ClaimType)
                .Select(claim => claim.ClaimValue!)
                .ToList(),
            role.Revision));

    // En memoria: si es de sistema y el orden ordinal de los permisos, que Postgres no garantiza.
    private static RoleRow ToRow(RoleData role) =>
        new(
            role.Id,
            role.Name,
            role.Description,
            SystemRoles.All.Contains(role.Name, StringComparer.Ordinal),
            role.UserCount,
            [.. role.Permissions.Order(StringComparer.Ordinal)],
            role.Revision);

    private sealed record RoleData(
        Guid Id, string Name, string? Description, int UserCount, List<string> Permissions, long Revision);

    private sealed class RoleListProjection
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? Description { get; init; }

        public DateTime CreatedAtUtc { get; init; }

        public long Revision { get; init; }

        public int UserCount { get; init; }

        public int PermissionCount { get; init; }
    }
}
