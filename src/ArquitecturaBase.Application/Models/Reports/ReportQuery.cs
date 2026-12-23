namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>What a person asked of a report, already checked against its sheet, and for whom it is read.</summary>
public sealed record ReportQuery(Guid UserId, string Culture, TimeZoneInfo Zone, int Limit)
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoFilters = new Dictionary<string, IReadOnlyList<string>>();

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

    /// <summary>The data belong to another system: each row of the Excel says when it was read.</summary>
    public bool FromOtherSystem { get; init; }

    public override string ToString() => "ReportRows { Content = [REDACTED] }";
}
