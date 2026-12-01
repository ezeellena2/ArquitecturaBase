using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.Helpdesk.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Controllers;

/// <summary>
/// Los pedidos al soporte (ADR 0036), con <c>helpdesk.request</c>. El alta responde 202 con el pedido y sin Location: el
/// ticket de Jira se crea en segundo plano, y la respuesta trae su clave sólo si llegó durante la espera.
/// </summary>
[ApiController]
[Route("api/helpdesk")]
[Tags("Helpdesk")]
[HasPermission(HelpdeskPermissions.Request)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HelpdeskRequestsController(IHelpdeskRequestService service) : ControllerBase
{
    // The five screenshots of 5 MiB plus the text and the multipart envelope.
    private const long MaximumRequestBytes = HelpdeskRequest.MaxAttachments * (long)HelpdeskRequest.MaxAttachmentBytes + 1024 * 1024;

    [HttpPost("requests")]
    [EnableRateLimiting(HelpdeskApiRegistration.CreatePolicy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaximumRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaximumRequestBytes)]
    [ProducesResponseType<HelpdeskRequestResponse>(StatusCodes.Status202Accepted)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Create([FromForm] CreateHelpdeskRequestHttpRequest request, CancellationToken cancellationToken) =>
        (await service.CreateAsync(await MapAsync(request, cancellationToken), cancellationToken)).ToAcceptedResult(this);

    [HttpGet("limits")]
    [ProducesResponseType<HelpdeskLimitsResponse>(StatusCodes.Status200OK)]
    public IActionResult GetLimits() => service.GetLimits().ToActionResult(this);

    private static async Task<CreateHelpdeskRequestRequest> MapAsync(CreateHelpdeskRequestHttpRequest request, CancellationToken cancellationToken)
    {
        var captures = new List<byte[]>(request.Files.Count);
        foreach (var file in request.Files)
        {
            await using var content = new MemoryStream();
            await file.CopyToAsync(content, cancellationToken);
            captures.Add(content.ToArray());
        }

        return new(request.Type, request.Title, request.Description, request.ScreenName, request.ScreenPath, request.LastTraceId, captures);
    }
}
