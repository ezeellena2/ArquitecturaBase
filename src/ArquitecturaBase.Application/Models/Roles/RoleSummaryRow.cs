namespace ArquitecturaBase.Application.Models.Roles;

/// <summary>
/// Resumen liviano de un rol para poblar selectores (<c>RolesField</c>), sin subconsulta de <c>UserCount</c> ni carga de claims.
/// </summary>
public sealed record RoleSummaryRow(
    Guid Id,
    string Name,
    string? Description,
    bool IsSystemRole);
