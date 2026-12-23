using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Lighthouse.Models;
using ArquitecturaBase.Domain.Modules.Lighthouse;
using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Modules.Lighthouse.Controllers;

[ApiController]
[Route("api/lighthouse/signals")]
[Tags("Lighthouse")]
public sealed class LighthouseController(ISignalService signals) : ControllerBase
{
    [HttpGet("{code}")]
    [HasPermission(LighthousePermissions.Read)]
    [ProducesResponseType<SignalResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(string code, CancellationToken cancellationToken) =>
        (await signals.GetAsync(code, cancellationToken)).ToActionResult(this);
}
