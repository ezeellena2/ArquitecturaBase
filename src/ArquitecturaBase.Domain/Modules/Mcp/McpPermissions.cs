namespace ArquitecturaBase.Domain.Modules.Mcp;

public static class McpPermissions
{
    public const string Read = "mcp.read";
    public const string Manage = "mcp.manage";
    public const string Query = "mcp.query";

    public static IReadOnlyCollection<string> All { get; } = [Read, Manage, Query];

    public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal) { [Manage] = [Read] }.AsReadOnly();
}
