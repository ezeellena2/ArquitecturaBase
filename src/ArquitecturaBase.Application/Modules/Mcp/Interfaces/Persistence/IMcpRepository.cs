using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;

public interface IMcpRepository
{
    Task LockAsync(CancellationToken cancellationToken);
    Task<McpConnection?> GetConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<McpConnectionTool>> ListToolsAsync(Guid connectionId, CancellationToken cancellationToken);
    Task<McpConnectionTool?> GetToolAsync(Guid connectionId, Guid id, CancellationToken cancellationToken);
    Task<int> CountEnabledToolsAsync(CancellationToken cancellationToken);
    void Add(McpConnection connection);
    void Add(McpConnectionTool tool);
    void Remove(McpConnection connection);
    void Remove(McpConnectionTool tool);
}
