namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;
/// <summary>
/// What goes in the Excel: the questions of <paramref name="Columns"/>, the catalog fields of <paramref name="CatalogFields"/> and
/// the result data (RE1-A) of <paramref name="ResultColumns"/>, by their ids <c>&lt;source&gt;.&lt;key&gt;</c>; null is all of them.
/// </summary>
public sealed record FormExportRequest(ListFormRecordsRequest Filter, IReadOnlyList<Guid>? Columns, IReadOnlyList<FormExportCatalogField?>? CatalogFields = null,
    IReadOnlyList<string?>? ResultColumns = null)
{ public override string ToString() => "FormExportRequest { Content = [REDACTED] }"; }
public sealed record FormExportResponse(byte[] Content, string FileName)
{ public override string ToString() => "FormExportResponse { Content = [REDACTED] }"; }
public sealed record FormExportDownloadResponse(Stream Content, string FileName)
{ public override string ToString() => "FormExportDownloadResponse { Content = [REDACTED] }"; }

public sealed record FormWorkbookStreamSheet(IReadOnlyList<string> Headers,
    IAsyncEnumerable<ArquitecturaBase.Domain.Results.Result<FormWorkbookRow>> Rows, string Name, string DateFormat, string DateTimeFormat)
{ public override string ToString() => "FormWorkbookStreamSheet { Content = [REDACTED] }"; }

public sealed record FormWorkbookRow(IReadOnlyList<FormWorkbookCell> Cells, bool GroupStart)
{ public override string ToString() => "FormWorkbookRow { Content = [REDACTED] }"; }
public sealed record FormWorkbookRequest(IReadOnlyList<FormWorkbookSheet> Sheets)
{ public override string ToString() => "FormWorkbookRequest { Content = [REDACTED] }"; }
/// <summary>
/// A sheet of the workbook, in its order: headers, rows and a name Excel accepts that no other sheet has.
/// <paramref name="GroupStarts"/> are the rows where a group starts (a response with a row per item, XL1-A); the date
/// formats are the ones of a date and of a moment without a format of their own.
/// </summary>
public sealed record FormWorkbookSheet(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<FormWorkbookCell>> Rows, string Name,
    IReadOnlyList<int>? GroupStarts = null, string? DateFormat = null, string? DateTimeFormat = null)
{ public override string ToString() => "FormWorkbookSheet { Content = [REDACTED] }"; }
// Format is the cell's Excel number format; without it, the writer uses the one of its kind.
public sealed record FormWorkbookCell(string Kind, object? Value, string? Format = null)
{ public override string ToString() => "FormWorkbookCell { Value = [REDACTED] }"; }

public sealed record FormExportCatalogField(Guid QuestionId, Guid FieldId);
