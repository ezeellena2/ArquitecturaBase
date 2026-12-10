using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Readers;

internal sealed class McpReader(ApplicationDbContext database) : IMcpReader
{
    private static readonly Dictionary<string, Expression<Func<ConnectionListRow, object?>>> sortFields = new()
    {
        ["name"] = row => row.Name,
        ["url"] = row => row.Url,
        ["authMode"] = row => row.AuthMode,
        ["isEnabled"] = row => row.IsEnabled,
        ["enabledToolCount"] = row => row.EnabledToolCount,
        ["lastDiscoveredAtUtc"] = row => row.LastDiscoveredAtUtc,
    };

    private static readonly Expression<Func<ConnectionListRow, McpConnectionResponse>> response =
        row => new McpConnectionResponse(row.Id, row.Name, row.Url, row.AuthMode, row.HeaderName, row.IsEnabled,
            row.EnabledToolCount, row.LastDiscoveredAtUtc, row.LastDiscoveryStatus, row.LastDiscoveryErrorCode, row.Revision);

    public Task<PagedResult<McpConnectionResponse>> ListAsync(ListMcpConnectionsRequest request, CancellationToken cancellationToken)
    {
        var query = database.Set<McpConnection>().AsNoTracking();
        query = request.Status switch
        {
            "active" => query.Where(connection => connection.IsEnabled),
            "paused" => query.Where(connection => !connection.IsEnabled),
            _ => query,
        };

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = "%" + request.Search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(connection => EF.Functions.ILike(connection.Name, pattern, "\\")
                || EF.Functions.ILike(connection.Url, pattern, "\\"));
        }

        return Project(query).ApplySort(SortDescriptor.Parse(request.Sort), sortFields, new SortDescriptor("name", Descending: false), row => row.Id)
            .Select(response).ToPagedResultAsync(request, cancellationToken);
    }

    public Task<McpConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Project(database.Set<McpConnection>().AsNoTracking().Where(connection => connection.Id == id))
            .Select(response).SingleOrDefaultAsync(cancellationToken);

    public Task<McpRemoteConnectionRow?> FindRemoteAsync(Guid id, CancellationToken cancellationToken) =>
        database.Set<McpConnection>().AsNoTracking().Where(connection => connection.Id == id)
            .Select(connection => new McpRemoteConnectionRow(connection.Id, connection.Url, connection.AuthMode, connection.HeaderName,
                connection.ProtectedSecret, connection.Revision, connection.IsEnabled, connection.LastDiscoveryStatus))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<McpToolResponse>> ListToolsAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        var tools = await database.Set<McpConnectionTool>().AsNoTracking().Where(tool => tool.ConnectionId == connectionId)
            .OrderBy(tool => tool.Name).ThenBy(tool => tool.Id).ToArrayAsync(cancellationToken);
        return [.. tools.Select(tool => new McpToolResponse(tool.Id, tool.Name, tool.Title, tool.ServerDescription, tool.DisplayCompatibility, tool.State,
            ParseParameters(tool.SchemaJson) ?? [], ParseParameters(tool.ApprovedSchemaJson), tool.RequiredPermissionCode, null,
            tool.AdminDescription, tool.SchemaSha256, tool.Revision))];
    }

    public Task<int> CountEnabledToolsAsync(CancellationToken cancellationToken) =>
        database.Set<McpConnectionTool>().AsNoTracking().CountAsync(tool => tool.State == McpToolState.Enabled, cancellationToken);

    public async Task<IReadOnlyList<McpToolInvocationRow>> ListEnabledToolsAsync(int limit, CancellationToken cancellationToken) =>
        await Invocations(database.Set<McpConnectionTool>().AsNoTracking(), enabledOnly: true)
            .Take(limit).ToArrayAsync(cancellationToken);

    public Task<McpToolInvocationRow?> FindInvocationAsync(Guid toolId, CancellationToken cancellationToken) =>
        Invocations(database.Set<McpConnectionTool>().AsNoTracking().Where(tool => tool.Id == toolId)).SingleOrDefaultAsync(cancellationToken);

    private IQueryable<ConnectionListRow> Project(IQueryable<McpConnection> query) => query.Select(connection => new ConnectionListRow
    {
        Id = connection.Id,
        Name = connection.Name,
        Url = connection.Url,
        AuthMode = connection.AuthMode,
        HeaderName = connection.HeaderName,
        IsEnabled = connection.IsEnabled,
        EnabledToolCount = database.Set<McpConnectionTool>().Count(tool => tool.ConnectionId == connection.Id && tool.State == McpToolState.Enabled),
        LastDiscoveredAtUtc = connection.LastDiscoveredAtUtc,
        LastDiscoveryStatus = connection.LastDiscoveryStatus,
        LastDiscoveryErrorCode = connection.LastDiscoveryErrorCode,
        Revision = connection.Revision,
    });

    private IQueryable<McpToolInvocationRow> Invocations(IQueryable<McpConnectionTool> query, bool enabledOnly = false) =>
        from tool in query
        join connection in database.Set<McpConnection>().AsNoTracking() on tool.ConnectionId equals connection.Id
        where !enabledOnly || (connection.IsEnabled && tool.State == McpToolState.Enabled)
        orderby tool.Id
        select new McpToolInvocationRow(tool.Id, new McpRemoteConnectionRow(connection.Id, connection.Url, connection.AuthMode, connection.HeaderName,
            connection.ProtectedSecret, connection.Revision, connection.IsEnabled, connection.LastDiscoveryStatus), tool.Name, tool.State,
            tool.RequiredPermissionCode, tool.AdminDescription, tool.ApprovedSchemaJson, tool.ApprovedSchemaSha256, tool.Revision);

    private static IReadOnlyList<McpParameter>? ParseParameters(string? json) =>
        json is null ? null : McpToolSchema.Parse(json)?.Parameters;

    private sealed class ConnectionListRow
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = null!;
        public string Url { get; init; } = null!;
        public McpAuthMode AuthMode { get; init; }
        public string? HeaderName { get; init; }
        public bool IsEnabled { get; init; }
        public int EnabledToolCount { get; init; }
        public DateTime? LastDiscoveredAtUtc { get; init; }
        public McpDiscoveryStatus LastDiscoveryStatus { get; init; }
        public string? LastDiscoveryErrorCode { get; init; }
        public long Revision { get; init; }
    }
}
