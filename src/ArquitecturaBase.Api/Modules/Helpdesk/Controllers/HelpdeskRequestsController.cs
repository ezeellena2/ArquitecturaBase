using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.Modules.Helpdesk.Contracts;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Controllers;

/// <summary>
/// Pedidos de Soporte (ADR 0036 y 0045). La lectura comprueba la visibilidad del pedido y de sus adjuntos.
/// El alta y las respuestas devuelven 202 al confirmar. POST refresh encola la consulta a Jira y responde su estado y revisión.
/// </summary>
[ApiController]
[Route("api/helpdesk")]
[Tags("Helpdesk")]
[HasPermission(HelpdeskPermissions.Request)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HelpdeskRequestsController(IHelpdeskRequestService service, IHelpdeskRequestQueryService queries,
    IHelpdeskSimilarRequestService similar, IHelpdeskRequestDeleteService deletes, IHelpdeskSyncQueueService sync,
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
    [Authorize(AuthenticationSchemes = HelpdeskPlaybackAuthenticationHandler.SelectionScheme)]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK, "image/png", "image/jpeg", "video/mp4", "video/quicktime", "video/webm")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status206PartialContent, "image/png", "image/jpeg", "video/mp4", "video/quicktime", "video/webm")]
    public async Task<IActionResult> OpenCapture([FromRoute] Guid id, [FromRoute] Guid fileId, CancellationToken cancellationToken)
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        var result = await captures.OpenAsync(id, fileId, cancellationToken);
        return result.IsFailure ? result.ToActionResult(this) : File(result.Value.Content, result.Value.ContentType, enableRangeProcessing: true);
    }

    [HttpPost("requests/{id:guid}/captures/{fileId:guid}/playback")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> StartPlayback([FromRoute] Guid id, [FromRoute] Guid fileId, CancellationToken cancellationToken)
    {
        var grant = await captures.IssuePlaybackAsync(id, fileId, cancellationToken);
        if (grant.IsFailure) return grant.ToActionResult(this);

        var path = Url.Action(nameof(OpenCapture), new { id, fileId })
            ?? throw new InvalidOperationException("The video capture route is unavailable.");
        Response.Cookies.Append(HelpdeskPlaybackCookieProtector.CookieName, grant.Value, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = path,
            MaxAge = HelpdeskPlaybackCookieProtector.Lifetime,
        });
        return NoContent();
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
        (await service.CreateAsync(Map(request), cancellationToken)).ToAcceptedResult(this);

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
    [ProducesResponseType<HelpdeskRefreshResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Refresh([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshHelpdeskHttpRequest? request,
        CancellationToken cancellationToken) =>
        (await sync.RequestAsync(request?.RequestId, request?.StatusOnly == true, cancellationToken)).ToActionResult(this);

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
        States = query.State ?? [],
        Scope = query.Scope,
    };

    private static CreateHelpdeskRequestRequest Map(CreateHelpdeskRequestHttpRequest request) =>
        new(request.Type, request.Title, request.Description, request.ScreenName, request.ScreenPath, request.LastTraceId,
            [.. request.Files.Select(file => new HelpdeskCaptureUpload(file.Length, file.OpenReadStream))], request.VideoKey);
}
