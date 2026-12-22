using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.BusinessForms.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.BusinessForms.Controllers;

// IW1-B: the emoji of a form and of a catalog, with the permissions that save each. It applies at once; 409 if it changed in between.
[ApiController]
[Route("api/forms")]
[Tags("Form icons")]
[EnableRateLimiting(BusinessFormsApiRegistration.WritePolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(4096)]
public sealed class FormItemIconsController(IFormItemIconService service) : ControllerBase
{
    [HttpPut("definitions/{id:guid}/icon")]
    [HasPermission(BusinessFormsPermissions.Read)]
    [HasPermission(BusinessFormsPermissions.Manage)]
    [ProducesResponseType<FormItemIconResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetForm([FromRoute] Guid id, [FromBody] SetFormItemIconHttpRequest request, CancellationToken cancellationToken) =>
        (await service.SetAsync(FormFolderItemKind.Form, id, new(request.ExpectedIcon, request.Icon), cancellationToken)).ToActionResult(this);

    [HttpPut("catalogs/{id:guid}/icon")]
    [HasPermission(BusinessFormsPermissions.CatalogsRead)]
    [HasPermission(BusinessFormsPermissions.CatalogsManage)]
    [ProducesResponseType<FormItemIconResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetCatalog([FromRoute] Guid id, [FromBody] SetFormItemIconHttpRequest request, CancellationToken cancellationToken) =>
        (await service.SetAsync(FormFolderItemKind.Catalog, id, new(request.ExpectedIcon, request.Icon), cancellationToken)).ToActionResult(this);
}
