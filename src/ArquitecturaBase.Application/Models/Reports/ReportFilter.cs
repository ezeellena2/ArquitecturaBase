namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>An option of a filter: what travels and what a person reads.</summary>
public sealed record ReportOption(string Value, string Label)
{
    public override string ToString() => "ReportOption { Content = [REDACTED] }";
}

/// <summary>A filter without its rows: what the bar of the screen needs to draw it.</summary>
/// <param name="Id">Its name in the address and in the request.</param>
/// <param name="Title">«Sucursal».</param>
/// <param name="Any">What it says without anything chosen: «Todas las sucursales».</param>
public record ReportFilterInfo(string Id, string Title, string Any)
{
    /// <summary>It takes several options and any of them is enough (AB-447). Only one when choosing two answers nothing.</summary>
    public bool Several { get; init; } = true;

    /// <summary>In sight on the bar, up to three; the rest go inside «Filtros».</summary>
    public bool Pinned { get; init; }

    /// <summary>How a chart by this filter is named: «por sucursal». Without it, it draws none.</summary>
    public string? By { get; init; }

    /// <summary>Its options are periods in a row: its chart has standing bars, also for the ones without anything.</summary>
    public bool ByPeriod { get; init; }
}

public sealed record ReportFilter<TRow>(string Id, string Title, string Any) : ReportFilterInfo(Id, Title, Any)
{
    /// <summary>
    /// The options of a row, usually one; several when it can have more than one, such as the roles of an account. Null when the
    /// source applies the filter in its own query: then it also gives its options (<see cref="ReportRows{TRow}.Options"/>) or, at
    /// least, names what was chosen (<see cref="ReportRows{TRow}.Names"/>).
    /// </summary>
    public Func<TRow, IEnumerable<ReportOption>>? Of { get; init; }

    /// <summary>Its options in their own order, such as the states of a circuit. Without them, the ones the rows have.</summary>
    public IReadOnlyList<ReportOption>? Options { get; init; }

    /// <summary>
    /// The same, when they depend on the rows, such as every month until the last due date, and on what is chosen, which keeps its name
    /// although no row has it any more. A chart shows all of them, also in zero.
    /// </summary>
    public Func<IReadOnlyList<TRow>, IReadOnlyList<string>, IReadOnlyList<ReportOption>>? OptionsFrom { get; init; }
}

/// <summary>
/// The search of a report: the label of its box and the text of a row where it looks, without accents or case. A null text means
/// that the source searches in its own query.
/// </summary>
public sealed record ReportSearch<TRow>(string Label, Func<TRow, string>? Text = null);
