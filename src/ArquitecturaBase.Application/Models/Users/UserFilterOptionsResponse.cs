namespace ArquitecturaBase.Application.Models.Users;

/// <summary>
/// Opciones disponibles para los filtros del listado de usuarios (FO1-A, EC-D5): nombres de roles ordenados y tramos de días
/// de alta, sin conteos por opción sobre <c>AspNetUsers</c>.
/// </summary>
public sealed record UserFilterOptionsResponse(
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<int> CreatedWithin);
