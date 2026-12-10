using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Mcp.Models;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;

public interface IMcpReader
{
    Task<PagedResult<McpConnectionResponse>> ListAsync(ListMcpConnectionsRequest request, CancellationToken cancellationToken);
    Task<McpConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<McpRemoteConnectionRow?> FindRemoteAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<McpToolResponse>> ListToolsAsync(Guid connectionId, CancellationToken cancellationToken);
    Task<int> CountEnabledToolsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<McpToolInvocationRow>> ListEnabledToolsAsync(int limit, CancellationToken cancellationToken);
    Task<McpToolInvocationRow?> FindInvocationAsync(Guid toolId, CancellationToken cancellationToken);
}
