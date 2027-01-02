using ArquitecturaBase.Application.Models.Reports;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>
/// Where everything of a report goes, as on its screen (XP1-A): the totals and the charts above and the table under them, which goes
/// on in as many sheets as it needs with its header repeated. It decides once; painting a sheet only draws what it decided.
/// </summary>
internal sealed class ReportPdfLayout
{
    private const float LineHeight = 9.6f;
    private const float RowRoom = 7.4f;
    private const float Gap = 8;
    private const float CardInside = 8;
    private const float ChartHeight = 180;
    private const float StackedCardWidth = 176;
    private const float StackedCardHeight = 41;
    private const float StackedCardGap = 6;
    private const int StackedCards = 4;
    private const float NoteRoom = 5;

    // Between the last row of a full sheet and the number of the page there is room for a line.
    private const float UnderFloor = 14;

    private readonly ReportPdf report;
    private readonly ReportPdfPieces pieces;
    private readonly ReportPdfSheet sheet;
    private readonly CancellationToken cancellationToken;
    private readonly List<List<Action<SKCanvas>>> pages = [];
    private readonly Dictionary<string, float> measured = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> measuredStrong = new(StringComparer.Ordinal);
    private float y;

    public ReportPdfLayout(ReportPdf report, ReportPdfPieces pieces, CancellationToken cancellationToken)
    {
        this.report = report;
        this.pieces = pieces;
        this.cancellationToken = cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        sheet = ReportPdfSheet.Of(report.Table, Measure);
        NewPage();
        WriteTitle();
        WriteFilters();
        WriteSummary();
        if (report.Table is { } table) WriteTable(table);
    }

    public float Width => sheet.Width;
    public float Height => sheet.Height;
    public int Pages => pages.Count;

    private float Left => sheet.Margin;
    private float Right => sheet.Width - sheet.Margin;
    private float Floor => sheet.Height - 44;

    /// <summary>Under the brand, where the content of a sheet starts.</summary>
    private float Ceiling => sheet.Margin + 24;

    public void Paint(SKCanvas canvas, int page)
    {
        foreach (var draw in pages[page - 1]) draw(canvas);
        pieces.Small.Right(canvas, report.PageLabel(page, Pages), Right, Height - 26, pieces.Muted);
    }

    // A report repeats its texts (a state, a branch, a customer): each one is measured once.
    private float Measure(string text, bool strong)
    {
        var known = strong ? measuredStrong : measured;
        if (!known.TryGetValue(text, out var width)) known.Add(text, width = (strong ? pieces.SmallStrong : pieces.Small).MeasureText(text));
        return width;
    }

    private void Draw(Action<SKCanvas> draw) => pages[^1].Add(draw);

    private void NewPage()
    {
        pages.Add([]);
        var baseline = sheet.Margin + 4;
        var first = pages.Count == 1;
        Draw(canvas =>
        {
            var brand = PaintBrand(canvas, baseline);
            var moment = first ? report.Moment : report.Title + " · " + report.Moment;
            pieces.Small.Right(canvas, pieces.Small.Lines(moment, Right - brand - 20, 1)[0], Right, baseline, pieces.Muted);
        });
        y = Ceiling;
    }

    /// <summary>The logo of the installation, with its name beside it when it is not wide (LG3-C), or its name. Returns where it ends.</summary>
    private float PaintBrand(SKCanvas canvas, float baseline)
    {
        const float height = 20;
        const float widest = 150;
        const float wide = 2;
        var x = Left;
        if (pieces.Logo is { } logo)
        {
            var ratio = (float)logo.Width / logo.Height;
            var width = Math.Min(widest, height * ratio);
            canvas.DrawImage(logo, SKRect.Create(x, baseline - 3.5f - width / ratio / 2, width, width / ratio),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            x += width + 7;
            if (ratio >= wide) return x;
        }

        var name = pieces.Name.Lines(report.Brand.Name, (Right - x) * .6f, 1)[0];
        pieces.Name.Left(canvas, name, x, baseline, pieces.Ink);
        return x + pieces.Name.MeasureText(name);
    }

    private void WriteTitle()
    {
        foreach (var line in pieces.Title.Lines(report.Title, sheet.Usable))
        {
            var baseline = y + 17;
            Draw(canvas => pieces.Title.Left(canvas, line, Left, baseline, pieces.Ink));
            y += 24;
        }

        y += 7;
    }

    // The filters go whole, one under the other: whoever reads the paper cannot open the list.
    private void WriteFilters()
    {
        foreach (var filter in report.Filters)
        {
            string? name = filter.Name + ":";
            var indent = pieces.Body.MeasureText(name) + 3;
            if (indent > sheet.Usable / 2)
            {
                // A name that takes half of the line leaves its values for the lines under it.
                foreach (var line in pieces.Body.Lines(name, sheet.Usable)) WriteFilterLine(line, "", 0);
                (name, indent) = (null, 0);
            }

            foreach (var line in pieces.Body.Lines(filter.Value, sheet.Usable - indent))
            {
                WriteFilterLine(name, line, indent);
                name = null;
            }
        }

        y += 3;
    }

    private void WriteFilterLine(string? name, string value, float indent)
    {
        if (y > Floor) NewPage();
        var baseline = y;
        Draw(canvas =>
        {
            if (name is not null) pieces.Body.Left(canvas, name, Left, baseline, pieces.Muted);
            pieces.Body.Left(canvas, value, Left + indent, baseline, pieces.Ink);
        });
        y += 12.5f;
    }

    private void WriteSummary()
    {
        var charts = report.Charts;
        if (!sheet.Standing && report.Totals.Count is > 0 and <= StackedCards && charts.Count > 0)
        {
            // Lying down there is width to spare and little height: the totals go beside the first charts.
            var beside = charts.Take(2).ToArray();
            WriteCharts(beside, Left + StackedCardWidth + Gap, top =>
            {
                for (var index = 0; index < report.Totals.Count; index++)
                    WriteStackedCard(report.Totals[index], top + index * (StackedCardHeight + StackedCardGap));
            });
            charts = [.. charts.Skip(beside.Length)];
        }
        else
        {
            WriteCards();
        }

        foreach (var pair in charts.Chunk(2)) WriteCharts(pair, Left, null);
    }

    private void WriteCards()
    {
        var perRow = sheet.Standing ? 4 : Math.Clamp(report.Totals.Count, 4, 6);
        var width = (sheet.Usable - Gap * (perRow - 1)) / perRow;
        var inside = width - CardInside * 2;
        foreach (var totals in report.Totals.Chunk(perRow))
        {
            var cards = totals.Select(total => (Title: pieces.Small.Lines(total.Title, inside, 2), total.Value,
                Detail: total.Detail is null ? [] : pieces.Small.Lines(total.Detail, inside, 2))).ToArray();
            var titles = cards.Max(card => card.Title.Length);
            var height = 31.8f + titles * LineHeight + cards.Max(card => card.Detail.Length) * LineHeight;
            Ensure(height);
            for (var index = 0; index < cards.Length; index++)
            {
                var (card, x, top) = (cards[index], Left + index * (width + Gap), y);
                Draw(canvas =>
                {
                    canvas.DrawRoundRect(x, top, width, height, 3, 3, pieces.Line);
                    for (var line = 0; line < card.Title.Length; line++)
                        pieces.Small.Left(canvas, card.Title[line], x + CardInside, top + 14 + line * LineHeight, pieces.Muted);
                    var value = top + 20.4f + titles * LineHeight;
                    pieces.Figures.Fitting(card.Value, inside).Left(canvas, card.Value, x + CardInside, value, pieces.Ink);
                    for (var line = 0; line < card.Detail.Length; line++)
                        pieces.Small.Left(canvas, card.Detail[line], x + CardInside, value + 13 + line * LineHeight, pieces.Muted);
                });
            }

            y += height + Gap;
        }
    }

    private void WriteStackedCard(ReportPdfTotal total, float top) => Draw(canvas =>
    {
        const float inside = StackedCardWidth - CardInside * 2;
        var right = Left + StackedCardWidth - CardInside;
        canvas.DrawRoundRect(Left, top, StackedCardWidth, StackedCardHeight, 3, 3, pieces.Line);
        var title = pieces.Small.Lines(total.Title, inside, 1)[0];
        pieces.Small.Left(canvas, title, Left + CardInside, top + 13, pieces.Muted);
        var figure = pieces.CompactFigures.Fitting(total.Value, inside);
        figure.Left(canvas, total.Value, Left + CardInside, top + 28.5f, pieces.Ink);
        if (total.Detail is null) return;
        // The detail goes beside the title, or beside the figure when the title takes the line.
        var beside = inside - pieces.Small.MeasureText(title) - 6;
        var fits = pieces.Small.MeasureText(total.Detail) <= beside;
        var room = fits ? beside : Math.Max(20, inside - figure.MeasureText(total.Value) - 6);
        pieces.Small.Right(canvas, pieces.Small.Lines(total.Detail, room, 1)[0], right, top + (fits ? 13 : 28.5f), pieces.Muted);
    });

    private void WriteCharts(ReportPdfChart[] charts, float left, Action<float>? beside)
    {
        var width = (Right - left - Gap * (charts.Length - 1)) / charts.Length;
        var usual = beside is null ? ChartHeight : StackedCards * (StackedCardHeight + StackedCardGap) - StackedCardGap;
        var height = charts.Max(chart => ReportPdfCharts.Height(pieces, chart, width, usual));
        Ensure(height);
        beside?.Invoke(y);
        for (var index = 0; index < charts.Length; index++)
        {
            var (chart, box) = (charts[index], SKRect.Create(left + index * (width + Gap), y, width, height));
            Draw(canvas => ReportPdfCharts.Paint(canvas, pieces, chart, box));
        }

        y += height + Gap;
    }

    private void Ensure(float height)
    {
        if (y + height > Floor && y > Ceiling) NewPage();
    }

    private void WriteTable(ReportPdfTable table)
    {
        var inside = sheet.Columns.Select(width => width - ReportPdfSheet.Padding * 2).ToArray();
        var titles = table.Columns.Select((column, index) => pieces.SmallStrong.Lines(column.Title, inside[index])).ToArray();
        var header = RowHeight(titles.Max(lines => lines.Length));
        if (report.Totals.Count > 0 || report.Charts.Count > 0) y += Gap / 2;
        // The header never stays alone at the foot of a sheet.
        Ensure(header + (table.Rows.Count == 0 ? 0 : Math.Min(RowHeight(CellsOf(table, 0, inside).Max(lines => lines.Length)), Floor - Ceiling - header)));
        var slice = StartSlice(table, titles, header);
        for (var index = 0; index < table.Rows.Count + (table.Foot is null ? 0 : 1); index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cells = CellsOf(table, index, inside);
            var count = cells.Max(lines => lines.Length);
            // A whole row moves to the next sheet; one longer than a sheet goes on there line by line.
            if (y + RowHeight(count) > Floor && RowHeight(count) <= Floor - Ceiling - header) NextSlice();
            for (var from = 0; from < count;)
            {
                var fits = Math.Min(count - from, (int)((Floor - y - RowRoom) / LineHeight));
                if (fits <= 0)
                {
                    NextSlice();
                    continue;
                }

                slice.Rows.Add(new(index, cells, from, fits, y));
                y += RowHeight(fits);
                from += fits;
            }
        }

        slice.Bottom = y;
        if (table.Note is { } note) WriteNote(note);

        void NextSlice()
        {
            slice.Bottom = y;
            NewPage();
            slice = StartSlice(table, titles, header);
        }
    }

    private void WriteNote(string note)
    {
        y += NoteRoom;
        foreach (var line in pieces.Small.Lines(note, sheet.Usable))
        {
            if (y + LineHeight > Floor + UnderFloor) NewPage();
            var baseline = y + 7;
            Draw(canvas => pieces.Small.Left(canvas, line, Left, baseline, pieces.Muted));
            y += LineHeight;
        }
    }

    private static float RowHeight(int lines) => RowRoom + lines * LineHeight;

    // The row of totals goes after the last record.
    private static bool IsFoot(ReportPdfTable table, int row) => row == table.Rows.Count;
    private static IReadOnlyList<ReportPdfCell> RowOf(ReportPdfTable table, int row) => IsFoot(table, row) ? table.Foot! : table.Rows[row];

    private string[][] CellsOf(ReportPdfTable table, int row, float[] inside) => [.. RowOf(table, row).Select((cell, column) =>
    {
        var strong = table.Columns[column].Strong || IsFoot(table, row);
        return Measure(cell.Text, strong) <= inside[column] + .1f && !cell.Text.Contains('\n', StringComparison.Ordinal) ? new[] { cell.Text }
            : (strong ? pieces.SmallStrong : pieces.Small).Lines(cell.Text, inside[column]);
    })];

    private Slice StartSlice(ReportPdfTable table, string[][] titles, float header)
    {
        var slice = new Slice(y);
        y += header;
        Draw(canvas => PaintSlice(canvas, table, titles, header, slice));
        return slice;
    }

    private void PaintSlice(SKCanvas canvas, ReportPdfTable table, string[][] titles, float header, Slice slice)
    {
        // Only the two corners above are round: the header is the top of the frame.
        canvas.Save();
        canvas.ClipRect(SKRect.Create(Left, slice.Top, sheet.Usable, header));
        canvas.DrawRoundRect(Left, slice.Top, sheet.Usable, header + 6, 3, 3, pieces.Header);
        canvas.Restore();
        PaintCells(canvas, table, titles, 0, titles.Max(lines => lines.Length), slice.Top, _ => pieces.HeaderInk, strong: true);
        foreach (var row in slice.Rows)
        {
            if (row.Top > slice.Top + header) canvas.DrawLine(Left, row.Top, Right, row.Top, pieces.Line);
            PaintCells(canvas, table, row.Cells, row.From, row.Count, row.Top, column => pieces.Of(RowOf(table, row.Index)[column].Tone), strong: IsFoot(table, row.Index));
        }

        var x = Left;
        foreach (var width in sheet.Columns.SkipLast(1)) canvas.DrawLine(x += width, slice.Top, x, slice.Bottom, pieces.Line);
        canvas.DrawRoundRect(Left, slice.Top, sheet.Usable, slice.Bottom - slice.Top, 3, 3, pieces.Line);
    }

    private void PaintCells(SKCanvas canvas, ReportPdfTable table, string[][] cells, int from, int count, float top, Func<int, SKPaint> paint, bool strong)
    {
        var x = Left;
        for (var column = 0; column < cells.Length; column++)
        {
            var letter = strong || table.Columns[column].Strong ? pieces.SmallStrong : pieces.Small;
            for (var line = 0; line < count && from + line < cells[column].Length; line++)
            {
                var baseline = top + 10.6f + line * LineHeight;
                if (table.Columns[column].Kind == ReportPdfColumnKind.Number)
                    letter.Right(canvas, cells[column][from + line], x + sheet.Columns[column] - ReportPdfSheet.Padding, baseline, paint(column));
                else
                    letter.Left(canvas, cells[column][from + line], x + ReportPdfSheet.Padding, baseline, paint(column));
            }

            x += sheet.Columns[column];
        }
    }

    /// <summary>The part of the table that goes on a sheet.</summary>
    private sealed class Slice(float top)
    {
        public float Top { get; } = top;
        public float Bottom { get; set; } = top;
        public List<Row> Rows { get; } = [];
    }

    /// <summary>A row on a sheet, or the lines of it that fit there.</summary>
    private sealed record Row(int Index, string[][] Cells, int From, int Count, float Top);
}
