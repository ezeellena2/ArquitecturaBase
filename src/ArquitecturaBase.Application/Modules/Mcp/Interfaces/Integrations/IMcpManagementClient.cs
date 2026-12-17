using ArquitecturaBase.Application.Modules.Mcp.Models;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;

public interface IMcpManagementClient
{
    Task<IMcpManagementSession?> OpenAsync(CancellationToken cancellationToken);
}

public interface IMcpManagementSession : IAsyncDisposable
{
    Task<string?> ReadAsync(McpManagementRead read, CancellationToken cancellationToken);
}
