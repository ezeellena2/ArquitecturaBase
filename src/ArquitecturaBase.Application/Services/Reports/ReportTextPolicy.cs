using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Resources;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>
/// How the data of a report are read, in one place for the screen, the PDF and the preview of the Excel: the same number is never
/// written in two ways.
/// </summary>
internal sealed class ReportTextPolicy(ReportQuery query)
{
    private const int MostNames = 3;
    private const int LongestFileName = 120;
    private readonly string culture = query.Culture;

    /// <summary>
    /// A cell as it is read, with what its column says when the record does not have that datum. <paramref name="exact"/> is for where there
    /// is room for every decimal.
    /// </summary>
    public ReportCellResponse Cell(ReportValue value, ReportColumnInfo column, bool exact = false) =>
        Text(value, column, exact ? column.ExactDecimals ?? column.Decimals : column.Decimals) is { } text ? new(text, value.Tone)
            : new(column.Without, column.Without is null ? ReportTone.Neutral : column.WithoutTone);

    /// <summary>The row of totals of those columns: the first one says what it is, and the ones that add nothing up stay empty.</summary>
    public IReadOnlyList<ReportCellResponse>? Foot(ReportReading reading, IReadOnlyList<int> columns) => reading.Foot is not { } foot ? null
        : [.. columns.Select((column, index) => index == 0 ? new ReportCellResponse(ReportTexts.Total(reading.Records.Count, culture), ReportTone.Neutral)
            : new(foot[column] is { } value ? Text(new(value), reading.Tab.Columns[column], reading.Tab.Columns[column].Decimals) : null, ReportTone.Neutral))];

    private string? Text(ReportValue value, ReportColumnInfo column, int decimals) => value.Raw switch
    {
        null or "" => null,
        string text => text,
        decimal number => DisplayNumbers.Number(number, culture, decimals, decimals),
        DateOnly day => DisplayDates.Day(day, culture),
        DateTime moment => DisplayDates.Moment(Local(moment), culture),
        var other => throw new InvalidOperationException($"The column '{column.Id}' has a value of type {other.GetType().Name}."),
    };

    /// <summary>A moment in the zone of whoever reads it, without the seconds, which nobody sees.</summary>
    public DateTime Local(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), query.Zone);
        return new(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified);
    }

    public string DataFrom(DateTime readAtUtc) => ReportTexts.DataFrom(DisplayDates.Moment(Local(readAtUtc), culture), culture);

    public ReportTotalResponse Total(ReportFigure figure, ReportTabDescription tab) => new(figure.Title, figure.Unit.Write(figure.Value, culture),
        figure.Detail ?? DisplayNumbers.Number(figure.Records, culture) + " " + (figure.Records == 1 ? tab.One : tab.Many), figure.Choice);

    /// <summary>Its title says the unit, so its values go without it.</summary>
    public ReportChartResponse Chart(ReportSeries series) => new(series.Chart.Filter, series.Chart.Measure, series.Chart.Title, series.Chart.ByPeriod, series.Chart.Legend,
        [.. series.Bars.Select(bar => new ReportBarResponse(bar.Option?.Value, bar.Option?.Label ?? ReportTexts.OtherOptions(bar.Rest, culture), bar.Value,
            DisplayNumbers.Compact(bar.Value, culture), Number(bar.Value, series.Unit), bar.Share is { } share ? DisplayNumbers.Percent(share, culture, 0) : null,
            bar.Marked > 0 ? new(bar.Marked, Number(bar.Marked, series.Unit)) : null))]);

    /// <summary>
    /// A record with all its data. The first one is in how it is called, so it is not said again, and its state goes beside it.
    /// </summary>
    public ReportRecordResponse Record(ReportRecord record, ReportTabDescription tab)
    {
        var first = tab.Columns.Index().First(column => !column.Item.Hidden).Index;
        var state = tab.Columns.Index().Where(column => column.Item.Type == ReportColumnType.State).Select(column => column.Index).FirstOrDefault(-1);
        ReportCellResponse Exact(int column) => Cell(record.Values[column], tab.Columns[column], exact: true);
        return new(record.Name ?? (Capitalized(tab.One) + " " + Exact(first).Text).TrimEnd(), state < 0 || Exact(state).Text is null ? null : Exact(state),
            [.. tab.Columns.Index().Where(column => column.Index != first && column.Index != state).Select(column => new ReportDatumResponse(column.Item.Title, Exact(column.Index)))],
            tab.Detail is { } detail ? Inside(detail, record.Detail!()) : null);
    }

    private ReportInsideResponse Inside(ReportDetailInfo detail, IReadOnlyList<IReadOnlyList<ReportValue>> rows) =>
        new($"{Capitalized(detail.Many)} ({DisplayNumbers.Number(rows.Count, culture)})",
            [.. detail.Columns.Select(column => new ReportRowsColumnResponse(column.Title, column.Type == ReportColumnType.Number))],
            [.. rows.Select(row => (IReadOnlyList<ReportCellResponse>)[.. row.Select((value, index) => Cell(value, detail.Columns[index], exact: true))])]);

    private static string Capitalized(string text) => char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    /// <summary>
    /// «Ventas 23-12-2026, Bruno Díaz, Carla Paz y 2 más, Norte.pdf»: its records, the day and what was filtered, as the bar says it.
    /// A filter that would make it too long stays out: the file says all of them inside.
    /// </summary>
    public string FileName(ReportReading reading, DateTime nowUtc, string extension)
    {
        var name = FileText(reading.Tab.Title) + " " + DisplayDates.FileDay(DateOnly.FromDateTime(Local(nowUtc)), culture);
        foreach (var filter in reading.Filters.Select(filter => FileText(Short(filter.Names))).Where(text => text.Length > 0))
            if (name.Length + 2 + filter.Length <= LongestFileName) name += ", " + filter;
        return name + extension;
    }

    private string Short(IReadOnlyList<string> names) => names.Count <= MostNames ? string.Join(", ", names)
        : string.Join(", ", names.Take(MostNames - 1)) + " " + ReportTexts.More(names.Count - MostNames + 1, culture);

    // What Windows, a Mac and a phone accept in the name of a file, with single spaces.
    private static string FileText(string text)
    {
        var kept = new StringBuilder(text.Length);
        foreach (var character in text) kept.Append(char.IsControl(character) || "\\/:*?\"<>|".Contains(character, StringComparison.Ordinal) ? ' ' : character);
        return string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
    }

    private string Number(decimal value, ReportUnit unit) => DisplayNumbers.Number(value, culture, unit.Decimals, unit.Decimals);
}
