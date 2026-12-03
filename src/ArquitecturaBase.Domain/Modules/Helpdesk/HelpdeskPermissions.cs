namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskPermissions
{
    /// <summary>Enviar pedidos al soporte, ver los propios y leer los topes del diálogo.</summary>
    public const string Request = "helpdesk.request";

    /// <summary>Además, la lista «De todos», con quién pidió cada uno.</summary>
    public const string ReadAll = "helpdesk.readall";

    /// <summary>Borrar de la app los pedidos cerrados de cualquier persona de la empresa.</summary>
    public const string Delete = "helpdesk.delete";

    public static IReadOnlyCollection<string> All { get; } = [Request, ReadAll, Delete];

    /// <summary>Lo que incluye cada permiso que no sirve sin el de su pantalla (como <c>Permissions.Includes</c>).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
        {
            [ReadAll] = [Request],
            [Delete] = [ReadAll],
        }.AsReadOnly();
}
