using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Application.Interfaces.Integrations.Documents;

/// <summary>
/// Draws a report on A4 sheets, standing. If its columns do not fit, the sheet lies down by itself, and if that is not enough it
/// grows in the same proportion: a column is never cut.
/// </summary>
public interface IReportPdfRenderer
{
    byte[] Render(ReportPdf report, CancellationToken cancellationToken);

    /// <summary>One page as a PNG image; past the last one, the last.</summary>
    ReportPdfPage RenderPage(ReportPdf report, int page, CancellationToken cancellationToken);
}
