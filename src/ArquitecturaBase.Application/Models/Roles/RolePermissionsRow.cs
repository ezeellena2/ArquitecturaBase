namespace ArquitecturaBase.Application.Models.Roles;

/// <summary>
/// Un rol con sus permisos efectivos guardados, sin contar cuántos usuarios lo tienen: para evaluar delegación de permisos
/// (<c>PermissionDelegationGuard</c>) sin escanear <c>AspNetUsers</c>.
/// </summary>
public sealed record RolePermissionsRow(
    Guid Id,
    string Name,
    IReadOnlyCollection<string> Permissions);
