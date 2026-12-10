using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpToolReviewService(IMcpRepository repository, IUnitOfWork unitOfWork) : IMcpToolReviewService
{
    public Task<Result> RequireReviewAsync(McpToolInvocationRow observed, McpDiscoveredTool? current, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async Task<Result> (token) =>
        {
            await repository.LockAsync(token);
            var connection = await repository.GetConnectionAsync(observed.Connection.Id, token);
            var tool = await repository.GetToolAsync(observed.Connection.Id, observed.Id, token);
            if (connection?.Revision != observed.Connection.Revision || tool?.Revision != observed.Revision ||
                tool.State != McpToolState.Enabled)
            {
                return Result.Success();
            }

            tool.Refresh(current?.Title ?? tool.Title, current?.Description ?? tool.ServerDescription,
                current?.Compatibility ?? McpCompatibility.NonScalarSchema, current?.Schema);
            tool.RequireReview();
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
}
