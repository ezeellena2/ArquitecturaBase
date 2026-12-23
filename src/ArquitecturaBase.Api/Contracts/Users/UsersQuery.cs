namespace ArquitecturaBase.Api.Contracts.Users;

/// <summary>
/// El listado de usuarios: página, orden, búsqueda y filtros. <see cref="Role"/> se repite, uno por rol que se quiera ver
/// (<c>role=Admin&amp;role=User</c>), y trae a quien tiene alguno.
/// </summary>
public sealed record UsersQuery
{
    public int? Page { get; init; }

    public int? PageSize { get; init; }

    public string? Sort { get; init; }

    public string? Search { get; init; }

    public bool? IsActive { get; init; }

    public IReadOnlyList<string?>? Role { get; init; }

    public int? CreatedWithinDays { get; init; }

    // Se busca por correo, nombre o número: no va a los logs.
    public override string ToString() =>
        $"UsersQuery {{ Page = {Page}, PageSize = {PageSize}, Sort = {Sort}, IsActive = {IsActive}, Role = {string.Join(", ", Role ?? [])}, CreatedWithinDays = {CreatedWithinDays}, Search = [REDACTED] }}";
}
