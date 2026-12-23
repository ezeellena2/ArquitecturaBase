namespace ArquitecturaBase.Application.Models.Reports;

public enum ReportFile
{
    Pdf,
    Excel,
}

/// <summary>
/// The sheet of a report (ADR 0055): what it is called, its columns, what it filters, orders and adds up by and which files it
/// offers, with its texts already in the language of whoever asks. What it does not declare does not exist for that report.
/// </summary>
public sealed record ReportDefinition<TRow>
{
    public required string Title { get; init; }

    /// <summary>What each record is, in lower case: «venta».</summary>
    public required string One { get; init; }

    /// <summary>«ventas».</summary>
    public required string Many { get; init; }

    /// <summary>Whose menu it goes in. Without one, it goes in «Reportes».</summary>
    public ReportArea? Area { get; init; }

    /// <summary>What identifies a record in the list.</summary>
    public required Func<TRow, string> Key { get; init; }

    public required IReadOnlyList<ReportColumn<TRow>> Columns { get; init; }
    public ReportSearch<TRow>? Search { get; init; }
    public IReadOnlyList<ReportFilter<TRow>> Filters { get; init; } = [];

    /// <summary>The order without one chosen, by the id of a column: «-date», from the last one to the first.</summary>
    public string? Sort { get; init; }

    /// <summary>
    /// The fields the source orders by in its own query, when it does. Without them, the report orders by any of its columns.
    /// </summary>
    public IReadOnlyCollection<string>? SourceSorts { get; init; }

    public IReadOnlyList<ReportMeasure<TRow>> Measures { get; init; } = [];
    public IReadOnlyList<ReportTotal<TRow>> Totals { get; init; } = [];
    public IReadOnlyList<ReportChart> Charts { get; init; } = [];
    public ReportDetail<TRow>? Detail { get; init; }
    public IReadOnlyList<ReportFile> Files { get; init; } = [ReportFile.Pdf, ReportFile.Excel];
}

/// <summary>
/// An area of the company, «Comercial», with its emoji: a menu of the side menu, with the reports that name it. If there is already one
/// with that name, they go in that one.
/// </summary>
public sealed record ReportArea(string Name, string Icon);

/// <summary>What a report adds up: the total of an amount, how many records there are. Its title is how a chart calls it: «Ventas».</summary>
public sealed record ReportMeasure<TRow>(string Id, string Title, Func<IReadOnlyList<TRow>, decimal> Of)
{
    public ReportUnit Unit { get; init; } = new(0);

    /// <summary>Whether its parts add up to the whole: a sum does, an average does not and shows no percentages.</summary>
    public bool Adds { get; init; } = true;
}

/// <summary>How a figure is written: its decimals and its sign before («$ ») or after (« t»).</summary>
public sealed record ReportUnit(int Decimals, string Prefix = "", string Suffix = "");

/// <summary>A figure above the table: a measure over all the rows or over the ones that meet <paramref name="Where"/>.</summary>
public sealed record ReportTotal<TRow>(string Title, string Measure, Func<TRow, bool>? Where = null);

/// <summary>A chart: a measure by the options of a filter.</summary>
public sealed record ReportChart(string Filter, string Measure);

/// <summary>What a record has inside, such as the articles of a sale: the Excel can take a row of each.</summary>
public sealed record ReportDetail<TRow>(string One, string Many, IReadOnlyList<ReportColumnInfo> Columns,
    Func<TRow, IReadOnlyList<IReadOnlyList<ReportValue>>> Rows);

public static class ReportDetail
{
    public static ReportDetail<TRow> Of<TRow, TItem>(string one, string many, Func<TRow, IEnumerable<TItem>> items, params ReportColumn<TItem>[] columns) =>
        new(one, many, columns, row => [.. items(row).Select(item => (IReadOnlyList<ReportValue>)[.. columns.Select(column => column.Value(item))])]);
}
