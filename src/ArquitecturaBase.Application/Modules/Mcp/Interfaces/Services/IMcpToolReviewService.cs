using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;

public interface IMcpToolReviewService
{
    Task<Result> RequireReviewAsync(McpToolInvocationRow observed, McpDiscoveredTool? current, CancellationToken cancellationToken);
}
