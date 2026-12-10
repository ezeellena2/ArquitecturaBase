using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;

public interface IMcpConnectionService
{
    Task<Result<McpConnectionsResponse>> ListAsync(ListMcpConnectionsRequest request, CancellationToken cancellationToken);
    Task<Result<McpConnectionDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<McpConnectionDetailResponse>> SaveAsync(SaveMcpConnectionRequest request, CancellationToken cancellationToken);
    Task<Result<McpConnectionDetailResponse>> DiscoverAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<McpConnectionDetailResponse>> SaveToolAsync(SaveMcpToolRequest request, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
    IReadOnlyList<McpPermissionResponse> ListPermissions();
}
