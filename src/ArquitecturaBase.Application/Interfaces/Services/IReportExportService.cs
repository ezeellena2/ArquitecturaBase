using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

/// <summary>The files of any report: its Excel and its PDF. They ask for the permission to see it and the one to export it.</summary>
public interface IReportExportService
{
    /// <summary>What the file will have: the sheet <paramref name="page"/> of the PDF, or the first rows of the Excel.</summary>
    Task<Result<ReportPreviewResponse>> PreviewAsync(string key, ExportReportRequest request, int page, CancellationToken cancellationToken);

    /// <summary>The file. Whoever receives its content closes it.</summary>
    Task<Result<ReportFileResponse>> ExportAsync(string key, ExportReportRequest request, CancellationToken cancellationToken);
}
