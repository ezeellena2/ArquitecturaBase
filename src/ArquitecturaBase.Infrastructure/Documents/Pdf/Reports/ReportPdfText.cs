using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>Where a line of text goes: from a point, up to it or around it.</summary>
internal static class ReportPdfText
{
    // What a rounding of the widths can take from a text measured to fit exactly.
    private const float Tolerance = .5f;

    public static void Left(this PdfTextLayout letter, SKCanvas canvas, string text, float x, float baseline, SKPaint paint) =>
        letter.DrawText(canvas, text, x, baseline, paint);

    public static void Right(this PdfTextLayout letter, SKCanvas canvas, string text, float x, float baseline, SKPaint paint) =>
        letter.DrawText(canvas, text, x - letter.MeasureText(text), baseline, paint);

    public static void Center(this PdfTextLayout letter, SKCanvas canvas, string text, float x, float baseline, SKPaint paint) =>
        letter.DrawText(canvas, text, x - letter.MeasureText(text) / 2, baseline, paint);

    /// <summary>The lines of a text in a width, without the space where each one was cut.</summary>
    public static string[] Lines(this PdfTextLayout letter, string text, float width) =>
        [.. letter.Wrap(text, width + Tolerance).Select(line => line.Trim())];

    /// <summary>At most <paramref name="count"/> lines: when there is more, the last one says it with «…».</summary>
    public static string[] Lines(this PdfTextLayout letter, string text, float width, int count)
    {
        var lines = letter.Lines(text, width);
        if (lines.Length <= count) return lines;
        var last = letter.Lines(string.Join(' ', lines[(count - 1)..]), Math.Max(1, width - letter.MeasureText("…")))[0];
        return [.. lines[..(count - 1)], last + "…"];
    }

    /// <summary>The largest of the sizes in which a text fits, or the smallest.</summary>
    public static PdfTextLayout Fitting(this IReadOnlyList<PdfTextLayout> sizes, string text, float width) =>
        sizes.FirstOrDefault(size => size.MeasureText(text) <= width) ?? sizes[^1];
}
