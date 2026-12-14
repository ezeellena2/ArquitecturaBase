using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.WhatsApp.Contracts;
using ArquitecturaBase.Api.Modules.WhatsApp.Routing;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.WhatsApp.Controllers;

/// <summary>CC8-A (AB-338): the load in course of a conversation, for who attends the chat: read it and discard it.</summary>
[ApiController]
[Route("api/whatsapp/chats/{id:guid}/load")]
[Tags("WhatsApp chats")]
// A load is of a form: without the module the routes are not there.
[WhatsAppRoute(WhatsAppRouteFeature.Forms)]
[HasPermission(WhatsAppPermissions.Read)]
[EnableRateLimiting(WhatsAppApiRegistration.ChatReadRateLimitPolicy)]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class WhatsAppChatLoadsController(IWhatsAppChatLoadService loads, IWhatsAppConversationalLoadMaintenanceService maintenance)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<WhatsAppChatLoadDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid id, CancellationToken cancellationToken) =>
        (await loads.GetAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost("{loadId:guid}/discard")]
    [HasPermission(WhatsAppPermissions.Send)]
    [EnableRateLimiting(WhatsAppApiRegistration.ChatWriteRateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Discard([FromRoute] Guid id, [FromRoute] Guid loadId,
        [FromBody] DiscardWhatsAppConversationalLoadHttpRequest request, CancellationToken cancellationToken) =>
        (await maintenance.DiscardAsync(new(id, loadId, request.ExpectedRevision), cancellationToken)).ToActionResult(this);
}
