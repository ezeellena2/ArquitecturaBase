using ArquitecturaBase.Application.Models.Reports;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>The two charts of a report, the same the screen shows: standing bars by period and a distribution, one row per option.</summary>
internal static class ReportPdfCharts
{
    private const float Inside = 8;
    private const float TitleRoom = 21;
    private const float Corner = 1.5f;
    private const float ShortestRow = 16;
    private const float TallestRow = 26;
    private const float LineHeight = 9;

    /// <summary>The height a chart needs; the ones side by side take the tallest.</summary>
    public static float Height(ReportPdfChart chart, float usual) =>
        chart.ByPeriod ? usual : Math.Max(usual, TitleRoom + 3 + chart.Bars.Count * ShortestRow);

    public static void Paint(SKCanvas canvas, ReportPdfPieces pieces, ReportPdfChart chart, SKRect box)
    {
        canvas.DrawRoundRect(box, 3, 3, pieces.Line);
        pieces.SmallStrong.Left(canvas, pieces.SmallStrong.Lines(chart.Title, box.Width - Inside * 2, 1)[0], box.Left + Inside, box.Top + 14, pieces.Ink);
        if (chart.Bars.Count == 0) return;
        if (chart.ByPeriod) PaintPeriods(canvas, pieces, chart.Bars, box);
        else PaintDistribution(canvas, pieces, chart.Bars, box);
    }

    private static void PaintPeriods(SKCanvas canvas, ReportPdfPieces pieces, IReadOnlyList<ReportPdfBar> bars, SKRect box)
    {
        var slot = (box.Width - Inside * 2) / bars.Count;
        var floor = box.Bottom - 19;
        var tallest = box.Height - 58;
        var width = Math.Min(slot * .66f, 26);
        // The value goes over its bar only when every one fits: some with a value and some without would look like missing data.
        var valued = bars.All(bar => bar.Size <= 0 || pieces.Tiny.MeasureText(bar.Value) <= slot - 1);
        for (var index = 0; index < bars.Count; index++)
        {
            var center = box.Left + Inside + slot * (index + .5f);
            var height = Math.Max((float)Math.Clamp(bars[index].Size, 0, 1) * tallest, Corner);
            canvas.DrawRoundRect(center - width / 2, floor - height, width, height, Corner, Corner, bars[index].Size > 0 ? pieces.Bar : pieces.Track);
            if (valued && bars[index].Size > 0) pieces.Tiny.Center(canvas, bars[index].Value, center, floor - height - 3.5f, pieces.Muted);
        }

        // The dates that fit without touching, from the last one, which is the one people look for.
        var limit = float.MaxValue;
        for (var index = bars.Count - 1; index >= 0; index--)
        {
            var label = pieces.Tiny.MeasureText(bars[index].Label);
            var left = Math.Clamp(box.Left + Inside + slot * (index + .5f) - label / 2, box.Left + 4, Math.Max(box.Left + 4, box.Right - 4 - label));
            if (left + label > limit) continue;
            pieces.Tiny.Left(canvas, bars[index].Label, left, floor + 9.5f, pieces.Muted);
            limit = left - 4;
        }

        canvas.DrawLine(box.Left + Inside, floor, box.Right - Inside, floor, pieces.Line);
    }

    private static void PaintDistribution(SKCanvas canvas, ReportPdfPieces pieces, IReadOnlyList<ReportPdfBar> bars, SKRect box)
    {
        var left = box.Left + Inside;
        var right = box.Right - Inside;
        var row = Math.Min(TallestRow, (box.Height - TitleRoom - 3) / bars.Count);
        var shares = bars.Select(bar => bar.Share is null ? "" : " · " + bar.Share).ToArray();
        var figures = bars.Zip(shares, (bar, share) => pieces.Small.MeasureText(bar.Value) + pieces.Small.MeasureText(share)).Max();
        var names = Math.Min(bars.Max(bar => pieces.Small.MeasureText(bar.Label)), Math.Min(box.Width * .42f, right - left - figures - 46));
        var length = right - left - figures - names - Inside * 2;
        for (var index = 0; index < bars.Count; index++)
        {
            var bar = bars[index];
            var top = box.Top + TitleRoom + row * index;
            var baseline = top + row / 2 + 2.6f;
            if (index > 0) canvas.DrawLine(left, top, right, top, pieces.Line);
            var name = pieces.Small.Lines(bar.Label, names, row >= LineHeight * 2 ? 2 : 1);
            for (var line = 0; line < name.Length; line++)
                pieces.Small.Left(canvas, name[line], left, baseline + (line - (name.Length - 1) / 2f) * LineHeight, pieces.Ink);
            var track = SKRect.Create(left + names + Inside, baseline - 5, length, 5);
            canvas.DrawRoundRect(track, Corner, Corner, pieces.Track);
            if (bar.Size > 0)
                canvas.DrawRoundRect(SKRect.Create(track.Left, track.Top, Math.Max(Corner * 2, track.Width * (float)Math.Min(bar.Size, 1)), track.Height),
                    Corner, Corner, bar.Rest ? pieces.Rest : pieces.Bar);
            pieces.Small.Right(canvas, shares[index], right, baseline, pieces.Muted);
            pieces.Small.Right(canvas, bar.Value, right - pieces.Small.MeasureText(shares[index]), baseline, pieces.Ink);
        }
    }
}
