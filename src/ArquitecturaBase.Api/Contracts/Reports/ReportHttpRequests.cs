using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Api.Contracts.Reports;

/// <summary>
/// What is filtered, searched and ordered in a tab of a report: a filter by its id with the options chosen. Without <see cref="Tab"/>, the
/// first one. The filters can be of any of its tabs: each one uses its own.
/// </summary>
public abstract record ReportFilterHttpRequest
{
    public string? Tab { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string?>?>? Filters { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }

    // A filter without a list has nothing chosen; an empty option is a mistake of whoever asks, and the validator says it.
    internal Dictionary<string, IReadOnlyList<string>> ChosenFilters() => (Filters ?? new Dictionary<string, IReadOnlyList<string?>?>())
        .ToDictionary(filter => filter.Key, filter => (IReadOnlyList<string>)[.. (filter.Value ?? []).Select(value => value ?? "")], StringComparer.Ordinal);

    // The search and the options can name a person: they do not go to the logs.
    public sealed override string ToString() => GetType().Name + " { Content = [REDACTED] }";
}

public sealed record SearchReportHttpRequest : ReportFilterHttpRequest
{
    public int? Page { get; init; }
    public int? PageSize { get; init; }

    /// <summary>Reads the data again, even if they were kept a moment ago: «Actualizar».</summary>
    public bool? Refresh { get; init; }
}

/// <summary>A record of the list, by the key of its row, with the filters the list has.</summary>
public sealed record OpenReportRecordHttpRequest : ReportFilterHttpRequest
{
    public required string Record { get; init; }
}

/// <summary>A file of a report with what its screen shows. Without <see cref="Parts"/>, the PDF has all of them; without <see cref="Columns"/>, the ones in sight.</summary>
public record ExportReportHttpRequest : ReportFilterHttpRequest
{
    public required ReportFile File { get; init; }
    public IReadOnlyList<ReportPart>? Parts { get; init; }
    public IReadOnlyList<string>? Columns { get; init; }
    public bool Detail { get; init; }
}

public sealed record PreviewReportHttpRequest : ExportReportHttpRequest
{
    /// <summary>Which sheet of the PDF; without it, the first one.</summary>
    public int? Sheet { get; init; }
}
