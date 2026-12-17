using System.Text.Json;
using ArquitecturaBase.Application.Modules.Mcp.Models;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;

public interface IMcpPublishedReadService
{
    Task<bool> CanAccessAsync(Guid userId, string resource, CancellationToken cancellationToken);

    Task<IReadOnlyList<McpPublishedToolResponse>> ListAsync(Guid userId, string resource, CancellationToken cancellationToken);

    Task<string?> CallAsync(Guid userId, string resource, string toolName, JsonElement arguments, CancellationToken cancellationToken);
}
