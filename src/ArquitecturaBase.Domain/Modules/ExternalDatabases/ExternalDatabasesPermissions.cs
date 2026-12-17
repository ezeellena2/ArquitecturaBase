namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public static class ExternalDatabasesPermissions
{
    public const string Read = "externaldatabases.read";
    public const string Manage = "externaldatabases.manage";

    public static IReadOnlyCollection<string> All { get; } = [Read, Manage];

    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [Manage] = [Read] }.AsReadOnly();
}
