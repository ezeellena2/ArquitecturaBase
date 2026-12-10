using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Repositories;

internal sealed class McpRepository(ApplicationDbContext database) : IMcpRepository
{
    private const string CatalogLock = "mcp:catalog";

    public Task LockAsync(CancellationToken cancellationToken) =>
        database.AcquireAdvisoryLocksAsync([CatalogLock], cancellationToken);

    public Task<McpConnection?> GetConnectionAsync(Guid id, CancellationToken cancellationToken) =>
        database.Set<McpConnection>().SingleOrDefaultAsync(connection => connection.Id == id, cancellationToken);

    public async Task<IReadOnlyList<McpConnectionTool>> ListToolsAsync(Guid connectionId, CancellationToken cancellationToken) =>
        await database.Set<McpConnectionTool>().Where(tool => tool.ConnectionId == connectionId).ToArrayAsync(cancellationToken);

    public Task<McpConnectionTool?> GetToolAsync(Guid connectionId, Guid id, CancellationToken cancellationToken) =>
        database.Set<McpConnectionTool>().SingleOrDefaultAsync(tool => tool.ConnectionId == connectionId && tool.Id == id, cancellationToken);

    public Task<int> CountEnabledToolsAsync(CancellationToken cancellationToken) =>
        database.Set<McpConnectionTool>().CountAsync(tool => tool.State == McpToolState.Enabled, cancellationToken);

    public void Add(McpConnection connection) => database.Set<McpConnection>().Add(connection);
    public void Add(McpConnectionTool tool) => database.Set<McpConnectionTool>().Add(tool);
    public void Remove(McpConnection connection) => database.Set<McpConnection>().Remove(connection);
    public void Remove(McpConnectionTool tool) => database.Set<McpConnectionTool>().Remove(tool);
}
