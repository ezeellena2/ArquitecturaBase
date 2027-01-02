namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>What a person asked of a report, already checked against its sheet, and for whom it is read.</summary>
public sealed record ReportQuery(Guid UserId, string Culture, TimeZoneInfo Zone, int Limit)
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoFilters = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Which tab is asked for, by its id; null for the first one.</summary>
    public string? Tab { get; init; }

    /// <summary>
    /// For the screen, where touching a total or a bar filters: each one also shows what its own filter leaves out, so that another one
    /// can be chosen. A file has only what matches, because it can go outside.
    /// </summary>
    public bool ForScreen { get; init; }

    /// <summary>
    /// What each record has inside is going to be used: a record that is opened, or a file with a row of each. Without it, a source that
    /// reads it apart can leave it out.
    /// </summary>
    public bool WithDetail { get; init; }

    /// <summary>The person asked to read again: a source that keeps what it read for a while does not use it.</summary>
    public bool Refresh { get; init; }

    /// <summary>What is chosen in each filter, by its id. A filter without anything chosen is not here.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Filters { get; init; } = NoFilters;
    public string? Search { get; init; }

    /// <summary>«field» or «-field»; null for the usual one.</summary>
    public string? Sort { get; init; }

    public IReadOnlyList<string> ValuesOf(string filter) => Filters.GetValueOrDefault(filter) ?? [];

    public override string ToString() => "ReportQuery { Content = [REDACTED] }";
}

/// <summary>
/// The rows of a source and when they are from: now, or when they were read from the other system. A source that filters in its own
/// query stops at <see cref="ReportQuery.Limit"/> plus one, which is enough to know that there are too many.
/// </summary>
public sealed record ReportRows<TRow>(IReadOnlyList<TRow> Rows, DateTime ReadAtUtc)
{
    /// <summary>What was chosen in the filters the source applies, by its id, with the names a person reads.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Names { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The options of those filters, by their id, when the screen of the report offers them. They also name what was chosen.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ReportOption>> Options { get; init; } = new Dictionary<string, IReadOnlyList<ReportOption>>();

    /// <summary>The data belong to another system: each row of the Excel says when it was read.</summary>
    public bool FromOtherSystem { get; init; }

    public override string ToString() => "ReportRows { Content = [REDACTED] }";
}

/// <summary>What a report with several tabs read, once for all of them, and when it is from.</summary>
public sealed record ReportData<TData>(TData Content, DateTime ReadAtUtc)
{
    /// <summary>The data belong to another system: each row of the Excel says when it was read.</summary>
    public bool FromOtherSystem { get; init; }

    public override string ToString() => "ReportData { Content = [REDACTED] }";
}
