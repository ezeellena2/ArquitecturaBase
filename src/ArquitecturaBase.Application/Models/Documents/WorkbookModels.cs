using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Models.Documents;

/// <summary>A workbook held in memory, with its sheets in order.</summary>
public sealed record WorkbookRequest(IReadOnlyList<WorkbookSheet> Sheets)
{
    public override string ToString() => "WorkbookRequest { Content = [REDACTED] }";
}

/// <summary>
/// A sheet of the workbook, in its order: headers, rows and a name Excel accepts that no other sheet has.
/// <paramref name="GroupStarts"/> are the rows where a group starts (a response with a row per item, XL1-A); the date
/// formats are the ones of a date and of a moment without a format of their own.
/// </summary>
public sealed record WorkbookSheet(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<WorkbookCell>> Rows, string Name,
    IReadOnlyList<int>? GroupStarts = null, string? DateFormat = null, string? DateTimeFormat = null)
{
    public override string ToString() => "WorkbookSheet { Content = [REDACTED] }";
}

/// <summary>A sheet whose rows are written as they are read, for an export that grows with its results.</summary>
public sealed record WorkbookStreamSheet(IReadOnlyList<string> Headers, IAsyncEnumerable<Result<WorkbookRow>> Rows, string Name,
    string DateFormat, string DateTimeFormat)
{
    /// <summary>The dates to the left, as a text, so they do not touch the column that follows.</summary>
    public bool DatesToTheLeft { get; init; }

    public override string ToString() => "WorkbookStreamSheet { Content = [REDACTED] }";
}

public sealed record WorkbookRow(IReadOnlyList<WorkbookCell> Cells, bool GroupStart)
{
    public override string ToString() => "WorkbookRow { Content = [REDACTED] }";
}

/// <summary>
/// A typed cell: its kind («text», «integer», «decimal», «boolean», «date» or «dateTime») and its value. <paramref name="Format"/> is
/// the Excel number format of this cell; without it, the writer uses the one of its kind.
/// </summary>
public sealed record WorkbookCell(string Kind, object? Value, string? Format = null)
{
    public override string ToString() => "WorkbookCell { Value = [REDACTED] }";
}
