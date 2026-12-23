using System.Collections;
using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// What a report calculates from its rows, in one pass and in one place: which ones match, in which order, their totals and their
/// charts. Nobody else adds up a report.
/// </summary>
internal sealed class ReportCalculation<TRow>(ReportDefinition<TRow> definition, ReportQuery query)
{
    private const int MaximumBars = 8;
    private const int MaximumPeriods = 36;
    private const string SearchId = "search";
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.NumericOrdering;

    private readonly CompareInfo texts = DisplayNumbers.Culture(query.Culture).CompareInfo;
    private readonly SortDescriptor? sort = SortDescriptor.Parse(query.Sort) ?? SortDescriptor.Parse(definition.Sort);

    public static ReportDescription Describe(ReportDefinition<TRow> definition) => new(definition.Title, definition.One, definition.Many,
        definition.Columns, definition.Search?.Label, definition.Filters, definition.Sort, definition.Totals.Count > 0, definition.Charts.Count > 0,
        definition.Detail is { } detail ? new(detail.One, detail.Many, detail.Columns) : null, definition.Files) { Area = definition.Area };

    /// <summary>Whether what was asked belongs to the sheet: its filters, how many options each one takes, its search and its order.</summary>
    public bool Accepts() =>
        query.Filters.All(asked => definition.Filters.FirstOrDefault(filter => filter.Id == asked.Key) is { } filter && (filter.Several || asked.Value.Count <= 1))
        && (definition.Search is not null || string.IsNullOrWhiteSpace(query.Search))
        && (string.IsNullOrWhiteSpace(query.Sort) || (SortDescriptor.Parse(query.Sort) is { } asked2 && Sorts.Contains(asked2.Field, StringComparer.OrdinalIgnoreCase)));

    private IEnumerable<string> Sorts => definition.SourceSorts ?? definition.Columns.Select(column => column.Id);

    public Result<ReportReading> Read(ReportRows<TRow> listed, CancellationToken cancellationToken)
    {
        var matching = Matching(listed.Rows).ToList();
        if (matching.Count > query.Limit) return ReportErrors.TooManyRecords;
        cancellationToken.ThrowIfCancellationRequested();
        var options = definition.Filters.Where(filter => filter.Of is not null).Select(filter => new ReportFilterOptions(filter.Id, OptionsOf(filter, listed.Rows))).ToArray();
        var ordered = Ordered(matching);
        cancellationToken.ThrowIfCancellationRequested();
        return new ReportReading(Describe(definition), listed.ReadAtUtc, listed.FromOtherSystem,
            new Records(ordered, row => new(definition.Key(row), [.. definition.Columns.Select(column => column.Value(row))],
                definition.Detail is { } detail ? () => detail.Rows(row) : null)),
            [.. Applied(listed, options)],
            [.. definition.Totals.Select(total => Total(total, matching))],
            [.. definition.Charts.Select(chart => Chart(chart, matching))],
            options);
    }

    private IEnumerable<TRow> Matching(IReadOnlyList<TRow> rows)
    {
        IEnumerable<TRow> matching = rows;
        foreach (var filter in definition.Filters)
        {
            if (filter.Of is not { } of || query.ValuesOf(filter.Id) is not { Count: > 0 } chosen) continue;
            var values = chosen.ToHashSet(StringComparer.Ordinal);
            matching = matching.Where(row => of(row).Any(option => values.Contains(option.Value)));
        }

        if (definition.Search?.Text is not { } text || string.IsNullOrWhiteSpace(query.Search)) return matching;
        var sought = Fold(query.Search.Trim());
        return matching.Where(row => Fold(text(row)).Contains(sought, StringComparison.Ordinal));
    }

    private List<TRow> Ordered(List<TRow> rows)
    {
        if (definition.SourceSorts is not null || sort is null
            || definition.Columns.FirstOrDefault(column => string.Equals(column.Id, sort.Field, StringComparison.OrdinalIgnoreCase)) is not { } column) return rows;
        var entries = rows.Select((row, index) => (Row: row, Index: index, Value: column.Order is { } order ? order(row) : column.Value(row).Raw)).ToArray();
        Array.Sort(entries, (first, second) =>
        {
            // What has no value goes last in both directions, and two equal ones keep the order they came in.
            var (noFirst, noSecond) = (IsEmpty(first.Value), IsEmpty(second.Value));
            var result = noFirst || noSecond ? noFirst.CompareTo(noSecond) : sort.Descending ? Compare(second.Value!, first.Value!) : Compare(first.Value!, second.Value!);
            return result != 0 ? result : first.Index.CompareTo(second.Index);
        });
        return [.. entries.Select(entry => entry.Row)];
    }

    private static bool IsEmpty(object? value) => value is null or "";

    private int Compare(object first, object second) =>
        first is string text && second is string other ? texts.Compare(text, other, Loose) : Comparer<object>.Default.Compare(first, second);

    private IReadOnlyList<ReportOption> OptionsOf(ReportFilter<TRow> filter, IReadOnlyList<TRow> rows)
    {
        if (filter.Options is { } fixedOnes) return fixedOnes;
        var options = rows.SelectMany(filter.Of!).DistinctBy(option => option.Value, StringComparer.Ordinal);
        // The last month is the one people look for; the rest, by name.
        return filter.ByPeriod ? [.. options.OrderByDescending(option => option.Value, StringComparer.Ordinal)]
            : [.. options.Order(Comparer<ReportOption>.Create((first, second) => texts.Compare(first.Label, second.Label, Loose)))];
    }

    private IEnumerable<ReportAppliedFilter> Applied(ReportRows<TRow> listed, IReadOnlyList<ReportFilterOptions> options)
    {
        foreach (var filter in definition.Filters)
        {
            if (query.ValuesOf(filter.Id) is not { Count: > 0 } chosen) continue;
            var names = filter.Of is null ? listed.Names.GetValueOrDefault(filter.Id) ?? chosen
                : NamesOf(options.Single(option => option.Filter == filter.Id).Options, chosen);
            yield return new(filter.Id, filter.Title, names);
        }

        if (!string.IsNullOrWhiteSpace(query.Search)) yield return new(SearchId, ReportTexts.Search(query.Culture), [query.Search.Trim()]);
    }

    // In the order of their list. One that is no longer there goes by its value: what was asked is said whole.
    private static string[] NamesOf(IReadOnlyList<ReportOption> options, IReadOnlyList<string> chosen) =>
        [.. options.Where(option => chosen.Contains(option.Value, StringComparer.Ordinal)).Select(option => option.Label),
            .. chosen.Where(value => !options.Any(option => option.Value == value))];

    private ReportFigure Total(ReportTotal<TRow> total, List<TRow> rows)
    {
        var measure = MeasureOf(total.Measure);
        var counted = total.Where is { } where ? rows.FindAll(row => where(row)) : rows;
        return new(total.Title, measure.Of(counted), measure.Unit, counted.Count);
    }

    private ReportSeries Chart(ReportChart chart, List<TRow> rows)
    {
        var measure = MeasureOf(chart.Measure);
        var filter = definition.Filters.Single(filter => filter.Id == chart.Filter);
        var sign = (measure.Unit.Prefix + measure.Unit.Suffix).Trim();
        var title = $"{measure.Title} {filter.By}" + (sign.Length == 0 ? "" : $" ({sign})");
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Count; index++)
            foreach (var option in filter.Of!(rows[index]))
            {
                if (!groups.TryGetValue(option.Value, out var group)) groups.Add(option.Value, group = new(option, []));
                group.Rows.Add(index);
            }

        decimal Value(IEnumerable<int> of) => measure.Of([.. of.Select(index => rows[index])]);

        var whole = measure.Adds ? measure.Of(rows) : 0;
        var bars = filter.ByPeriod ? Periods(groups, Value) : Distribution(filter, groups, Value);
        var longest = bars.Select(bar => bar.Value).DefaultIfEmpty().Max();
        // A share says something only of parts that add up to the whole, all on the same side.
        var shared = !filter.ByPeriod && whole > 0 && bars.TrueForAll(bar => bar.Value >= 0);
        return new(chart.Filter, chart.Measure, title, filter.ByPeriod, measure.Unit,
            [.. bars.Select(bar => bar with { Size = longest > 0 && bar.Value > 0 ? (double)(bar.Value / longest) : 0, Share = shared ? bar.Value * 100 / whole : null })]);
    }

    private static List<ReportBar> Periods(Dictionary<string, Group> groups, Func<IEnumerable<int>, decimal> value) =>
        [.. ReportMonths.Between(groups.Keys, MaximumPeriods).Select(month =>
            new ReportBar(month, groups.TryGetValue(month.Value, out var group) ? value(group.Rows) : 0, 0, null))];

    private List<ReportBar> Distribution(ReportFilter<TRow> filter, Dictionary<string, Group> groups, Func<IEnumerable<int>, decimal> value)
    {
        var bars = groups.Values.Select(group => (group.Option, group.Rows, Value: value(group.Rows)));
        // The options with an order of their own keep it; the rest go from the largest.
        var ordered = filter.Options is { } order
            ? bars.OrderBy(bar => order.TakeWhile(option => option.Value != bar.Option.Value).Count()).ToArray()
            : [.. bars.OrderByDescending(bar => bar.Value).ThenBy(bar => bar.Option.Label, Comparer<string>.Create((first, second) => texts.Compare(first, second, Loose)))];
        if (ordered.Length <= MaximumBars) return [.. ordered.Select(bar => new ReportBar(bar.Option, bar.Value, 0, null))];
        // What does not fit is measured over its rows, each one once: a row can be in several options.
        var rest = ordered[(MaximumBars - 1)..];
        return [.. ordered.Take(MaximumBars - 1).Select(bar => new ReportBar(bar.Option, bar.Value, 0, null)),
            new ReportBar(null, value(rest.SelectMany(bar => bar.Rows).Distinct()), 0, null, rest.Length)];
    }

    private ReportMeasure<TRow> MeasureOf(string id) => definition.Measures.Single(measure => measure.Id == id);

    /// <summary>The records in their order, each one built when it is asked for: a page of the screen does not build the others.</summary>
    private sealed class Records(IReadOnlyList<TRow> rows, Func<TRow, ReportRecord> build) : IReadOnlyList<ReportRecord>
    {
        public int Count => rows.Count;
        public ReportRecord this[int index] => build(rows[index]);
        public IEnumerator<ReportRecord> GetEnumerator() => rows.Select(build).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The rows of an option, by their place: two rows can be equal and both count.</summary>
    private sealed record Group(ReportOption Option, List<int> Rows);

    // As the lists of the app search: without accents or case.
    private static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var character in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark) folded.Append(char.ToLowerInvariant(character));
        return folded.ToString();
    }
}
