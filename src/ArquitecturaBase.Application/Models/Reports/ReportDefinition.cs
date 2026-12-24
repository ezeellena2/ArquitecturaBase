using ArquitecturaBase.Application.Common.Formatting;

namespace ArquitecturaBase.Application.Models.Reports;

public enum ReportFile
{
    Pdf,
    Excel,
}

/// <summary>
/// The sheet of a report, or of one of its tabs (ADR 0055): what its records are called, its columns, what it filters, orders and adds
/// up by and which files it offers, with its texts already in the language of whoever asks. What it does not declare does not exist.
/// </summary>
public sealed record ReportDefinition<TRow>
{
    public required string Title { get; init; }

    /// <summary>What each record is, in lower case: «venta».</summary>
    public required string One { get; init; }

    /// <summary>«ventas».</summary>
    public required string Many { get; init; }

    /// <summary>What identifies a record in the list.</summary>
    public required Func<TRow, string> Key { get; init; }

    /// <summary>How a record is called when it is opened. Without it, what it is and its first datum: «Venta V-1120».</summary>
    public Func<TRow, string>? Name { get; init; }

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

    /// <summary>
    /// The records the table and the files list, when they are not all. The others still count in the totals and in the charts, so
    /// <see cref="Note"/> has to say it.
    /// </summary>
    public Func<TRow, bool>? Listed { get; init; }

    /// <summary>A fact under the table, from everything that matches: «3 ventas de menos de $ 1 suman $ 2 y no se listan».</summary>
    public Func<IReadOnlyList<TRow>, string?>? Note { get; init; }

    /// <summary>What the table says when there is nothing at all, instead of «Todavía no hay ventas».</summary>
    public string? Empty { get; init; }
    public IReadOnlyList<ReportFile> Files { get; init; } = [ReportFile.Pdf, ReportFile.Excel];
}

/// <summary>
/// An area of the company, «Comercial», with its emoji: a menu of the side menu, with the reports that name it. If there is already one
/// with that name, they go in that one. Every report is in one: there is no menu of reports.
/// </summary>
public sealed record ReportArea(string Name, string Icon);

/// <summary>What a report adds up: the total of an amount, how many records there are. Its title is how a chart calls it: «Ventas».</summary>
public sealed record ReportMeasure<TRow>(string Id, string Title, Func<IReadOnlyList<TRow>, decimal> Of)
{
    public ReportUnit Unit { get; init; } = new(0);

    /// <summary>Whether its parts add up to the whole: a sum does, an average does not and shows no percentages.</summary>
    public bool Adds { get; init; } = true;

    /// <summary>Its value over some rows. Over none it is zero, whatever it measures: an average of nothing is not a number.</summary>
    public decimal Over(IReadOnlyList<TRow> rows) => rows.Count == 0 ? 0 : Of(rows);
}

/// <summary>How a figure is written: its decimals and its sign before («$ ») or after (« t»).</summary>
public sealed record ReportUnit(int Decimals, string Prefix = "", string Suffix = "")
{
    /// <summary>«$ 1.210», also for the texts of a sheet that say an amount.</summary>
    public string Write(decimal value, string culture) => Prefix + DisplayNumbers.Number(value, culture, Decimals, Decimals) + Suffix;
}

/// <summary>A figure above the table: a measure over all the rows or over the ones that meet <paramref name="Where"/>.</summary>
public sealed record ReportTotal<TRow>(string Title, string Measure, Func<TRow, bool>? Where = null)
{
    /// <summary>It is the one of an option of a filter, instead of <see cref="Where"/>: touching it on the screen leaves only that one.</summary>
    public ReportChoice? Choice { get; init; }

    /// <summary>What it says under the figure, from everything that matches, instead of how many records it adds up.</summary>
    public Func<IReadOnlyList<TRow>, string?>? Detail { get; init; }
}

/// <summary>An option of a filter, by its id and its value. The filter has to say where it looks (<see cref="ReportFilter{TRow}.Of"/>).</summary>
public sealed record ReportChoice(string Filter, string Option);

/// <summary>A chart: a measure by the options of a filter. Touching a bar on the screen leaves only its option.</summary>
public sealed record ReportChart(string Filter, string Measure)
{
    /// <summary>The part of each bar that stands out, such as what is overdue.</summary>
    public ReportHighlight? Highlight { get; init; }
}

/// <summary>
/// What stands out in the bars of a chart: the rows with an option of a filter with a list of its own, whose name goes in the legend
/// beside <paramref name="Rest"/>, which is how the other part is called. Without it there is no legend: the bars already say it.
/// </summary>
public sealed record ReportHighlight(string Filter, string Option, string? Rest = null);

/// <summary>What a record has inside, such as the articles of a sale: they are seen when it is opened and the Excel can take a row of each.</summary>
public sealed record ReportDetail<TRow>(string One, string Many, IReadOnlyList<ReportColumnInfo> Columns,
    Func<TRow, IReadOnlyList<IReadOnlyList<ReportValue>>> Rows);

public static class ReportDetail
{
    public static ReportDetail<TRow> Of<TRow, TItem>(string one, string many, Func<TRow, IEnumerable<TItem>> items, params ReportColumn<TItem>[] columns) =>
        new(one, many, columns, row => [.. items(row).Select(item => (IReadOnlyList<ReportValue>)[.. columns.Select(column => column.Value(item))])]);
}
