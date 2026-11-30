namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskPermissions
{
    /// <summary>Enviar pedidos al soporte, ver los propios y leer los topes del diálogo.</summary>
    public const string Request = "helpdesk.request";

    /// <summary>Además, la lista «De todos», con quién pidió cada uno.</summary>
    public const string ReadAll = "helpdesk.readall";

    public static IReadOnlyCollection<string> All { get; } = [Request, ReadAll];

    /// <summary>Lo que incluye cada permiso que no sirve sin el de su pantalla (como <c>Permissions.Includes</c>).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [ReadAll] = [Request] }.AsReadOnly();
}
