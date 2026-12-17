using System.Text.Json;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;

public interface IMcpManagementClient
{
    Task<IMcpManagementSession?> OpenAsync(CancellationToken cancellationToken);
}

public interface IMcpManagementSession : IAsyncDisposable
{
    Task<JsonElement?> ListAsync(CancellationToken cancellationToken);
    Task<JsonElement?> CallAsync(string name, JsonElement arguments, CancellationToken cancellationToken);
}
