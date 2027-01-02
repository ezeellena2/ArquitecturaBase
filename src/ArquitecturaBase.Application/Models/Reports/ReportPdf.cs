namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>
/// A report ready to be drawn. Every text goes written in its language and every number, calculated: the PDF adds nothing.
/// Without a part (no totals, no charts or a null table) the sheet does not leave its place. <paramref name="PageLabel"/> writes
/// «Página 1 de 3», which only the drawing knows.
/// </summary>
public sealed record ReportPdf(ReportPdfBrand Brand, string Title, string Moment, IReadOnlyList<ReportPdfFilter> Filters,
    IReadOnlyList<ReportPdfTotal> Totals, IReadOnlyList<ReportPdfChart> Charts, ReportPdfTable? Table, Func<int, int, string> PageLabel)
{
    public override string ToString() => "ReportPdf { Content = [REDACTED] }";
}

/// <summary>
/// Whose report it is: the logo of the installation (PNG or JPEG) or its name, the color of the bars and the one of the headers of
/// a table (#RRGGBB). The rest of the colors come from these two.
/// </summary>
public sealed record ReportPdfBrand(string Name, byte[]? Logo, string BarColor, string HeaderColor);

/// <summary>An applied filter with all its values: whoever reads the paper cannot open the list.</summary>
public sealed record ReportPdfFilter(string Name, string Value)
{
    public override string ToString() => "ReportPdfFilter { Content = [REDACTED] }";
}

public sealed record ReportPdfTotal(string Title, string Value, string? Detail)
{
    public override string ToString() => "ReportPdfTotal { Content = [REDACTED] }";
}

/// <summary>A chart: standing bars, one per period in order, or a distribution, one row per option.</summary>
public sealed record ReportPdfChart(string Title, bool ByPeriod, IReadOnlyList<ReportPdfBar> Bars)
{
    /// <summary>How the two parts of its bars are called, when some of it stands out and the bars do not say it already.</summary>
    public ReportLegend? Legend { get; init; }
}

/// <summary>
/// A bar: how long it is against the longest of its chart, from 0 to 1, and its value written. <paramref name="Rest"/> is what is
/// left out of the chart («Otras 12»), in grey.
/// </summary>
public sealed record ReportPdfBar(string Label, double Size, string Value, string? Share = null, bool Rest = false)
{
    /// <summary>How much of the bar stands out, from 0 to 1, from where it starts.</summary>
    public double Marked { get; init; }

    public override string ToString() => "ReportPdfBar { Content = [REDACTED] }";
}

public sealed record ReportPdfTable(IReadOnlyList<ReportPdfColumn> Columns, IReadOnlyList<IReadOnlyList<ReportPdfCell>> Rows)
{
    /// <summary>The row of totals, in bold, which closes the table. Without it there is none.</summary>
    public IReadOnlyList<ReportPdfCell>? Foot { get; init; }

    /// <summary>The fact under it.</summary>
    public string? Note { get; init; }

    public override string ToString() => "ReportPdfTable { Content = [REDACTED] }";
}

public sealed record ReportPdfColumn(string Title, ReportPdfColumnKind Kind = ReportPdfColumnKind.Text, bool Strong = false);

/// <summary>How the values of a column fit in their cell.</summary>
public enum ReportPdfColumnKind
{
    /// <summary>A text, which gives way: it takes the lines it needs.</summary>
    Text,

    /// <summary>A date or a code, which never splits.</summary>
    Whole,

    /// <summary>A number, to the right, which never splits.</summary>
    Number,
}

public readonly record struct ReportPdfCell(string Text, ReportTone Tone = ReportTone.Neutral)
{
    public override string ToString() => "ReportPdfCell { Content = [REDACTED] }";
}

/// <summary>A page of the PDF as an image, drawn by the same engine, to see it before exporting.</summary>
public sealed record ReportPdfPage(byte[] Image, int Page, int Pages);
