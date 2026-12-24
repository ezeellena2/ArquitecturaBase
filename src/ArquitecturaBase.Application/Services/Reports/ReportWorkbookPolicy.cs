using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Resources;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>
/// The rows of a report for its Excel and for its preview: a row per record or, with its detail, a row per what each one has inside.
/// Then the texts of the record repeat, to filter and to build a pivot table, and its numbers stay out: they would be added up once per row.
/// </summary>
internal sealed class ReportWorkbookPolicy
{
    private const int LongestSheetName = 31;
    private const string InSheetNames = "[]:*?/\\'";
    private static readonly ReportValue Nothing = new(null);

    private readonly ReportReading reading;
    private readonly ReportTextPolicy texts;
    private readonly ReportDetailInfo? detail;
    private readonly int[] columns;

    public ReportWorkbookPolicy(ReportReading reading, IReadOnlyList<int> columns, bool detail, ReportTextPolicy texts, string culture)
    {
        this.reading = reading;
        this.texts = texts;
        this.detail = detail ? reading.Tab.Detail : null;
        this.columns = [.. columns.Where(column => this.detail is null || reading.Tab.Columns[column].Type != ReportColumnType.Number)];
        Columns = [.. this.columns.Select(column => reading.Tab.Columns[column]), .. this.detail?.Columns ?? []];
        if (reading.FromOtherSystem) Columns = [.. Columns, new ReportColumnInfo("readAt", ReportTexts.ReadAt(culture), ReportColumnType.Moment)];
    }

    public IReadOnlyList<ReportColumnInfo> Columns { get; }

    /// <summary>How many rows it takes: a record without anything inside keeps one.</summary>
    public int Count => detail is null ? reading.Records.Count : reading.Records.Sum(record => Math.Max(1, record.Detail!().Count));

    /// <summary>The rows, and which ones start a record.</summary>
    public IEnumerable<(IReadOnlyList<ReportValue> Values, bool Starts)> Rows()
    {
        ReportValue[] read = reading.FromOtherSystem ? [new(reading.ReadAtUtc)] : [];
        foreach (var record in reading.Records)
        {
            ReportValue[] own = [.. columns.Select(column => record.Values[column])];
            if (detail is null)
            {
                yield return ([.. own, .. read], false);
                continue;
            }

            var inside = record.Detail!();
            if (inside.Count == 0) yield return ([.. own, .. detail.Columns.Select(_ => Nothing), .. read], true);
            for (var index = 0; index < inside.Count; index++) yield return ([.. own, .. inside[index], .. read], index == 0);
        }
    }

    public WorkbookStreamSheet Sheet(string culture) => new([.. Columns.Select(column => column.Title)],
        Rows().Select(row => Domain.Results.Result.Success(new WorkbookRow([.. row.Values.Select((value, index) => Cell(value, Columns[index]))], row.Starts))).ToAsyncEnumerable(),
        SheetName(reading.Tab.Title), DisplayDates.WorkbookDay(culture), DisplayDates.WorkbookMoment(culture)) { DatesToTheLeft = true };

    private WorkbookCell Cell(ReportValue value, ReportColumnInfo column) => value.Raw switch
    {
        null or "" => new("text", column.Without),
        decimal number => new("decimal", number, DisplayNumbers.WorkbookFormat(column.ExactDecimals ?? column.Decimals)),
        // Excel has no dates before 1900.
        DateOnly { Year: >= 1900 } day => new("date", day.ToDateTime(TimeOnly.MinValue)),
        DateTime moment => new("dateTime", texts.Local(moment)),
        _ => new("text", texts.Cell(value, column).Text),
    };

    private static string SheetName(string title)
    {
        var name = string.Concat(title.Where(character => !InSheetNames.Contains(character, StringComparison.Ordinal))).Trim();
        return name.Length <= LongestSheetName ? name : name[..LongestSheetName].TrimEnd();
    }
}
