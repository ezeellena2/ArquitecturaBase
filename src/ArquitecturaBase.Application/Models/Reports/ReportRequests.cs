using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>What is chosen in the filters of a report, by the id of each one.</summary>
public interface IReportFilterRequest
{
    IReadOnlyDictionary<string, IReadOnlyList<string>> Filters { get; }
    string? Search { get; }
    string? Sort { get; }
}

/// <summary>A page of a report for its screen, with the totals and the charts of everything that matches.</summary>
public sealed record SearchReportRequest(IReadOnlyDictionary<string, IReadOnlyList<string>> Filters) : IReportFilterRequest
{
    public int Page { get; init; } = PagedRequest.DefaultPage;
    public int PageSize { get; init; } = PagedRequest.DefaultPageSize;
    public string? Search { get; init; }
    public string? Sort { get; init; }

    public override string ToString() => "SearchReportRequest { Content = [REDACTED] }";
}

public enum ReportPart
{
    Totals,
    Charts,
    Table,
}

/// <summary>A file of a report: the same filters and the same order that the screen shows, and what goes in it.</summary>
public sealed record ExportReportRequest(ReportFile File, IReadOnlyDictionary<string, IReadOnlyList<string>> Filters) : IReportFilterRequest
{
    public string? Search { get; init; }
    public string? Sort { get; init; }

    /// <summary>What the PDF has. Without the table it is a summary of one sheet.</summary>
    public IReadOnlyList<ReportPart> Parts { get; init; } = [ReportPart.Totals, ReportPart.Charts, ReportPart.Table];

    /// <summary>The columns, by their id and in the order of the report. Null for the ones in sight.</summary>
    public IReadOnlyList<string>? Columns { get; init; }

    /// <summary>In the Excel, a row per what each record has inside instead of one per record.</summary>
    public bool Detail { get; init; }

    public override string ToString() => $"ExportReportRequest {{ File = {File}, Content = [REDACTED] }}";
}
