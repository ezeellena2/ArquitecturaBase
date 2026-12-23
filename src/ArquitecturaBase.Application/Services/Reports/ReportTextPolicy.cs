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

    /// <summary>The text of a cell, or null when the record does not have that datum.</summary>
    public string? Cell(ReportValue value, ReportColumnInfo column) => value.Raw switch
    {
        null or "" => null,
        string text => text,
        decimal number => DisplayNumbers.Number(number, culture, column.Decimals, column.Decimals),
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

    public ReportTotalResponse Total(ReportFigure figure, ReportDescription report) => new(figure.Title,
        figure.Unit.Prefix + Number(figure.Value, figure.Unit) + figure.Unit.Suffix,
        DisplayNumbers.Number(figure.Records, culture) + " " + (figure.Records == 1 ? report.One : report.Many));

    /// <summary>Its title says the unit, so its values go without it.</summary>
    public ReportChartResponse Chart(ReportSeries series) => new(series.Filter, series.Measure, series.Title, series.ByPeriod,
        [.. series.Bars.Select(bar => new ReportBarResponse(bar.Option?.Value, bar.Option?.Label ?? ReportTexts.OtherOptions(bar.Rest, culture), bar.Value,
            DisplayNumbers.Compact(bar.Value, culture), Number(bar.Value, series.Unit), bar.Share is { } share ? DisplayNumbers.Percent(share, culture, 0) : null))]);

    /// <summary>
    /// «Ventas 23-12-2026, Bruno Díaz, Carla Paz y 2 más, Norte.pdf»: the report, the day and what was filtered, as the bar says it.
    /// A filter that would make it too long stays out: the file says all of them inside.
    /// </summary>
    public string FileName(ReportReading reading, DateTime nowUtc, string extension)
    {
        var name = FileText(reading.Report.Title) + " " + DisplayDates.FileDay(DateOnly.FromDateTime(Local(nowUtc)), culture);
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
