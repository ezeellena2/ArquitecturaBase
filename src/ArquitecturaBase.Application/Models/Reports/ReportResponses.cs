using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Models.Reports;

/// <summary>A report that the account can see, for the menu: how it is called and its area, in the language of whoever asks.</summary>
public sealed record ReportListItemResponse(string Key, string Title, ReportArea? Area);

/// <summary>The sheet of a report for the screen and for the export dialog, with its texts in the language of whoever asks.</summary>
public sealed record ReportResponse(string Key, string Title, string One, string Many, IReadOnlyList<ReportColumnResponse> Columns, string? SearchLabel,
    IReadOnlyList<ReportFilterResponse> Filters, string? Sort, bool HasTotals, bool HasCharts, ReportDetailResponse? Detail, IReadOnlyList<ReportFile> Files,
    bool CanExport, int MaximumRecords);

public sealed record ReportColumnResponse(string Id, string Title, ReportColumnType Type, bool Strong, bool Hidden);

public sealed record ReportFilterResponse(string Id, string Title, string Any, bool Several, bool Pinned);

public sealed record ReportDetailResponse(string One, string Many);

/// <summary>What the screen of a report shows. Everything comes written: the same texts go in the PDF.</summary>
public sealed record ReportSearchResponse(PagedResult<ReportRowResponse> Page, IReadOnlyList<ReportTotalResponse> Totals, IReadOnlyList<ReportChartResponse> Charts,
    IReadOnlyList<ReportFilterOptionsResponse> Options, DateTime ReadAtUtc);

/// <summary>A row with a cell per column in sight, in their order.</summary>
public sealed record ReportRowResponse(string Key, IReadOnlyList<ReportCellResponse> Cells);

/// <summary>A null text is a datum the record does not have.</summary>
public sealed record ReportCellResponse(string? Text, ReportTone Tone);

public sealed record ReportTotalResponse(string Title, string Value, string Detail);

public sealed record ReportChartResponse(string Filter, string Measure, string Title, bool ByPeriod, IReadOnlyList<ReportBarResponse> Bars);

/// <summary>
/// A bar: the option it draws (null for what is left out, «Otras 4 opciones»), its value for the drawing, the brief text over it,
/// the exact one and its share of the whole.
/// </summary>
public sealed record ReportBarResponse(string? Option, string Label, decimal Value, string Brief, string Exact, string? Share);

public sealed record ReportFilterOptionsResponse(string Filter, IReadOnlyList<ReportOption> Options);

/// <summary>What a file will have, before exporting it: how it is called, how many records and which filters, and its first sheet or rows.</summary>
public sealed record ReportPreviewResponse(string FileName, int Records, int? DetailRows, IReadOnlyList<ReportAppliedFilterResponse> Filters,
    ReportSheetPreviewResponse? Sheet, ReportRowsPreviewResponse? Rows);

public sealed record ReportAppliedFilterResponse(string Title, IReadOnlyList<string> Names);

/// <summary>A sheet of the PDF as a PNG image in base 64, drawn by the engine of the file.</summary>
public sealed record ReportSheetPreviewResponse(int Number, int Count, byte[] Image);

/// <summary>The first rows of the Excel, as it will show them.</summary>
public sealed record ReportRowsPreviewResponse(IReadOnlyList<ReportRowsColumnResponse> Columns, IReadOnlyList<ReportRowsRowResponse> Items);

public sealed record ReportRowsColumnResponse(string Title, bool Numeric);

/// <summary><paramref name="Starts"/> marks the first row of a record that takes several.</summary>
public sealed record ReportRowsRowResponse(IReadOnlyList<string?> Cells, bool Starts);

public sealed record ReportFileResponse(Stream Content, string ContentType, string FileName);
