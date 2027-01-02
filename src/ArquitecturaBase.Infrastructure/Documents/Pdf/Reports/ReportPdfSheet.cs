using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>
/// The sheet a table needs and the width of each of its columns. An A4 standing while its columns fit without squeezing, the same
/// one lying down when they do not, and a larger one in the same proportion when that is not enough: it still prints whole on an A4.
/// A number, a date and a code never split; the texts give way.
/// </summary>
internal sealed record ReportPdfSheet(float Width, float Height, float Margin, float[] Columns)
{
    /// <summary>Between a column's line and its text, on each side.</summary>
    public const float Padding = 5;

    private const float ShortSide = 595.276f;
    private const float LongSide = 841.89f;

    // From this width on, a text counts as a note: it takes what the rest leaves and as many lines as it needs.
    private const float LongText = 220;

    // A longer word, such as an address of the web, splits: it cannot decide the size of the sheet.
    private const float LongWord = 130;

    public float Usable => Width - Margin * 2;
    public bool Standing => Height > Width;

    public static ReportPdfSheet Of(ReportPdfTable? table, Func<string, bool, float> measure)
    {
        var standing = new ReportPdfSheet(ShortSide, LongSide, 42, []);
        if (table is null) return standing;
        var lying = new ReportPdfSheet(LongSide, ShortSide, 36, []);
        var needs = table.Columns.Select((column, index) => Need.Of(column, table.Rows.Select(row => row[index].Text), table.Foot?[index].Text ?? "", measure)).ToArray();
        var easy = needs.Sum(need => need.Easy);
        if (easy <= standing.Usable) return standing with { Columns = Share(needs, standing.Usable) };
        if (easy <= lying.Usable || needs.Sum(need => need.Least) <= lying.Usable) return lying with { Columns = Share(needs, lying.Usable) };
        var factor = (easy + lying.Margin * 2) / LongSide;
        return new(LongSide * factor, ShortSide * factor, lying.Margin, Share(needs, easy));
    }

    private static float[] Share(Need[] needs, float usable)
    {
        // With room for it, the title of a column goes in one line.
        var wanted = needs.Select(need => need.Titled).ToArray();
        if (wanted.Sum() > usable) wanted = [.. needs.Select(need => need.Full)];
        var left = usable - wanted.Sum();
        if (left >= 0)
        {
            var notes = needs.Count(need => need.Note);
            return [.. wanted.Select((width, index) => notes == 0 ? width + left / needs.Length : needs[index].Note ? width + left / notes : width)];
        }

        var gives = wanted.Zip(needs, (width, need) => width - need.Least).ToArray();
        var total = gives.Sum();
        return [.. wanted.Select((width, index) => width + left * gives[index] / total)];
    }

    /// <summary>
    /// What a column asks for, with its padding: the least it can take, what it takes without squeezing (a text in about two lines),
    /// all of it, and all of it with its title in one line.
    /// </summary>
    private sealed record Need(float Least, float Easy, float Full, float Titled, bool Note)
    {
        private const float Sides = Padding * 2;

        public static Need Of(ReportPdfColumn column, IEnumerable<string> values, string total, Func<string, bool, float> measure)
        {
            var texts = values.Distinct(StringComparer.Ordinal).ToArray();
            var widest = texts.Select(text => measure(text, column.Strong)).Append(measure(total, true)).Max();
            var title = Words(column.Title).Max(word => measure(word, true));
            var least = Math.Max(title, column.Kind != ReportPdfColumnKind.Text ? widest
                : texts.SelectMany(Words).Distinct(StringComparer.Ordinal).Select(word => Math.Min(LongWord, measure(word, column.Strong))).DefaultIfEmpty().Max());
            var note = column.Kind == ReportPdfColumnKind.Text && widest > LongText;
            var full = Math.Max(least, note ? LongText : widest);
            return new(least + Sides, Math.Max(least, full * .55f) + Sides, full + Sides, Math.Max(full, measure(column.Title, true)) + Sides, note);
        }

        private static string[] Words(string text) => text.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words ? words : [""];
    }
}
