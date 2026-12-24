using ArquitecturaBase.Application.Models.Reports;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>
/// The two charts of a report, the same the screen shows: standing bars by period and a distribution, one row per option. What stands
/// out of each bar goes in red and striped, from where the bar starts.
/// </summary>
internal static class ReportPdfCharts
{
    private const float Inside = 8;
    private const float TitleRoom = 21;
    private const float Corner = 1.5f;
    private const float ShortestRow = 16;
    private const float TallestRow = 26;
    private const float LineHeight = 9;
    private const float NameHeight = 7;
    private const float Between = 2;
    private const float Swatch = 9;
    private const float LegendGap = 3;
    private const float LegendLine = 11;

    // Between what stands out and the rest of its bar, and from one stripe to the next.
    private const float Apart = 1;
    private const float Stripe = 4.6f;

    /// <summary>The height a chart needs in that width; the ones side by side take the tallest.</summary>
    public static float Height(ReportPdfPieces pieces, ReportPdfChart chart, float width, float usual) =>
        chart.ByPeriod ? usual : Math.Max(usual, HeadRoom(pieces, chart, width) + 3 + chart.Bars.Count * ShortestRow);

    /// <summary>What the title takes, with a line more when the legend does not fit beside it.</summary>
    private static float HeadRoom(ReportPdfPieces pieces, ReportPdfChart chart, float width) =>
        TitleRoom + (chart.Legend is { } legend && !Beside(pieces, chart, legend, width) ? LegendLine : 0);

    private static bool Beside(ReportPdfPieces pieces, ReportPdfChart chart, ReportLegend legend, float width) =>
        pieces.SmallStrong.MeasureText(chart.Title) + Inside + LegendWidth(pieces, legend) <= width - Inside * 2;

    private static float LegendWidth(ReportPdfPieces pieces, ReportLegend legend) =>
        (Swatch + LegendGap) * 2 + Inside + pieces.Small.MeasureText(legend.Marked) + pieces.Small.MeasureText(legend.Rest);

    public static void Paint(SKCanvas canvas, ReportPdfPieces pieces, ReportPdfChart chart, SKRect box)
    {
        canvas.DrawRoundRect(box, 3, 3, pieces.Line);
        pieces.SmallStrong.Left(canvas, pieces.SmallStrong.Lines(chart.Title, box.Width - Inside * 2, 1)[0], box.Left + Inside, box.Top + 14, pieces.Ink);
        var head = HeadRoom(pieces, chart, box.Width);
        if (chart.Legend is { } legend)
            PaintLegend(canvas, pieces, legend, Beside(pieces, chart, legend, box.Width) ? box.Right - Inside - LegendWidth(pieces, legend) : box.Left + Inside, box.Top + head - TitleRoom + 14);
        if (chart.Bars.Count == 0) return;
        if (chart.ByPeriod) PaintPeriods(canvas, pieces, chart.Bars, box, head);
        else PaintDistribution(canvas, pieces, chart.Bars, box, head);
    }

    private static void PaintLegend(SKCanvas canvas, ReportPdfPieces pieces, ReportLegend legend, float x, float baseline)
    {
        var swatch = SKRect.Create(x, baseline - 5.2f, Swatch, 5);
        PaintMarked(canvas, pieces, swatch);
        pieces.Small.Left(canvas, legend.Marked, x += Swatch + LegendGap, baseline, pieces.Ink);
        x += pieces.Small.MeasureText(legend.Marked) + Inside;
        canvas.DrawRoundRect(x, swatch.Top, Swatch, swatch.Height, Corner, Corner, pieces.Bar);
        pieces.Small.Left(canvas, legend.Rest, x + Swatch + LegendGap, baseline, pieces.Ink);
    }

    private static void PaintMarked(SKCanvas canvas, ReportPdfPieces pieces, SKRect part)
    {
        canvas.DrawRoundRect(part, Corner, Corner, pieces.Marked);
        canvas.Save();
        canvas.ClipRect(part);
        for (var x = part.Left - part.Height; x < part.Right; x += Stripe) canvas.DrawLine(x, part.Bottom, x + part.Height, part.Top, pieces.Stripes);
        canvas.Restore();
    }

    /// <summary>How much of a length stands out: all of it, or as much as leaves both parts in sight.</summary>
    private static float MarkedOf(ReportPdfBar bar, float length) =>
        bar.Marked <= 0 ? 0 : bar.Marked >= 1 || length <= Corner * 4 ? length : Math.Clamp(length * (float)bar.Marked, Corner * 2, length - Corner * 2);

    private static void PaintPeriods(SKCanvas canvas, ReportPdfPieces pieces, IReadOnlyList<ReportPdfBar> bars, SKRect box, float head)
    {
        var slot = (box.Width - Inside * 2) / bars.Count;
        var names = bars.Select(bar => NameOf(pieces, bar.Label, slot - Between)).ToArray();
        var widths = names.Select(lines => lines.Max(pieces.Tiny.MeasureText)).ToArray();
        var under = (names.Max(lines => lines.Length) - 1) * NameHeight;
        var floor = box.Bottom - 19 - under;
        var tallest = box.Height - 37 - head - under;
        var width = Math.Min(slot * .66f, 26);
        // The value goes over its bar only when every one fits: some with a value and some without would look like missing data.
        var valued = bars.All(bar => bar.Size <= 0 || pieces.Tiny.MeasureText(bar.Value) <= slot - 1);
        for (var index = 0; index < bars.Count; index++)
        {
            var center = box.Left + Inside + slot * (index + .5f);
            var height = Math.Max((float)Math.Clamp(bars[index].Size, 0, 1) * tallest, Corner);
            var marked = bars[index].Size > 0 ? MarkedOf(bars[index], height) : 0;
            if (marked > 0) PaintMarked(canvas, pieces, SKRect.Create(center - width / 2, floor - marked, width, marked));
            if (marked < height)
                canvas.DrawRoundRect(center - width / 2, floor - height, width, height - marked - (marked > 0 ? Apart : 0), Corner, Corner, bars[index].Size > 0 ? pieces.Bar : pieces.Track);
            if (valued && bars[index].Size > 0) pieces.Tiny.Center(canvas, bars[index].Value, center, floor - height - 3.5f, pieces.Muted);
        }

        // Every name when each one fits under its bar. If not, the ones that do without touching, from the last one, which is the one people look for.
        var every = widths.All(width => width <= slot - Between);
        var limit = float.MaxValue;
        for (var index = bars.Count - 1; index >= 0; index--)
        {
            var name = widths[index];
            var left = Math.Clamp(box.Left + Inside + slot * (index + .5f) - name / 2, box.Left + 4, Math.Max(box.Left + 4, box.Right - 4 - name));
            if (!every && left + name > limit) continue;
            for (var line = 0; line < names[index].Length; line++)
                pieces.Tiny.Center(canvas, names[index][line], left + name / 2, floor + 9.5f + line * NameHeight, pieces.Muted);
            limit = left - 4;
        }

        canvas.DrawLine(box.Left + Inside, floor, box.Right - Inside, floor, pieces.Line);
    }

    /// <summary>The name of a bar, in two lines when one is not enough and its words fit. A date has only one word: it goes or it does not.</summary>
    private static string[] NameOf(ReportPdfPieces pieces, string name, float width) =>
        pieces.Tiny.MeasureText(name) <= width || !name.Contains(' ', StringComparison.Ordinal) || name.Split(' ').Any(word => pieces.Tiny.MeasureText(word) > width)
            ? [name] : pieces.Tiny.Lines(name, width, 2);

    private static void PaintDistribution(SKCanvas canvas, ReportPdfPieces pieces, IReadOnlyList<ReportPdfBar> bars, SKRect box, float head)
    {
        var left = box.Left + Inside;
        var right = box.Right - Inside;
        var row = Math.Min(TallestRow, (box.Height - head - 3) / bars.Count);
        var shares = bars.Select(bar => bar.Share is null ? "" : " · " + bar.Share).ToArray();
        var figures = bars.Zip(shares, (bar, share) => pieces.Small.MeasureText(bar.Value) + pieces.Small.MeasureText(share)).Max();
        var names = Math.Min(bars.Max(bar => pieces.Small.MeasureText(bar.Label)), Math.Min(box.Width * .42f, right - left - figures - 46));
        var length = right - left - figures - names - Inside * 2;
        for (var index = 0; index < bars.Count; index++)
        {
            var bar = bars[index];
            var top = box.Top + head + row * index;
            var baseline = top + row / 2 + 2.6f;
            if (index > 0) canvas.DrawLine(left, top, right, top, pieces.Line);
            var name = pieces.Small.Lines(bar.Label, names, row >= LineHeight * 2 ? 2 : 1);
            for (var line = 0; line < name.Length; line++)
                pieces.Small.Left(canvas, name[line], left, baseline + (line - (name.Length - 1) / 2f) * LineHeight, pieces.Ink);
            var track = SKRect.Create(left + names + Inside, baseline - 5, length, 5);
            canvas.DrawRoundRect(track, Corner, Corner, pieces.Track);
            if (bar.Size > 0)
            {
                var whole = Math.Max(Corner * 2, track.Width * (float)Math.Min(bar.Size, 1));
                var marked = MarkedOf(bar, whole);
                if (marked > 0) PaintMarked(canvas, pieces, SKRect.Create(track.Left, track.Top, marked, track.Height));
                var from = marked > 0 ? marked + Apart : 0;
                if (marked < whole)
                    canvas.DrawRoundRect(SKRect.Create(track.Left + from, track.Top, whole - from, track.Height), Corner, Corner, bar.Rest ? pieces.Rest : pieces.Bar);
            }

            pieces.Small.Right(canvas, shares[index], right, baseline, pieces.Muted);
            pieces.Small.Right(canvas, bar.Value, right - pieces.Small.MeasureText(shares[index]), baseline, pieces.Ink);
        }
    }
}
