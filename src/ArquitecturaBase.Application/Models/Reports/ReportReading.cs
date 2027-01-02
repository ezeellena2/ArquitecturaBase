namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>
/// A report without its rows: how it is called, whose menu it goes in and its tabs, in their order. One without tabs has a single
/// one, <see cref="OnlyTab"/>, that the screen does not draw.
/// </summary>
public sealed record ReportDescription(string Title, ReportArea Area, IReadOnlyList<ReportTabDescription> Tabs)
{
    public const string OnlyTab = "main";
}

/// <summary>
/// A tab without its rows: what its screen and the export dialog need before reading anything. <paramref name="Name"/> is what the tab
/// says («A cobrar») and <paramref name="Title"/> what its records are («Facturas a cobrar»).
/// </summary>
public sealed record ReportTabDescription(string Id, string Name, string Title, string One, string Many, IReadOnlyList<ReportColumnInfo> Columns, string? SearchLabel,
    IReadOnlyList<ReportFilterInfo> Filters, string? Sort, int Totals, IReadOnlyList<ReportChartInfo> Charts, ReportDetailInfo? Detail, IReadOnlyList<ReportFile> Files, string? Empty);

public sealed record ReportDetailInfo(string One, string Many, IReadOnlyList<ReportColumnInfo> Columns);

/// <summary>A chart without its bars: «Ventas por mes ($)».</summary>
public sealed record ReportChartInfo(string Filter, string Measure, string Title, bool ByPeriod, ReportLegend? Legend);

/// <summary>The names of the two parts of a bar: what stands out and the rest.</summary>
public sealed record ReportLegend(string Marked, string Rest);

/// <summary>
/// What a tab of a report answers: every record it lists, in its order, and everything that is calculated from what matches. The
/// screen, the PDF and the Excel come from the same reading, so their totals cannot differ.
/// </summary>
public sealed record ReportReading(ReportDescription Report, ReportTabDescription Tab, DateTime ReadAtUtc, bool FromOtherSystem, IReadOnlyList<ReportRecord> Records,
    IReadOnlyList<ReportAppliedFilter> Filters, IReadOnlyList<ReportFigure> Totals, IReadOnlyList<ReportSeries> Charts, IReadOnlyList<ReportFilterOptions> Options)
{
    /// <summary>The fact under the table, when there is one.</summary>
    public string? Note { get; init; }

    /// <summary>What each column adds up over every listed record, not only a page, and null in the ones that do not. Without any, there is no row of totals.</summary>
    public IReadOnlyList<decimal?>? Foot { get; init; }

    /// <summary>How many records the tabs that say it list, by their id: each one with its own filters.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();

    public override string ToString() => "ReportReading { Content = [REDACTED] }";
}

/// <summary>
/// A record with a value per column of the report. <paramref name="Name"/> is how it is called when it is opened, if its sheet says it, and
/// <paramref name="Detail"/> gives what it has inside, only when it is asked for.
/// </summary>
public sealed record ReportRecord(string Key, string? Name, IReadOnlyList<ReportValue> Values, Func<IReadOnlyList<IReadOnlyList<ReportValue>>>? Detail)
{
    public override string ToString() => "ReportRecord { Content = [REDACTED] }";
}

/// <summary>An applied filter with every chosen name, in the order of its list.</summary>
public sealed record ReportAppliedFilter(string Id, string Title, IReadOnlyList<string> Names)
{
    public override string ToString() => "ReportAppliedFilter { Content = [REDACTED] }";
}

/// <summary>
/// A total and over how many records it is, unless it says something else (<paramref name="Detail"/>). With <paramref name="Choice"/>,
/// touching it filters.
/// </summary>
public sealed record ReportFigure(string Title, decimal Value, ReportUnit Unit, int Records, ReportChoice? Choice = null, string? Detail = null);

public sealed record ReportSeries(ReportChartInfo Chart, ReportUnit Unit, IReadOnlyList<ReportBar> Bars);

/// <summary>
/// A bar of a chart: its option, its value, how long it is against the longest (from 0 to 1) and its share of the whole. The last one
/// can be what did not fit: it has no option and <paramref name="Rest"/> says how many options it adds. <paramref name="Marked"/> is how
/// much of its value stands out.
/// </summary>
public sealed record ReportBar(ReportOption? Option, decimal Value, double Size, decimal? Share, int Rest = 0, decimal Marked = 0);

public sealed record ReportFilterOptions(string Filter, IReadOnlyList<ReportOption> Options)
{
    public override string ToString() => "ReportFilterOptions { Content = [REDACTED] }";
}
