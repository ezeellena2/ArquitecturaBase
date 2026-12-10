using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Api.Modules.Mcp.Contracts;

public sealed record ListMcpConnectionsQuery
{
    public int Page { get; init; } = PagedRequest.DefaultPage;
    public int? PageSize { get; init; }
    public string? Sort { get; init; }
    public string? Search { get; init; }
    public string? Status { get; init; }

    internal ListMcpConnectionsRequest ToRequest(int defaultPageSize) => new()
    {
        Page = Page,
        PageSize = PageSize ?? defaultPageSize,
        Sort = Sort,
        Search = Search,
        Status = Status,
    };
}

public sealed record SaveMcpConnectionHttpRequest(string Name, string Url, McpAuthMode AuthMode, string? HeaderName,
    string? Secret, bool IsEnabled = true, long? ExpectedRevision = null)
{
    internal SaveMcpConnectionRequest ToRequest(Guid? id) => new(id, Name, Url, AuthMode, HeaderName, Secret, IsEnabled, ExpectedRevision);

    public override string ToString() => "SaveMcpConnectionHttpRequest { [REDACTED] }";
}

public sealed record SaveMcpToolHttpRequest(bool IsEnabled, string? RequiredPermissionCode, string? AdminDescription,
    long ExpectedRevision, string? SchemaSha256)
{
    internal SaveMcpToolRequest ToRequest(Guid connectionId, Guid toolId) =>
        new(connectionId, toolId, IsEnabled, RequiredPermissionCode, AdminDescription, ExpectedRevision, SchemaSha256);

    public override string ToString() => "SaveMcpToolHttpRequest { [REDACTED] }";
}
