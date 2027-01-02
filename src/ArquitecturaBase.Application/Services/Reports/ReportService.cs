using System.Globalization;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>
/// Which reports each account can see, and the screen of any of them: its sheet, a page of what matches, with the totals and the charts of
/// everything, and any of its records with all its data.
/// </summary>
internal sealed class ReportService(ReportAccessGuard access, ReportQueryPolicy queries, IRequestValidator validator, ILogger<ReportService> logger) : IReportService
{
    /// <summary>More than a file takes: whoever passes that limit still needs to see the options to narrow it with.</summary>
    private const int MaximumRecords = 100_000;

    public Task<Result<IReadOnlyList<ReportListItemResponse>>> ListAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<IReadOnlyList<ReportListItemResponse>>>(logger, "ListReports", async () =>
        {
            var allowed = await access.ListAsync(cancellationToken);
            if (allowed.IsFailure) return allowed.Error;
            return allowed.Value.Select(source => (source.Key, Report: source.Describe(ReportQueryPolicy.Culture)))
                .Select(source => new ReportListItemResponse(source.Key, source.Report.Title, source.Report.Area))
                .OrderBy(report => report.Title, StringComparer.Create(CultureInfo.CurrentUICulture, CompareOptions.IgnoreCase)).ThenBy(report => report.Key, StringComparer.Ordinal)
                .ToArray();
        });

    public Task<Result<ReportResponse>> GetAsync(string key, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<ReportResponse>>(logger, "GetReport", async () =>
        {
            var allowed = await access.CheckAsync(key, export: false, cancellationToken);
            if (allowed.IsFailure) return allowed.Error;
            var report = allowed.Value.Source.Describe(ReportQueryPolicy.Culture);
            return new ReportResponse(key, report.Title, [.. report.Tabs.Select(tab => new ReportTabResponse(tab.Id, tab.Name, tab.Title, tab.One, tab.Many,
                [.. tab.Columns.Select(column => new ReportColumnResponse(column.Id, column.Title, column.Type, column.Strong, column.Hidden, column.OrderTexts))], tab.SearchLabel,
                [.. tab.Filters.Select(filter => new ReportFilterResponse(filter.Id, filter.Title, filter.Any, filter.Several, filter.Pinned))], tab.Sort,
                tab.Totals, tab.Charts, tab.Detail is { } detail ? new(detail.One, detail.Many) : null, tab.Files, tab.Empty))], allowed.Value.CanExport,
                ReportExportService.MaximumRecords);
        });

    public Task<Result<ReportSearchResponse>> SearchAsync(string key, SearchReportRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "SearchReport", () => ReadAsync<SearchReportRequest, ReportSearchResponse>(key, request, (reading, texts) =>
        {
            var columns = reading.Tab.Columns.Index().Where(column => !column.Item.Hidden).ToArray();
            var first = (int)Math.Min((request.Page - 1L) * request.PageSize, reading.Records.Count);
            var rows = Enumerable.Range(first, Math.Min(request.PageSize, reading.Records.Count - first)).Select(index => reading.Records[index]).Select(record => new ReportRowResponse(record.Key,
                [.. columns.Select(column => texts.Cell(record.Values[column.Index], column.Item))])).ToArray();
            return new ReportSearchResponse(new PagedResult<ReportRowResponse>(rows, request.Page, request.PageSize, reading.Records.Count),
                [.. reading.Totals.Select(total => texts.Total(total, reading.Tab))], [.. reading.Charts.Select(texts.Chart)],
                [.. reading.Options.Select(options => new ReportFilterOptionsResponse(options.Filter, options.Options))], reading.Note,
                [.. reading.Counts.Select(count => new ReportTabCountResponse(count.Key, count.Value))], texts.DataFrom(reading.ReadAtUtc),
                texts.Foot(reading, [.. columns.Select(column => column.Index)]));
        }, cancellationToken));

    public Task<Result<ReportRecordResponse>> OpenAsync(string key, OpenReportRecordRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "OpenReportRecord", () => ReadAsync<OpenReportRecordRequest, ReportRecordResponse>(key, request, (reading, texts) =>
            reading.Records.FirstOrDefault(record => record.Key == request.Record) is { } record ? texts.Record(record, reading.Tab) : ReportErrors.RecordNotFound, cancellationToken));

    private async Task<Result<TResponse>> ReadAsync<TRequest, TResponse>(string key, TRequest request, Func<ReportReading, ReportTextPolicy, Result<TResponse>> answer,
        CancellationToken cancellationToken)
        where TRequest : class, IReportFilterRequest
    {
        ArgumentNullException.ThrowIfNull(request);
        var allowed = await access.CheckAsync(key, export: false, cancellationToken);
        if (allowed.IsFailure) return allowed.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var query = await queries.OfAsync(allowed.Value.UserId, request, MaximumRecords, forScreen: true, withDetail: request is OpenReportRecordRequest, cancellationToken);
        var read = await allowed.Value.Source.ReadAsync(query, cancellationToken);
        return read.IsFailure ? read.Error : answer(read.Value, new(query));
    }
}
