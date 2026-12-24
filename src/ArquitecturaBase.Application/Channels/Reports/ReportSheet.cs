using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// The sheet of a report or of one of its tabs, with the pieces to write it for its own rows:
/// <c>Text("customer", "Cliente", sale => sale.Customer)</c>.
/// </summary>
public abstract class ReportSheet<TRow>
{
    /// <summary>How far ahead a chart of due dates looks: a date written wrong, years away, does not leave it full of empty months.</summary>
    private const int DueMonths = 12;

    /// <summary>The sheet, with its texts in the language asked for («es» or «en»).</summary>
    protected abstract ReportDefinition<TRow> Define(string culture);

    protected static ReportColumn<TRow> Text(string id, string title, Func<TRow, string?> value) => ReportColumn.Text(id, title, value);
    protected static ReportColumn<TRow> Code(string id, string title, Func<TRow, string?> value) => ReportColumn.Code(id, title, value);
    protected static ReportColumn<TRow> Number(string id, string title, Func<TRow, decimal?> value, int decimals = 0) => ReportColumn.Number(id, title, value, decimals);
    protected static ReportColumn<TRow> Date(string id, string title, Func<TRow, DateOnly?> value) => ReportColumn.Date(id, title, value);
    protected static ReportColumn<TRow> Moment(string id, string title, Func<TRow, DateTime?> valueUtc) => ReportColumn.Moment(id, title, valueUtc);
    protected static ReportColumn<TRow> State(string id, string title, Func<TRow, string?> value, Func<TRow, ReportTone> tone, Func<TRow, int>? order = null) =>
        ReportColumn.State(id, title, value, tone, order);

    /// <summary>A filter by an option of each row; a row without one is not found by it.</summary>
    protected static ReportFilter<TRow> Choice(string id, string title, string any, Func<TRow, ReportOption?> option) =>
        new(id, title, any) { Of = row => option(row) is { } found ? [found] : [] };

    /// <summary>A filter by the month of a date, whose chart has a standing bar per month.</summary>
    protected static ReportFilter<TRow> Month(string id, string title, string any, Func<TRow, DateOnly?> date) =>
        new(id, title, any) { ByPeriod = true, Of = row => date(row) is { } day ? [ReportMonths.Option(day)] : [] };

    /// <summary>
    /// A filter by the month something is due, seen from a day: what is overdue, the months of the year that starts there up to the last
    /// one with something and, if there is any, what is due after them and what has no date.
    /// </summary>
    protected static ReportFilter<TRow> DueMonth(string id, string title, string any, Func<TRow, DateOnly?> dueOn, DateOnly today,
        ReportOption overdue, ReportOption later, ReportOption undated)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        var end = first.AddMonths(DueMonths);
        return new(id, title, any)
        {
            ByPeriod = true,
            Of = row => [dueOn(row) is not { } day ? undated : day < today ? overdue : day >= end ? later : ReportMonths.Option(day)],
            OptionsFrom = (rows, chosen) =>
            {
                var days = rows.Select(dueOn).ToArray();
                var months = ReportMonths.From(first, days.Where(day => day >= first && day < end)).Concat(chosen.Select(ReportMonths.Find).OfType<ReportOption>());
                return [overdue, .. months.DistinctBy(month => month.Value).OrderBy(month => month.Value, StringComparer.Ordinal), .. Any(later, day => day >= end), .. Any(undated, day => day is null)];

                ReportOption[] Any(ReportOption option, Func<DateOnly?, bool> which) => days.Any(which) || chosen.Contains(option.Value, StringComparer.Ordinal) ? [option] : [];
            },
        };
    }

    protected static ReportMeasure<TRow> Sum(string id, string title, Func<TRow, decimal> value, ReportUnit? unit = null) =>
        new(id, title, rows => rows.Sum(value)) { Unit = unit ?? new(0) };

    /// <summary>How many records there are.</summary>
    protected static ReportMeasure<TRow> Count(string id, string title) => new(id, title, rows => rows.Count);
}
