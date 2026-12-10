using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public record McpConnectionResponse(Guid Id, string Name, string Url, McpAuthMode AuthMode, string? HeaderName, bool IsEnabled,
    int EnabledToolCount, DateTime? LastDiscoveredAtUtc, McpDiscoveryStatus LastDiscoveryStatus, string? LastDiscoveryErrorCode, long Revision);

public sealed record McpConnectionDetailResponse(Guid Id, string Name, string Url, McpAuthMode AuthMode, string? HeaderName, bool IsEnabled,
    int EnabledToolCount, DateTime? LastDiscoveredAtUtc, McpDiscoveryStatus LastDiscoveryStatus, string? LastDiscoveryErrorCode, long Revision,
    IReadOnlyList<McpToolResponse> Tools, int ToolLimit, int TotalEnabledToolCount, int TimeoutSeconds)
    : McpConnectionResponse(Id, Name, Url, AuthMode, HeaderName, IsEnabled, EnabledToolCount, LastDiscoveredAtUtc, LastDiscoveryStatus, LastDiscoveryErrorCode, Revision);

public sealed record McpConnectionsResponse(PagedResult<McpConnectionResponse> Connections, int EnabledToolCount, int ToolLimit);

public sealed record McpToolResponse(Guid Id, string Name, string? Title, string? ServerDescription, McpCompatibility Compatibility,
    McpToolState State, IReadOnlyList<McpParameter> Parameters, IReadOnlyList<McpParameter>? ApprovedParameters,
    string? RequiredPermissionCode, string? RequiredPermissionName, string? AdminDescription, string? SchemaSha256, long Revision);

public sealed record McpPermissionResponse(string Code, string Name, string Area);
