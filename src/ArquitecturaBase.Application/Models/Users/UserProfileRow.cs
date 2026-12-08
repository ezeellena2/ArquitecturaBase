namespace ArquitecturaBase.Application.Models.Users;

/// <summary>
/// Proyección unificada del perfil de la sesión (<c>GET /api/me</c>, EC-1): cuenta, roles ordenados, vínculo con Google y
/// último ingreso exitoso leídos en una sola consulta SQL.
/// </summary>
public sealed record UserProfileRow(
    Guid Id,
    string? Email,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    bool HasGoogleLogin,
    string? DisplayName,
    string Culture,
    string TimeZoneId,
    IReadOnlyCollection<string> Roles,
    DateTime? LastSuccessfulLoginAtUtc,
    long Revision);
