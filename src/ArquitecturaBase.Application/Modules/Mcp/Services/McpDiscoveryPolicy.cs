using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpDiscoveryPolicy(IMcpClient client, IOptions<McpSettings> options, TimeProvider clock)
{
    public async Task<(Result<IReadOnlyList<McpDiscoveredTool>> Tools, DateTime CheckedAtUtc)> CheckAsync(
        McpRemoteConnectionRow connection, CancellationToken cancellationToken)
    {
        var tools = await DiscoverRemoteAsync(connection, cancellationToken);
        return (tools, clock.GetUtcNow().UtcDateTime);
    }

    private async Task<Result<IReadOnlyList<McpDiscoveredTool>>> DiscoverRemoteAsync(McpRemoteConnectionRow connection,
        CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(options.Value.TimeoutSeconds), clock);
        using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            var session = await client.OpenAsync(connection, timed.Token);
            return session.IsFailure ? session.Error : await session.Value.ListToolsAsync(timed.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return McpErrors.Timeout;
        }
    }
}
