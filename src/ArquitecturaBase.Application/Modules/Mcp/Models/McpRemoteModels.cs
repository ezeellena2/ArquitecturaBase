using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public sealed record McpRemoteConnectionRow(Guid Id, string Url, McpAuthMode AuthMode, string? HeaderName,
    string? ProtectedSecret, long Revision, bool IsEnabled, McpDiscoveryStatus DiscoveryStatus)
{
    public override string ToString() => "McpRemoteConnectionRow { [REDACTED] }";
}

public sealed record McpDiscoveredTool(string Name, string? Title, string? Description, McpCompatibility Compatibility, McpToolSchema? Schema);

public sealed record McpToolInvocationRow(Guid Id, McpRemoteConnectionRow Connection, string Name,
    McpToolState State, string? RequiredPermissionCode, string? AdminDescription, string? ApprovedSchemaJson,
    string? ApprovedSchemaSha256, long Revision);
