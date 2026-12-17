namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public sealed class McpPublishedSettings
{
    public bool UserSummary { get; init; }
    public bool Management { get; init; }

    public static bool IsManagementRead(string? name) => name is "describe_entities" or "read_records" or "aggregate_records";
}
