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
/// charts. Nobody else adds up a report. <paramref name="known"/> finds an option of a filter this tab has no rows of, by its filter and
/// its value, in the tabs that share it.
/// </summary>
internal sealed class ReportCalculation<TRow>(ReportDefinition<TRow> definition, ReportQuery query, Func<string, string, ReportOption?>? known = null)
{
    private const int MaximumBars = 8;
    private const int MaximumPeriods = 36;
    private const string SearchId = "search";
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.NumericOrdering;

    private readonly CompareInfo texts = DisplayNumbers.Culture(query.Culture).CompareInfo;
    private readonly SortDescriptor? sort = SortDescriptor.Parse(query.Sort) ?? SortDescriptor.Parse(definition.Sort);

    /// <summary>The sheet of a tab without its rows. One that names a filter or a measure it does not have fails here and not the first time it is touched.</summary>
    public static ReportTabDescription Describe(ReportDefinition<TRow> definition, string id, string name)
    {
        foreach (var total in definition.Totals)
        {
            Measure(definition, total.Measure);
            if (total.Choice is not { } choice) continue;
            Look(definition, choice.Filter);
            if (Filter(definition, choice.Filter).Options is not null) NameOf(definition, choice.Filter, choice.Option);
        }

        if (definition.Columns.FirstOrDefault(column => column.Added && column.Type != ReportColumnType.Number) is { } other)
            throw new InvalidOperationException($"The column '{other.Id}' is not a number and cannot be added up.");
        if (definition.Columns.First(column => !column.Hidden) is { Added: true } first)
            throw new InvalidOperationException($"The column '{first.Id}' is the first one in sight, where the row of totals says what it is.");

        return new(id, name, definition.Title, definition.One, definition.Many, definition.Columns, definition.Search?.Label, definition.Filters, definition.Sort,
            definition.Totals.Count, [.. definition.Charts.Select(chart => Describe(definition, chart))],
            definition.Detail is { } detail ? new(detail.One, detail.Many, detail.Columns) : null, definition.Files, definition.Empty);
    }

    private static ReportChartInfo Describe(ReportDefinition<TRow> definition, ReportChart chart)
    {
        Look(definition, chart.Filter);
        var (measure, filter) = (Measure(definition, chart.Measure), Filter(definition, chart.Filter));
        var sign = (measure.Unit.Prefix + measure.Unit.Suffix).Trim();
        var marked = chart.Highlight is { } highlight ? NameOf(definition, highlight.Filter, highlight.Option) : null;
        return new(chart.Filter, chart.Measure, $"{measure.Title} {filter.By}" + (sign.Length == 0 ? "" : $" ({sign})"), filter.ByPeriod,
            chart.Highlight?.Rest is { } rest ? new(marked!, rest) : null);
    }

    private static ReportMeasure<TRow> Measure(ReportDefinition<TRow> definition, string id) => definition.Measures.Single(measure => measure.Id == id);
    private static ReportFilter<TRow> Filter(ReportDefinition<TRow> definition, string id) => definition.Filters.Single(filter => filter.Id == id);

    /// <summary>Where a filter looks in a row.</summary>
    private static Func<TRow, IEnumerable<ReportOption>> Look(ReportDefinition<TRow> definition, string id) =>
        Filter(definition, id).Of ?? throw new InvalidOperationException($"The filter '{id}' does not say where it looks.");

    /// <summary>How an option the sheet names is called. Written wrong it would find nothing, and a total would always say zero.</summary>
    private static string NameOf(ReportDefinition<TRow> definition, string id, string option) =>
        Filter(definition, id).Options?.FirstOrDefault(own => own.Value == option)?.Label
            ?? throw new InvalidOperationException($"The filter '{id}' does not have the option '{option}' in a list of its own.");

    /// <summary>Whether what was asked belongs to the sheet: its filters, how many options each one takes, its search and its order.</summary>
    public bool Accepts() =>
        query.Filters.All(asked => definition.Filters.FirstOrDefault(filter => filter.Id == asked.Key) is { } filter && (filter.Several || asked.Value.Count <= 1))
        && (definition.Search is not null || string.IsNullOrWhiteSpace(query.Search))
        && (string.IsNullOrWhiteSpace(query.Sort) || (SortDescriptor.Parse(query.Sort) is { } asked2 && Sorts.Contains(asked2.Field, StringComparer.OrdinalIgnoreCase)));

    private IEnumerable<string> Sorts => definition.SourceSorts ?? definition.Columns.Select(column => column.Id);

    public Result<ReportReading> Read(ReportRows<TRow> given, ReportDescription report, ReportTabDescription tab, CancellationToken cancellationToken)
    {
        var matching = Matching(given.Rows).ToList();
        if (matching.Count > query.Limit) return ReportErrors.TooManyRecords;
        cancellationToken.ThrowIfCancellationRequested();
        var options = definition.Filters.Select(filter => (filter.Id, Options: filter.Of is null ? given.Options.GetValueOrDefault(filter.Id) : OptionsOf(filter, given.Rows)))
            .Where(filter => filter.Options is not null).ToDictionary(filter => filter.Id, filter => filter.Options!, StringComparer.Ordinal);
        var ordered = Ordered(Listed(matching));
        cancellationToken.ThrowIfCancellationRequested();
        return new ReportReading(report, tab, given.ReadAtUtc, given.FromOtherSystem,
            new Records(ordered, row => new(definition.Key(row), definition.Name?.Invoke(row), [.. definition.Columns.Select(column => column.Value(row))],
                definition.Detail is { } detail ? () => detail.Rows(row) : null)),
            [.. Applied(given, options)],
            [.. definition.Totals.Select(total => Total(total, Around(total.Choice?.Filter)))],
            [.. definition.Charts.Zip(tab.Charts, (chart, info) => Chart(chart, info, Around(chart.Filter), options))],
            [.. options.Select(filter => new ReportFilterOptions(filter.Key, filter.Value))]) { Note = definition.Note?.Invoke(matching), Foot = Foot(ordered) };

        // On the screen, what filters by touching it is not narrowed by its own filter: the others stay in sight to go to them.
        List<TRow> Around(string? filter) =>
            query.ForScreen && filter is not null && query.ValuesOf(filter).Count > 0 ? [.. Matching(given.Rows, except: filter)] : matching;
    }

    /// <summary>An option of a filter, by its value, if some row has it.</summary>
    public ReportOption? Find(IReadOnlyList<TRow> rows, string id, string value) =>
        definition.Filters.FirstOrDefault(filter => filter.Id == id) is { Of: not null } filter ? OptionsOf(filter, rows).FirstOrDefault(option => option.Value == value) : null;

    /// <summary>How many records it lists.</summary>
    public int Count(IReadOnlyList<TRow> rows) => Listed([.. Matching(rows)]).Count;

    private List<TRow> Listed(List<TRow> rows) => definition.Listed is { } lists ? rows.FindAll(row => lists(row)) : rows;

    private IEnumerable<TRow> Matching(IReadOnlyList<TRow> rows, string? except = null)
    {
        IEnumerable<TRow> matching = rows;
        foreach (var filter in definition.Filters)
        {
            if (filter.Id == except || filter.Of is not { } of || query.ValuesOf(filter.Id) is not { Count: > 0 } chosen) continue;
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
        var chosen = query.ValuesOf(filter.Id);
        if ((filter.Options ?? filter.OptionsFrom?.Invoke(rows, chosen)) is { } own) return own;
        var options = rows.SelectMany(filter.Of!).DistinctBy(option => option.Value, StringComparer.Ordinal).ToList();
        // What was chosen is an option too, with its name, although there is nothing of it here: a month, or what another tab knows.
        options.AddRange(chosen.Where(value => options.TrueForAll(option => option.Value != value))
            .Select(value => (filter.ByPeriod ? ReportMonths.Find(value) : null) ?? known?.Invoke(filter.Id, value)).OfType<ReportOption>());
        // The last month is the one people look for; the rest, by name.
        return filter.ByPeriod ? [.. options.OrderByDescending(option => option.Value, StringComparer.Ordinal)]
            : [.. options.Order(Comparer<ReportOption>.Create((first, second) => texts.Compare(first.Label, second.Label, Loose)))];
    }

    private IEnumerable<ReportAppliedFilter> Applied(ReportRows<TRow> given, Dictionary<string, IReadOnlyList<ReportOption>> options)
    {
        foreach (var filter in definition.Filters)
        {
            if (query.ValuesOf(filter.Id) is not { Count: > 0 } chosen) continue;
            var names = options.TryGetValue(filter.Id, out var known) ? NamesOf(known, chosen) : given.Names.GetValueOrDefault(filter.Id) ?? chosen;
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
        var measure = Measure(definition, total.Measure);
        var where = total.Choice is { } choice ? Has(choice.Filter, choice.Option) : total.Where;
        var counted = where is null ? rows : rows.FindAll(row => where(row));
        return new(total.Title, measure.Over(counted), measure.Unit, counted.Count, total.Choice, total.Detail?.Invoke(rows));
    }

    private IReadOnlyList<decimal?>? Foot(List<TRow> listed) => listed.Count == 0 || !definition.Columns.Any(column => column.Added) ? null
        : [.. definition.Columns.Select(column => column.Added ? listed.Sum(row => column.Value(row).Raw as decimal? ?? 0) : (decimal?)null)];

    private Func<TRow, bool> Has(string filter, string option)
    {
        var of = Look(definition, filter);
        return row => of(row).Any(own => own.Value == option);
    }

    private ReportSeries Chart(ReportChart chart, ReportChartInfo info, List<TRow> rows, Dictionary<string, IReadOnlyList<ReportOption>> options)
    {
        var (measure, filter) = (Measure(definition, chart.Measure), Filter(definition, chart.Filter));
        var marks = chart.Highlight is { } highlight ? Has(highlight.Filter, highlight.Option) : null;
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Count; index++)
            foreach (var option in filter.Of!(rows[index]))
            {
                if (!groups.TryGetValue(option.Value, out var group)) groups.Add(option.Value, group = new(option, []));
                group.Rows.Add(index);
            }

        decimal Value(IEnumerable<int> of) => measure.Over([.. of.Select(index => rows[index])]);
        ReportBar Bar(ReportOption? option, IReadOnlyCollection<int> of, int rest = 0) =>
            new(option, Value(of), 0, null, rest, marks is null ? 0 : Value(of.Where(index => marks(rows[index]))));

        var whole = measure.Adds ? measure.Over(rows) : 0;
        var own = filter.Options is null && filter.OptionsFrom is null ? null : options[filter.Id];
        var bars = filter.ByPeriod ? Periods(own, groups, Bar) : Distribution(own, groups, query.ValuesOf(filter.Id), Bar);
        var longest = bars.Select(bar => bar.Value).DefaultIfEmpty().Max();
        // A share says something only of parts that add up to the whole, all on the same side.
        var shared = !filter.ByPeriod && whole > 0 && bars.TrueForAll(bar => bar.Value >= 0);
        return new(info, measure.Unit,
            [.. bars.Select(bar => bar with { Size = longest > 0 && bar.Value > 0 ? (double)(bar.Value / longest) : 0, Share = shared ? bar.Value * 100 / whole : null })]);
    }

    private static List<ReportBar> Periods(IReadOnlyList<ReportOption>? own, Dictionary<string, Group> groups, Func<ReportOption?, IReadOnlyCollection<int>, int, ReportBar> bar) =>
        [.. (own ?? ReportMonths.Between(groups.Keys, MaximumPeriods)).Select(period => bar(period, groups.TryGetValue(period.Value, out var group) ? group.Rows : [], 0))];

    private List<ReportBar> Distribution(IReadOnlyList<ReportOption>? own, Dictionary<string, Group> groups, IReadOnlyList<string> chosen,
        Func<ReportOption?, IReadOnlyCollection<int>, int, ReportBar> bar)
    {
        var bars = groups.Values.Select(group => bar(group.Option, group.Rows, 0));
        // The options with an order of their own keep it; the rest go from the largest.
        var ordered = own is not null
            ? bars.OrderBy(bar => own.TakeWhile(option => option.Value != bar.Option!.Value).Count()).ToArray()
            : [.. bars.OrderByDescending(bar => bar.Value).ThenBy(bar => bar.Option!.Label, Comparer<string>.Create((first, second) => texts.Compare(first, second, Loose)))];
        if (ordered.Length <= MaximumBars) return [.. ordered];
        // What is chosen has its place, in the same order: on the screen it is what stands out among the others.
        var shown = ordered.OrderByDescending(bar => chosen.Contains(bar.Option!.Value, StringComparer.Ordinal)).Take(MaximumBars - 1).ToHashSet();
        // What does not fit is measured over its rows, each one once: a row can be in several options.
        var rest = ordered.Where(bar => !shown.Contains(bar)).ToArray();
        return [.. ordered.Where(shown.Contains), bar(null, [.. rest.SelectMany(left => groups[left.Option!.Value].Rows).Distinct()], rest.Length)];
    }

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
