using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public sealed record ListMcpConnectionsRequest : PagedRequest
{
    public static IReadOnlyCollection<string> SortableFields { get; } =
        ["name", "url", "authMode", "isEnabled", "enabledToolCount", "lastDiscoveredAtUtc"];

    public string? Status { get; init; }
}

public sealed record SaveMcpConnectionRequest(Guid? Id, string Name, string Url, McpAuthMode AuthMode, string? HeaderName,
    string? Secret, bool IsEnabled, long? ExpectedRevision)
{
    public override string ToString() => "SaveMcpConnectionRequest { [REDACTED] }";
}

public sealed record SaveMcpToolRequest(Guid ConnectionId, Guid ToolId, bool IsEnabled, string? RequiredPermissionCode,
    string? AdminDescription, long ExpectedRevision, string? SchemaSha256);
