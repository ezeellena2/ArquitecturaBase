using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.ExternalDatabases.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.ExternalDatabases.Controllers;

[ApiController]
[Route("api/external-databases")]
[Tags("ExternalDatabases")]
public sealed class ExternalDatabasesController(IExternalDatabaseService connections, ISystemSettingsService settings) : ControllerBase
{
    [HttpGet]
    [HasPermission(ExternalDatabasesPermissions.Read)]
    [ProducesResponseType<PagedResult<ExternalDatabaseConnectionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ListExternalDatabasesQuery query, CancellationToken cancellationToken)
    {
        var pageSize = query.PageSize ?? (await settings.GetPresentationAsync(cancellationToken)).Value.DefaultPageSize;
        return (await connections.ListAsync(query.ToRequest(pageSize), cancellationToken)).ToActionResult(this);
    }

    [HttpGet("{id:guid}")]
    [HasPermission(ExternalDatabasesPermissions.Read)]
    [ProducesResponseType<ExternalDatabaseConnectionResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        (await connections.GetAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost]
    [HasPermission(ExternalDatabasesPermissions.Manage)]
    [ProducesResponseType<ExternalDatabaseConnectionResponse>(StatusCodes.Status201Created)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    [ProducesProblem(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create(SaveExternalDatabaseHttpRequest request, CancellationToken cancellationToken) =>
        (await connections.SaveAsync(request.ToRequest(null), cancellationToken))
            .ToCreatedResult(this, nameof(Get), connection => new { id = connection.Id });

    [HttpPut("{id:guid}")]
    [HasPermission(ExternalDatabasesPermissions.Manage)]
    [ProducesResponseType<ExternalDatabaseConnectionResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    [ProducesProblem(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Update(Guid id, SaveExternalDatabaseHttpRequest request, CancellationToken cancellationToken) =>
        (await connections.SaveAsync(request.ToRequest(id), cancellationToken)).ToActionResult(this);

    /// <summary>Reads a certificate file so the dialog shows who it was issued to, its thumbprint and its expiry.</summary>
    [HttpPost("server-certificate/inspection")]
    [HasPermission(ExternalDatabasesPermissions.Manage)]
    [ProducesResponseType<ExternalDatabaseServerCertificateResponse>(StatusCodes.Status200OK)]
    public IActionResult InspectServerCertificate(InspectServerCertificateHttpRequest request) =>
        connections.InspectServerCertificate(request.Content).ToActionResult(this);

    [HttpPost("{id:guid}/test")]
    [HasPermission(ExternalDatabasesPermissions.Manage)]
    [EnableRateLimiting(ExternalDatabasesApiRegistration.TestPolicy)]
    [ProducesResponseType<ExternalDatabaseConnectionResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Test(Guid id, CancellationToken cancellationToken) =>
        (await connections.TestAsync(id, cancellationToken)).ToActionResult(this);

    [HttpDelete("{id:guid}")]
    [HasPermission(ExternalDatabasesPermissions.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery, BindRequired] long expectedRevision, CancellationToken cancellationToken) =>
        (await connections.DeleteAsync(id, expectedRevision, cancellationToken)).ToActionResult(this);
}
