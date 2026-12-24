using System.Globalization;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>A month as an option of a filter: «2026-12» travels and «12/2026» is read.</summary>
internal static class ReportMonths
{
    private const string Format = "yyyy-MM";

    public static ReportOption Option(DateOnly day) => new(day.ToString(Format, CultureInfo.InvariantCulture), DisplayDates.Month(day));

    /// <summary>The month that travels as <paramref name="value"/>, also one nobody has any more; null when it is not a month.</summary>
    public static ReportOption? Find(string value) =>
        DateOnly.TryParseExact(value, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? Option(month) : null;

    /// <summary>Every month from the first to the last one, at most the latest <paramref name="maximum"/>.</summary>
    public static IReadOnlyList<ReportOption> Between(IEnumerable<string> months, int maximum)
    {
        var ordered = months.Order(StringComparer.Ordinal).ToArray();
        if (ordered.Length == 0) return [];
        var (first, last) = (Parse(ordered[0]), Parse(ordered[^1]));
        var start = last.AddMonths(1 - maximum);
        if (start < first) start = first;
        var options = new List<ReportOption>();
        for (var month = start; month <= last; month = month.AddMonths(1)) options.Add(Option(month));
        return options;
    }

    /// <summary>The months in a row from one to the one of the last date, also without any.</summary>
    public static IEnumerable<ReportOption> From(DateOnly first, IEnumerable<DateOnly?> dates)
    {
        var last = dates.Max() ?? first;
        for (var month = first; month <= last || month == first; month = month.AddMonths(1)) yield return Option(month);
    }

    private static DateOnly Parse(string month) => DateOnly.ParseExact(month, Format, CultureInfo.InvariantCulture);
}
