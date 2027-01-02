using ArquitecturaBase.Api.Contracts.Reports;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Api.RateLimiting;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Controllers;

/// <summary>
/// The reports of the installation and any of them by its key (ADR 0055): the same routes for the ones of the core and of every module.
/// Each report has its own permission to see it and to export it, so the service asks for it and the route only asks for a session.
/// </summary>
[ApiController]
[Route("api/reports")]
[Tags("Reports")]
[Authorize]
[RequestSizeLimit(MaximumRequestBytes)]
[ProducesProblem(StatusCodes.Status403Forbidden)]
public sealed class ReportsController(IReportService reports, IReportExportService exports) : ControllerBase
{
    private const int MaximumRequestBytes = 524_288;

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ReportListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        (await reports.ListAsync(cancellationToken)).ToActionResult(this);

    [HttpGet("{key}")]
    [ProducesResponseType<ReportResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] string key, CancellationToken cancellationToken) =>
        (await reports.GetAsync(key, cancellationToken)).ToActionResult(this);

    // POST, as the other lists whose filters can name a person: nothing of them goes in the address.
    [HttpPost("{key}/search")]
    [ProducesResponseType<ReportSearchResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromRoute] string key, [FromBody] SearchReportHttpRequest request, CancellationToken cancellationToken) =>
        (await reports.SearchAsync(key, new(request.ChosenFilters())
        {
            Tab = request.Tab,
            Search = request.Search,
            Sort = request.Sort,
            Page = request.Page ?? PagedRequest.DefaultPage,
            PageSize = request.PageSize ?? PagedRequest.DefaultPageSize,
            Refresh = request.Refresh ?? false,
        }, cancellationToken)).ToActionResult(this);

    // The key of a record can also name a person.
    [HttpPost("{key}/record")]
    [ProducesResponseType<ReportRecordResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Open([FromRoute] string key, [FromBody] OpenReportRecordHttpRequest request, CancellationToken cancellationToken) =>
        (await reports.OpenAsync(key, new(request.Record, request.ChosenFilters()) { Tab = request.Tab, Search = request.Search }, cancellationToken)).ToActionResult(this);

    [HttpPost("{key}/preview")]
    [EnableRateLimiting(RateLimitingExtensions.ReportFilesPolicy)]
    [ProducesResponseType<ReportPreviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview([FromRoute] string key, [FromBody] PreviewReportHttpRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return (await exports.PreviewAsync(key, Map(request), request.Sheet ?? 1, cancellationToken)).ToActionResult(this);
    }

    [HttpPost("{key}/export")]
    [EnableRateLimiting(RateLimitingExtensions.ReportFilesPolicy)]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK, "application/pdf", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    public async Task<IActionResult> Export([FromRoute] string key, [FromBody] ExportReportHttpRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        var exported = await exports.ExportAsync(key, Map(request), cancellationToken);
        return exported.IsFailure ? exported.ToActionResult(this) : File(exported.Value.Content, exported.Value.ContentType, exported.Value.FileName);
    }

    private static ExportReportRequest Map(ExportReportHttpRequest request)
    {
        var mapped = new ExportReportRequest(request.File, request.ChosenFilters()) { Tab = request.Tab, Search = request.Search, Sort = request.Sort, Columns = request.Columns, Detail = request.Detail };
        return request.Parts is null ? mapped : mapped with { Parts = request.Parts };
    }
}
