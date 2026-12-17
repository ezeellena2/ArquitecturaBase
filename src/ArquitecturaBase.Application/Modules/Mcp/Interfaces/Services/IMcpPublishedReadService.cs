using System.Text.Json;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;

public interface IMcpPublishedReadService
{
    Task<bool> CanAccessAsync(Guid userId, string resource, CancellationToken cancellationToken);

    Task<JsonElement?> ListAsync(Guid userId, string resource, CancellationToken cancellationToken);

    Task<JsonElement?> CallAsync(Guid userId, string resource, string toolName, JsonElement arguments, CancellationToken cancellationToken);
}
