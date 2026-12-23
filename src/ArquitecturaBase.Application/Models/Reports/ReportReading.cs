namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>A report without its rows: what its screen and the export dialog need before reading anything.</summary>
public sealed record ReportDescription(string Title, string One, string Many, IReadOnlyList<ReportColumnInfo> Columns, string? SearchLabel,
    IReadOnlyList<ReportFilterInfo> Filters, string? Sort, bool HasTotals, bool HasCharts, ReportDetailInfo? Detail, IReadOnlyList<ReportFile> Files)
{
    public ReportArea? Area { get; init; }
}

public sealed record ReportDetailInfo(string One, string Many, IReadOnlyList<ReportColumnInfo> Columns);

/// <summary>
/// What a report answers: every record that matches, in its order, and everything that is calculated from them. The screen, the PDF
/// and the Excel come from the same reading, so their totals cannot differ.
/// </summary>
public sealed record ReportReading(ReportDescription Report, DateTime ReadAtUtc, bool FromOtherSystem, IReadOnlyList<ReportRecord> Records,
    IReadOnlyList<ReportAppliedFilter> Filters, IReadOnlyList<ReportFigure> Totals, IReadOnlyList<ReportSeries> Charts, IReadOnlyList<ReportFilterOptions> Options)
{
    public override string ToString() => "ReportReading { Content = [REDACTED] }";
}

/// <summary>A record with a value per column of the report. <paramref name="Detail"/> gives what it has inside, only when it is asked for.</summary>
public sealed record ReportRecord(string Key, IReadOnlyList<ReportValue> Values, Func<IReadOnlyList<IReadOnlyList<ReportValue>>>? Detail)
{
    public override string ToString() => "ReportRecord { Content = [REDACTED] }";
}

/// <summary>An applied filter with every chosen name, in the order of its list.</summary>
public sealed record ReportAppliedFilter(string Id, string Title, IReadOnlyList<string> Names)
{
    public override string ToString() => "ReportAppliedFilter { Content = [REDACTED] }";
}

/// <summary>A total and over how many records it is.</summary>
public sealed record ReportFigure(string Title, decimal Value, ReportUnit Unit, int Records);

public sealed record ReportSeries(string Filter, string Measure, string Title, bool ByPeriod, ReportUnit Unit, IReadOnlyList<ReportBar> Bars);

/// <summary>
/// A bar of a chart: its option, its value, how long it is against the longest (from 0 to 1) and its share of the whole. The last one
/// can be what did not fit: it has no option and <paramref name="Rest"/> says how many options it adds.
/// </summary>
public sealed record ReportBar(ReportOption? Option, decimal Value, double Size, decimal? Share, int Rest = 0);

public sealed record ReportFilterOptions(string Filter, IReadOnlyList<ReportOption> Options)
{
    public override string ToString() => "ReportFilterOptions { Content = [REDACTED] }";
}
