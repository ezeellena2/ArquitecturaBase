using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.Helpdesk.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Controllers;

/// <summary>
/// Los pedidos al soporte (ADR 0036), con <c>helpdesk.request</c>. El alta responde 202 con el pedido y sin Location: el
/// ticket de Jira se crea en segundo plano, y la respuesta trae su clave sólo si llegó durante la espera. La lista es
/// «Mis pedidos»; con <c>scope=all</c>, los de todos, que pide además <c>helpdesk.readall</c>. El detalle y sus capturas los
/// ve quien pidió o quien tiene <c>helpdesk.readall</c>; para cualquier otra persona, 404. <c>POST requests/{id}/replies</c> guarda la respuesta de quien pidió (sólo la suya, con el ticket creado) y responde 202 con ella «Enviando»: el worker la manda a Jira. <c>refresh</c> consulta a Jira (a lo sumo
/// una vez por minuto en la instalación) y responde 204, o 500 <c>Helpdesk.Sync.JiraUnavailable</c> si Jira no contestó.
/// </summary>
[ApiController]
[Route("api/helpdesk")]
[Tags("Helpdesk")]
[HasPermission(HelpdeskPermissions.Request)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HelpdeskRequestsController(IHelpdeskRequestService service, IHelpdeskRequestQueryService queries,
    IHelpdeskSimilarRequestService similar, IHelpdeskRequestDeleteService deletes, IHelpdeskSyncService sync,
    IHelpdeskReplyService replies, IHelpdeskJoinService joins, IHelpdeskVideoUploadService videos, IHelpdeskLimitsService limits,
    IHelpdeskCaptureService captures) : ControllerBase
{
    // The five screenshots of 5 MiB plus the text and the multipart envelope.
    private const long MaximumRequestBytes = HelpdeskRequest.MaxAttachments * (long)HelpdeskRequest.MaxAttachmentBytes + 1024 * 1024;

    [HttpGet("requests")]
    [ProducesResponseType<PagedResult<HelpdeskRequestListItemResponse>>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] HelpdeskRequestsQuery query, CancellationToken cancellationToken) =>
        (await queries.ListAsync(Map(query), cancellationToken)).ToActionResult(this);

    [HttpGet("requests/similar")]
    [ProducesResponseType<IReadOnlyList<HelpdeskSimilarRequestResponse>>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListSimilar([FromQuery] HelpdeskSimilarRequestsQuery query, CancellationToken cancellationToken) =>
        (await similar.ListAsync(new ListSimilarHelpdeskRequestsRequest(query.Title), cancellationToken)).ToActionResult(this);

    [HttpGet("requests/{id:guid}")]
    [ProducesResponseType<HelpdeskRequestDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid id, CancellationToken cancellationToken) =>
        (await queries.GetAsync(id, cancellationToken)).ToActionResult(this);

    [HttpGet("requests/{id:guid}/captures/{fileId:guid}")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK, "image/png", "image/jpeg", "video/mp4", "video/quicktime", "video/webm")]
    public async Task<IActionResult> OpenCapture([FromRoute] Guid id, [FromRoute] Guid fileId, CancellationToken cancellationToken)
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        var result = await captures.OpenAsync(id, fileId, cancellationToken);
        return result.IsFailure ? result.ToActionResult(this) : File(result.Value.Content, result.Value.ContentType, enableRangeProcessing: true);
    }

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

    [HttpPost("requests/{id:guid}/replies")]
    [ProducesResponseType<HelpdeskMessageResponse>(StatusCodes.Status202Accepted)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reply([FromRoute] Guid id, [FromBody] ReplyToHelpdeskRequestHttpRequest request, CancellationToken cancellationToken) =>
        (await replies.CreateAsync(id, new ReplyToHelpdeskRequestRequest(request.Text), cancellationToken)).ToAcceptedResult(this);

    [HttpPost("requests/{id:guid}/confirmation")]
    [ProducesResponseType<HelpdeskMessageResponse>(StatusCodes.Status202Accepted)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Confirm([FromRoute] Guid id, [FromBody] ConfirmHelpdeskRequestHttpRequest request, CancellationToken cancellationToken) =>
        (await replies.ConfirmAsync(id, new ConfirmHelpdeskRequestRequest(request.Fixed, request.Text), cancellationToken)).ToAcceptedResult(this);

    [HttpPost("requests/{id:guid}/joins")]
    [ProducesResponseType<HelpdeskMessageResponse>(StatusCodes.Status202Accepted)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Join([FromRoute] Guid id, [FromBody] JoinHelpdeskRequestHttpRequest request, CancellationToken cancellationToken) =>
        (await joins.JoinAsync(id, new JoinHelpdeskRequestRequest(request.Text, request.ScreenName, request.ScreenPath, request.LastTraceId), cancellationToken))
            .ToAcceptedResult(this);

    [HttpDelete("requests/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete([FromRoute] Guid id, CancellationToken cancellationToken) =>
        (await deletes.DeleteAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost("refresh")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Refresh([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshHelpdeskHttpRequest? request,
        CancellationToken cancellationToken) =>
        (await sync.RefreshAsync(cancellationToken, request?.RequestId)).ToActionResult(this);

    [HttpPost("videos")]
    [EnableRateLimiting(HelpdeskApiRegistration.VideoUploadPolicy)]
    [ProducesResponseType<HelpdeskVideoUploadGrantResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateVideoUpload(CancellationToken cancellationToken) =>
        (await videos.CreateAsync(cancellationToken)).ToActionResult(this);

    [HttpGet("limits")]
    [ProducesResponseType<HelpdeskLimitsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLimits(CancellationToken cancellationToken) =>
        (await limits.GetAsync(cancellationToken)).ToActionResult(this);

    private static ListHelpdeskRequestsRequest Map(HelpdeskRequestsQuery query) => new()
    {
        Page = query.Page,
        PageSize = query.PageSize,
        Sort = query.Sort,
        Search = query.Search,
        Type = query.Type,
        State = query.State,
        Scope = query.Scope,
    };

    private static async Task<CreateHelpdeskRequestRequest> MapAsync(CreateHelpdeskRequestHttpRequest request, CancellationToken cancellationToken)
    {
        var captures = new List<byte[]>(request.Files.Count);
        foreach (var file in request.Files)
        {
            await using var content = new MemoryStream();
            await file.CopyToAsync(content, cancellationToken);
            captures.Add(content.ToArray());
        }

        return new(request.Type, request.Title, request.Description, request.ScreenName, request.ScreenPath, request.LastTraceId, captures, request.VideoKey);
    }
}
