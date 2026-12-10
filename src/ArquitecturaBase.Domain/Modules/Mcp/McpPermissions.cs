namespace ArquitecturaBase.Domain.Modules.Mcp;

public static class McpPermissions
{
    public const string Read = "mcp.read";
    public const string Manage = "mcp.manage";

    public static IReadOnlyCollection<string> All { get; } = [Read, Manage];

    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [Manage] = [Read] }.AsReadOnly();
}
