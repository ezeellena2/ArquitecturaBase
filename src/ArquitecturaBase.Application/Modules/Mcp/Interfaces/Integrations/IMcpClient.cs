using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;

public interface IMcpClient
{
    Task<Result<IMcpSession>> OpenAsync(McpRemoteConnectionRow connection, CancellationToken cancellationToken);
}

public interface IMcpSession
{
    Task<Result<IReadOnlyList<McpDiscoveredTool>>> ListToolsAsync(CancellationToken cancellationToken);
    Task<Result<string>> ReadToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken);
}
