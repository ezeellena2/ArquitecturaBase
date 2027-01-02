using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Documents;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>
/// The Excel and the PDF of any report, from the same reading as its screen. Too many records, too many rows or too long is an error
/// that asks to narrow the filters: a file is never cut.
/// </summary>
internal sealed class ReportExportService(ReportAccessGuard access, ReportQueryPolicy queries, ReportPdfPolicy pdf, IWorkbookWriter workbooks, IReportPdfRenderer renderer,
    IRequestValidator validator, TimeProvider timeProvider, ILogger<ReportExportService> logger) : IReportExportService
{
    /// <summary>The most records of a file. Its screen shows more, and says it before asking for the file.</summary>
    internal const int MaximumRecords = 10_000;
    private const int MaximumRows = 100_000;
    private const int PreviewRows = 20;
    private const string PdfType = "application/pdf";
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    public Task<Result<ReportPreviewResponse>> PreviewAsync(string key, ExportReportRequest request, int page, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "PreviewReport", () => ReadAsync<ReportPreviewResponse>(key, request, withDetail: true, async (read, ct) =>
        {
            ReportSheetPreviewResponse? sheet = null;
            ReportRowsPreviewResponse? rows = null;
            if (request.File == ReportFile.Pdf)
            {
                var drawn = renderer.RenderPage(await PdfAsync(read, request, ct), page, ct);
                sheet = new(drawn.Page, drawn.Pages, drawn.Image);
            }
            else
            {
                var workbook = read.Workbook(request.Detail);
                if (workbook.Count > MaximumRows) return ReportErrors.TooManyRows;
                rows = new([.. workbook.Columns.Select(column => new ReportRowsColumnResponse(column.Title, column.Type == ReportColumnType.Number))],
                    [.. workbook.Rows().Take(PreviewRows).Select(row => new ReportRowsRowResponse([.. row.Values.Select((value, index) => read.Texts.Cell(value, workbook.Columns[index], exact: true).Text)], row.Starts))],
                    read.Reading.Note);
            }

            return new ReportPreviewResponse(read.FileName, read.Reading.Records.Count, read.Reading.Tab.Detail is null ? null : read.Workbook(detail: true).Count,
                [.. read.Reading.Filters.Select(filter => new ReportAppliedFilterResponse(filter.Title, filter.Names))], sheet, rows);
        }, cancellationToken));

    public Task<Result<ReportFileResponse>> ExportAsync(string key, ExportReportRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "ExportReport", () => ReadAsync<ReportFileResponse>(key, request, request.Detail, async (read, ct) =>
        {
            if (request.File == ReportFile.Pdf)
                return new ReportFileResponse(new MemoryStream(renderer.Render(await PdfAsync(read, request, ct), ct), writable: false), PdfType, read.FileName);
            var workbook = read.Workbook(request.Detail);
            if (workbook.Count > MaximumRows) return ReportErrors.TooManyRows;
            var written = await workbooks.WriteStreamAsync(workbook.Sheet(ReportQueryPolicy.Culture), ct);
            return written.IsFailure ? written.Error : new ReportFileResponse(written.Value, ExcelType, read.FileName);
        }, cancellationToken));

    private Task<ReportPdf> PdfAsync(ReadReport read, ExportReportRequest request, CancellationToken cancellationToken) =>
        pdf.OfAsync(read.Reading, read.Columns, request.Parts, read.Texts, ReportQueryPolicy.Culture, cancellationToken);

    private async Task<Result<T>> ReadAsync<T>(string key, ExportReportRequest request, bool withDetail, Func<ReadReport, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var allowed = await access.CheckAsync(key, export: true, cancellationToken);
        if (allowed.IsFailure) return allowed.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        if (!Offers(allowed.Value.Source.Describe(ReportQueryPolicy.Culture).Tabs, request)) return ReportErrors.RequestInvalid;
        using var budget = new CancellationTokenSource(Budget, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        try
        {
            var query = await queries.OfAsync(allowed.Value.UserId, request, MaximumRecords, forScreen: false, withDetail, linked.Token);
            var read = await allowed.Value.Source.ReadAsync(query, linked.Token);
            if (read.IsFailure) return read.Error;
            if (read.Value.Records.Count == 0) return ReportErrors.Empty;
            var texts = new ReportTextPolicy(query);
            var columns = read.Value.Tab.Columns.Index().Where(column => request.Columns?.Contains(column.Item.Id, StringComparer.Ordinal) ?? !column.Item.Hidden).Select(column => column.Index).ToArray();
            var name = texts.FileName(read.Value, timeProvider.GetUtcNow().UtcDateTime, request.File == ReportFile.Pdf ? ".pdf" : ".xlsx");
            return await work(new(read.Value, columns, texts, name), linked.Token);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return ReportErrors.BudgetExceeded;
        }
    }

    /// <summary>Whether the tab has the file, the columns, the detail and at least one of the parts that were asked for.</summary>
    private static bool Offers(IReadOnlyList<ReportTabDescription> tabs, ExportReportRequest request) =>
        (request.Tab is null ? tabs[0] : tabs.FirstOrDefault(tab => tab.Id == request.Tab)) is { } tab
        && tab.Files.Contains(request.File)
        && request.Columns is null or { Count: > 0 }
        && (request.Columns ?? []).All(id => tab.Columns.Any(column => column.Id == id))
        && (!request.Detail || (request.File == ReportFile.Excel && tab.Detail is not null))
        && (request.File == ReportFile.Excel || request.Parts.Any(part => part switch
        {
            ReportPart.Totals => tab.Totals > 0,
            ReportPart.Charts => tab.Charts.Count > 0,
            _ => true,
        }));

    /// <summary>A report already read, with the columns that go out and the name of its file.</summary>
    private sealed record ReadReport(ReportReading Reading, IReadOnlyList<int> Columns, ReportTextPolicy Texts, string FileName)
    {
        public ReportWorkbookPolicy Workbook(bool detail) => new(Reading, Columns, detail, Texts, ReportQueryPolicy.Culture);
    }
}
