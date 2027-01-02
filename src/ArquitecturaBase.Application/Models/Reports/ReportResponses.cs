using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>A report that the account can see, for the menu: how it is called and its area, in the language of whoever asks.</summary>
public sealed record ReportListItemResponse(string Key, string Title, ReportArea Area);

/// <summary>
/// The sheet of a report for the screen and for the export dialog, with its texts in the language of whoever asks. One without tabs has a
/// single one, which the screen does not draw.
/// </summary>
public sealed record ReportResponse(string Key, string Title, IReadOnlyList<ReportTabResponse> Tabs, bool CanExport, int MaximumRecords);

/// <summary>A tab before reading any of its rows, with how many totals it has and its charts, so that the screen keeps their place.</summary>
public sealed record ReportTabResponse(string Id, string Name, string Title, string One, string Many, IReadOnlyList<ReportColumnResponse> Columns, string? SearchLabel,
    IReadOnlyList<ReportFilterResponse> Filters, string? Sort, int Totals, IReadOnlyList<ReportChartInfo> Charts, ReportDetailResponse? Detail, IReadOnlyList<ReportFile> Files,
    string? Empty);

public sealed record ReportColumnResponse(string Id, string Title, ReportColumnType Type, bool Strong, bool Hidden, ReportOrderTexts? OrderTexts);

public sealed record ReportFilterResponse(string Id, string Title, string Any, bool Several, bool Pinned);

public sealed record ReportDetailResponse(string One, string Many);

/// <summary>
/// What the screen of a tab shows. Everything comes written: the same texts go in the PDF. <paramref name="Counts"/> has how many records
/// the tabs that say it have and <paramref name="Foot"/>, a cell per column in sight with the total of every record, when some column adds up.
/// </summary>
public sealed record ReportSearchResponse(PagedResult<ReportRowResponse> Page, IReadOnlyList<ReportTotalResponse> Totals, IReadOnlyList<ReportChartResponse> Charts,
    IReadOnlyList<ReportFilterOptionsResponse> Options, string? Note, IReadOnlyList<ReportTabCountResponse> Counts, string DataFrom,
    IReadOnlyList<ReportCellResponse>? Foot);

public sealed record ReportTabCountResponse(string Tab, int Records);

/// <summary>A row with a cell per column in sight, in their order.</summary>
public sealed record ReportRowResponse(string Key, IReadOnlyList<ReportCellResponse> Cells);

/// <summary>A null text is a datum the record does not have, when its column has no words for it.</summary>
public sealed record ReportCellResponse(string? Text, ReportTone Tone);

/// <summary>With <paramref name="Choice"/>, touching it leaves only that option of the filter.</summary>
public sealed record ReportTotalResponse(string Title, string Value, string Detail, ReportChoice? Choice = null);

public sealed record ReportChartResponse(string Filter, string Measure, string Title, bool ByPeriod, ReportLegend? Legend, IReadOnlyList<ReportBarResponse> Bars);

/// <summary>
/// A bar: the option it draws (null for what is left out, «Otras 4 opciones»), its value for the drawing, the brief text over it,
/// the exact one, its share of the whole and the part of it that stands out, if there is any.
/// </summary>
public sealed record ReportBarResponse(string? Option, string Label, decimal Value, string Brief, string Exact, string? Share, ReportMarkResponse? Marked = null);

public sealed record ReportMarkResponse(decimal Value, string Exact);

/// <summary>
/// An opened record: how it is called, its state, the rest of its data, also the ones the table leaves out, and what it has inside. Its
/// numbers have all their decimals.
/// </summary>
public sealed record ReportRecordResponse(string Title, ReportCellResponse? State, IReadOnlyList<ReportDatumResponse> Data, ReportInsideResponse? Inside);

public sealed record ReportDatumResponse(string Title, ReportCellResponse Value);

/// <summary>What a record has inside, with its title («Artículos (3)») and a row of each.</summary>
public sealed record ReportInsideResponse(string Title, IReadOnlyList<ReportRowsColumnResponse> Columns, IReadOnlyList<IReadOnlyList<ReportCellResponse>> Rows);

public sealed record ReportFilterOptionsResponse(string Filter, IReadOnlyList<ReportOption> Options);

/// <summary>What a file will have, before exporting it: how it is called, how many records and which filters, and its first sheet or rows.</summary>
public sealed record ReportPreviewResponse(string FileName, int Records, int? DetailRows, IReadOnlyList<ReportAppliedFilterResponse> Filters,
    ReportSheetPreviewResponse? Sheet, ReportRowsPreviewResponse? Rows);

public sealed record ReportAppliedFilterResponse(string Title, IReadOnlyList<string> Names);

/// <summary>A sheet of the PDF as a PNG image in base 64, drawn by the engine of the file.</summary>
public sealed record ReportSheetPreviewResponse(int Number, int Count, byte[] Image);

/// <summary>
/// The first rows of the Excel, as it will show them, and the fact under the table: the file has only rows, so what it leaves out is
/// said here.
/// </summary>
public sealed record ReportRowsPreviewResponse(IReadOnlyList<ReportRowsColumnResponse> Columns, IReadOnlyList<ReportRowsRowResponse> Items, string? Note);

public sealed record ReportRowsColumnResponse(string Title, bool Numeric);

/// <summary><paramref name="Starts"/> marks the first row of a record that takes several.</summary>
public sealed record ReportRowsRowResponse(IReadOnlyList<string?> Cells, bool Starts);

public sealed record ReportFileResponse(Stream Content, string ContentType, string FileName);
