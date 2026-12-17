using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace ArquitecturaBase.Api.Modules.ArtificialIntelligence.Controllers;
[ApiController]
[Route("api/ai/connection")]
[Tags("Artificial intelligence")]
[HasPermission(ArtificialIntelligencePermissions.Read)]
[EnableRateLimiting(ArtificialIntelligenceApiRegistration.ReadPolicy)]
[RequestSizeLimit(32768)]
public sealed class AiConnectionController(IAiConnectionService service, IAiModelCatalogService catalog,
    IAiConnectionCheckService checks, IAiWorkloadService workload) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AiConnectionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => (await service.GetAsync(cancellationToken)).ToActionResult(this);
    [HttpPut]
    [HasPermission(ArtificialIntelligencePermissions.Manage)]
    [EnableRateLimiting(ArtificialIntelligenceApiRegistration.WritePolicy)]
    [ProducesResponseType<AiConnectionChangeResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update([FromBody] UpdateAiConnectionHttpRequest request, CancellationToken cancellationToken) =>
        (await service.UpdateAsync(new(request.Provider, request.Model, request.CredentialChange, request.ApiKey,
            request.Enabled, request.ExpectedRevision, request.RequestId, request.ConversationRetentionDays)
            { Endpoint = request.Endpoint, HomeDailyQuota = request.HomeDailyQuota, ResetHomeDailyQuota = request.ResetHomeDailyQuota },
            cancellationToken)).ToActionResult(this);
    [HttpGet("changes/{requestId:guid}")]
    [HasPermission(ArtificialIntelligencePermissions.Manage)]
    [ProducesResponseType<AiConnectionChangeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetChange([FromRoute] Guid requestId, CancellationToken cancellationToken) =>
        (await service.GetChangeAsync(requestId, cancellationToken)).ToActionResult(this);
    // ADR 0046: the voluntary check of the saved connection, with fictional data. It may consume the account's balance; the same requestId
    // never calls twice, and GET recovers it.
    [HttpPost("checks")]
    [HasPermission(ArtificialIntelligencePermissions.Manage)]
    [EnableRateLimiting(ArtificialIntelligenceApiRegistration.TestPolicy)]
    [ProducesResponseType<AiConnectionCheckResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Check([FromBody] CheckAiConnectionHttpRequest request, CancellationToken cancellationToken) =>
        (await checks.CheckAsync(new(request.RequestId, request.ExpectedRevision), cancellationToken)).ToActionResult(this);
    [HttpGet("checks/{requestId:guid}")]
    [HasPermission(ArtificialIntelligencePermissions.Manage)]
    [ProducesResponseType<AiConnectionCheckResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCheck([FromRoute] Guid requestId, CancellationToken cancellationToken) =>
        (await checks.GetAsync(requestId, cancellationToken)).ToActionResult(this);
    [HttpPost("models")]
    [HasPermission(ArtificialIntelligencePermissions.Manage)]
    [EnableRateLimiting(ArtificialIntelligenceApiRegistration.WritePolicy)]
    [ProducesResponseType<AiModelsResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ListModels([FromBody] ListAiModelsHttpRequest request, CancellationToken cancellationToken) =>
        (await catalog.ListModelsAsync(new(request.Provider, request.CredentialChange, request.ApiKey,
            request.ExpectedRevision) { Endpoint = request.Endpoint }, cancellationToken)).ToActionResult(this);

    [HttpGet("workload")]
    [ProducesResponseType<AiWorkloadEstimateResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWorkload(CancellationToken cancellationToken) =>
        (await workload.GetAsync(cancellationToken)).ToActionResult(this);
}
