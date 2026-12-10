using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.Mcp.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Mcp.Controllers;

[ApiController]
[Route("api/mcp/connections")]
[Tags("Mcp")]
public sealed class McpConnectionsController(IMcpConnectionService connections, ISystemSettingsService settings) : ControllerBase
{
    [HttpGet]
    [HasPermission(McpPermissions.Read)]
    [ProducesResponseType<McpConnectionsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ListMcpConnectionsQuery query, CancellationToken cancellationToken)
    {
        var pageSize = query.PageSize ?? (await settings.GetPresentationAsync(cancellationToken)).Value.DefaultPageSize;
        return (await connections.ListAsync(query.ToRequest(pageSize), cancellationToken)).ToActionResult(this);
    }

    [HttpGet("permissions")]
    [HasPermission(McpPermissions.Manage)]
    [ProducesResponseType<IReadOnlyList<McpPermissionResponse>>(StatusCodes.Status200OK)]
    public IActionResult ListPermissions() => Ok(connections.ListPermissions());

    [HttpGet("{id:guid}")]
    [HasPermission(McpPermissions.Read)]
    [ProducesResponseType<McpConnectionDetailResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        (await connections.GetAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost]
    [HasPermission(McpPermissions.Manage)]
    [ProducesResponseType<McpConnectionDetailResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(SaveMcpConnectionHttpRequest request, CancellationToken cancellationToken) =>
        (await connections.SaveAsync(request.ToRequest(null), cancellationToken))
            .ToCreatedResult(this, nameof(Get), connection => new { id = connection.Id });

    [HttpPut("{id:guid}")]
    [HasPermission(McpPermissions.Manage)]
    [ProducesResponseType<McpConnectionDetailResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, SaveMcpConnectionHttpRequest request, CancellationToken cancellationToken) =>
        (await connections.SaveAsync(request.ToRequest(id), cancellationToken)).ToActionResult(this);

    [HttpPost("{id:guid}/discover")]
    [HasPermission(McpPermissions.Manage)]
    [EnableRateLimiting(McpApiRegistration.DiscoverPolicy)]
    [ProducesResponseType<McpConnectionDetailResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Discover(Guid id, CancellationToken cancellationToken) =>
        (await connections.DiscoverAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPut("{id:guid}/tools/{toolId:guid}")]
    [HasPermission(McpPermissions.Manage)]
    [ProducesResponseType<McpConnectionDetailResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SaveTool(Guid id, Guid toolId, SaveMcpToolHttpRequest request, CancellationToken cancellationToken) =>
        (await connections.SaveToolAsync(request.ToRequest(id, toolId), cancellationToken)).ToActionResult(this);

    [HttpDelete("{id:guid}")]
    [HasPermission(McpPermissions.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        (await connections.DeleteAsync(id, cancellationToken)).ToActionResult(this);
}
