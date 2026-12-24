using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpConnectionService(IMcpReader reader, IMcpRepository repository, McpDiscoveryPolicy discovery,
    IMcpSecretProtector secrets, IPermissionCatalog permissions, IUnitOfWork unitOfWork, IRequestValidator validator,
    IOptions<McpSettings> options) : IMcpConnectionService
{
    public async Task<Result<McpConnectionsResponse>> ListAsync(ListMcpConnectionsRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var page = await reader.ListAsync(request, cancellationToken);
        var count = await reader.CountEnabledToolsAsync(cancellationToken);
        return new McpConnectionsResponse(page, count, options.Value.MaxEnabledTools);
    }

    public async Task<Result<McpConnectionDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var connection = await reader.FindAsync(id, cancellationToken);
        if (connection is null)
        {
            return McpErrors.ConnectionNotFound;
        }

        var tools = await reader.ListToolsAsync(id, cancellationToken);
        var count = await reader.CountEnabledToolsAsync(cancellationToken);
        return new McpConnectionDetailResponse(connection.Id, connection.Name, connection.Url, connection.AuthMode,
            connection.HeaderName, connection.IsEnabled, tools.Count(tool => tool.State == McpToolState.Enabled),
            connection.LastDiscoveredAtUtc, connection.LastDiscoveryStatus, connection.LastDiscoveryErrorCode, connection.Revision,
            [.. tools.Select(WithPermissionName)], options.Value.MaxEnabledTools, count, options.Value.TimeoutSeconds);
    }

    public IReadOnlyList<McpPermissionResponse> ListPermissions() =>
        [.. permissions.All.Select(code => new McpPermissionResponse(code, permissions.Name(code), permissions.Area(code.Split('.')[0])))];

    public async Task<Result<McpConnectionDetailResponse>> SaveAsync(SaveMcpConnectionRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var result = await unitOfWork.ExecuteInTransactionAsync(token => SaveCoreAsync(request, token), CommitPolicy.OnSuccess,
            cancellationToken);
        return result.IsFailure ? result.Error : await GetAsync(result.Value, cancellationToken);
    }

    public async Task<Result<McpConnectionDetailResponse>> DiscoverAsync(Guid id, CancellationToken cancellationToken)
    {
        var snapshot = await reader.FindRemoteAsync(id, cancellationToken);
        if (snapshot is null)
        {
            return McpErrors.ConnectionNotFound;
        }

        // The external HTTP exchange cannot hold a PostgreSQL lock.
        var (discovered, checkedAtUtc) = await discovery.CheckAsync(snapshot, cancellationToken);

        var result = await unitOfWork.ExecuteInTransactionAsync(async Task<Result> (token) =>
        {
            await repository.LockAsync(token);
            var connection = await repository.GetConnectionAsync(id, token);
            if (connection is null)
            {
                return McpErrors.ConnectionNotFound;
            }

            if (connection.Revision != snapshot.Revision)
            {
                return McpErrors.ConnectionConflict;
            }

            if (discovered.IsSuccess)
            {
                var existing = await repository.ListToolsAsync(id, token);
                var returning = discovered.Value.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
                foreach (var previous in existing)
                {
                    if (returning.Remove(previous.Name, out var current))
                    {
                        previous.Refresh(current.Title, current.Description, current.Compatibility, current.Schema);
                    }
                    else if (previous.State == McpToolState.Disabled)
                    {
                        repository.Remove(previous);
                    }
                    else
                    {
                        previous.Refresh(previous.Title, previous.ServerDescription, McpCompatibility.MissingOnServer, null);
                    }
                }

                foreach (var current in returning.Values)
                {
                    repository.Add(new McpConnectionTool(id, current.Name, current.Title, current.Description, current.Compatibility, current.Schema));
                }
            }

            connection.RecordDiscovery(checkedAtUtc, discovered.IsFailure ? discovered.Error.Code : null);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
        return result.IsFailure ? result.Error : await GetAsync(id, cancellationToken);
    }

    public async Task<Result<McpConnectionDetailResponse>> SaveToolAsync(SaveMcpToolRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var result = await unitOfWork.ExecuteInTransactionAsync(token => SaveToolCoreAsync(request, token), CommitPolicy.OnSuccess,
            cancellationToken);
        return result.IsFailure ? result.Error : await GetAsync(request.ConnectionId, cancellationToken);
    }

    public Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async Task<Result> (token) =>
        {
            await repository.LockAsync(token);
            var connection = await repository.GetConnectionAsync(id, token);
            if (connection is null)
            {
                return McpErrors.ConnectionNotFound;
            }

            repository.Remove(connection);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);

    private async Task<Result<Guid>> SaveCoreAsync(SaveMcpConnectionRequest request, CancellationToken cancellationToken)
    {
        await repository.LockAsync(cancellationToken);
        var connection = request.Id is { } existingId ? await repository.GetConnectionAsync(existingId, cancellationToken) : null;
        if (connection is null && request.Id.HasValue)
        {
            return McpErrors.ConnectionNotFound;
        }

        if (connection is not null && connection.Revision != request.ExpectedRevision)
        {
            return McpErrors.ConnectionConflict;
        }

        McpConnection.TryHttpsEndpoint(request.Url.Trim(), out var endpoint);
        var address = endpoint!.AbsoluteUri;
        var header = request.AuthMode == McpAuthMode.CustomHeader ? request.HeaderName : null;
        var hasSecret = request.AuthMode != McpAuthMode.None && !string.IsNullOrWhiteSpace(request.Secret);
        if (request.AuthMode != McpAuthMode.None && !hasSecret &&
            (connection is null || connection.Url != address || connection.AuthMode != request.AuthMode || connection.ProtectedSecret is null))
        {
            return McpErrors.SecretRequired(McpTexts.Get("SecretRequired"));
        }

        var id = connection?.Id ?? Guid.CreateVersion7();
        var replacement = hasSecret ? secrets.Protect(id, request.Secret!.Trim()) : null;
        if (connection is null)
        {
            repository.Add(new McpConnection(id, request.Name.Trim(), address, request.AuthMode, header, replacement, request.IsEnabled));
        }
        else if (connection.Update(request.Name.Trim(), address, request.AuthMode, header, replacement, request.IsEnabled))
        {
            foreach (var tool in await repository.ListToolsAsync(id, cancellationToken))
            {
                tool.Refresh(tool.Title, tool.ServerDescription, McpCompatibility.ConnectionChanged, null);
            }
        }

        return id;
    }

    private async Task<Result> SaveToolCoreAsync(SaveMcpToolRequest request, CancellationToken cancellationToken)
    {
        await repository.LockAsync(cancellationToken);
        var tool = await repository.GetToolAsync(request.ConnectionId, request.ToolId, cancellationToken);
        if (tool is null)
        {
            return McpErrors.ToolNotFound;
        }

        if (tool.Revision != request.ExpectedRevision || (request.IsEnabled && tool.SchemaSha256 != request.SchemaSha256))
        {
            return McpErrors.ToolConflict;
        }

        if (!request.IsEnabled)
        {
            tool.Disable();
            return Result.Success();
        }

        if (tool.Compatibility != McpCompatibility.Compatible)
        {
            return McpErrors.NotCompatible;
        }

        if (!permissions.Contains(request.RequiredPermissionCode!))
        {
            return McpErrors.InvalidPermission;
        }

        if (tool.State != McpToolState.Enabled &&
            await repository.CountEnabledToolsAsync(cancellationToken) >= options.Value.MaxEnabledTools)
        {
            return McpErrors.ToolLimitReached;
        }

        return tool.Configure(request.RequiredPermissionCode!, request.AdminDescription!.Trim(), request.SchemaSha256)
            ? Result.Success() : McpErrors.ToolConflict;
    }

    private McpToolResponse WithPermissionName(McpToolResponse tool) =>
        tool.RequiredPermissionCode is { } code && permissions.Contains(code) ? tool with { RequiredPermissionName = permissions.Name(code) } : tool;
}
