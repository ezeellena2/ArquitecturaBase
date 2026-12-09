namespace ArquitecturaBase.Application.Models.Roles;

/// <summary>
/// Opción liviana de un rol para los selectores de administración, sin conteo de cuentas ni lista de permisos.
/// </summary>
public sealed record RoleSummaryResponse(
    Guid Id,
    string Name,
    string? Description,
    bool IsSystemRole);
