using ArquitecturaBase.Application.Interfaces.Integrations.Documents;
using ArquitecturaBase.Application.Models.Reports;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>
/// The PDF of a report with SkiaSharp. <see cref="ReportPdfLayout"/> decides where everything goes, once; here each sheet is painted
/// on the document or, for the preview, on an image: both are the same drawing.
/// </summary>
internal sealed class SkiaReportPdfRenderer : IReportPdfRenderer
{
    private const float PreviewScale = 2;
    private const float PreviewMaximumWidth = 2_400;

    public byte[] Render(ReportPdf report, CancellationToken cancellationToken)
    {
        using var pieces = new ReportPdfPieces(report.Brand);
        var layout = new ReportPdfLayout(report, pieces, cancellationToken);
        using var output = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata { Title = report.Title, Author = report.Brand.Name, Creator = report.Brand.Name }))
        {
            for (var page = 1; page <= layout.Pages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                layout.Paint(pdf.BeginPage(layout.Width, layout.Height), page);
                pdf.EndPage();
            }

            pdf.Close();
        }

        return output.ToArray();
    }

    public ReportPdfPage RenderPage(ReportPdf report, int page, CancellationToken cancellationToken)
    {
        using var pieces = new ReportPdfPieces(report.Brand);
        var layout = new ReportPdfLayout(report, pieces, cancellationToken);
        var shown = Math.Clamp(page, 1, layout.Pages);
        var scale = Math.Min(PreviewScale, PreviewMaximumWidth / layout.Width);
        using var surface = SKSurface.Create(new SKImageInfo((int)MathF.Ceiling(layout.Width * scale), (int)MathF.Ceiling(layout.Height * scale)));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.Scale(scale);
        layout.Paint(surface.Canvas, shown);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new(png.ToArray(), shown, layout.Pages);
    }
}
