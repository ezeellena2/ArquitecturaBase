using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public sealed class McpPublishedSettings
{
    public bool UserSummary { get; init; }
    public McpManagementRead[] Management { get; init; } = [];
}

public sealed record McpManagementRead
{
    public const int RowLimit = 10;
    public string Name { get; init; } = "";
    public string Entity { get; init; } = "";
    public string[] Columns { get; init; } = [];
    public string Permission { get; init; } = "";

    internal bool IsValid() =>
        !string.IsNullOrEmpty(Name) && McpToolSchema.Identifier(Name) &&
        Identifier(Entity) && Columns is { Length: > 0 and <= 24 } && Columns.All(Identifier) &&
        Columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Columns.Length && !string.IsNullOrWhiteSpace(Permission);

    private static bool Identifier(string value) => value is { Length: > 0 and <= 128 } &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
