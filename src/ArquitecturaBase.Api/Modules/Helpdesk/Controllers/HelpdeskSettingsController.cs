using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.Helpdesk.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Controllers;

/// <summary>
/// Configuración › Soporte (JT31, JT37, JT62, SO33 and SO63): whoever manages settings reads and saves the module caps, retention and
/// confirmation window with the revision read, answering 409 if another save came first.
/// </summary>
[ApiController]
[Route("api/helpdesk/settings")]
[Tags("Helpdesk settings")]
[HasPermission(Permissions.Settings.Manage)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(8192)]
public sealed class HelpdeskSettingsController(IHelpdeskSettingsService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HelpdeskSettingsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        (await service.GetAsync(cancellationToken)).ToActionResult(this);

    [HttpPut]
    [ProducesResponseType<HelpdeskSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update([FromBody] UpdateHelpdeskSettingsHttpRequest request, CancellationToken cancellationToken) =>
        (await service.UpdateAsync(new(request.ExpectedRevision, request.MaxVideoMiB, request.MaxRecordingMinutes,
            request.ClosedRequestRetentionDays, request.ConfirmationDays), cancellationToken)).ToActionResult(this);
}
