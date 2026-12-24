using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// A report that answers several questions over the same data, with a tab for each: a single screen, a single place in the menu and a
/// single permission. The data are read once (<see cref="LoadAsync"/>) and every tab takes its rows from them.
/// </summary>
/// <remarks>
/// Two filters with the same id in two tabs are the same one: what is chosen in one stays when going to the other. That is why what is
/// asked can bring the filters of any tab, and each one uses only its own.
/// </remarks>
public abstract class TabbedReportSource<TData> : IReportSource
{
    public abstract string Key { get; }
    public abstract string ViewPermission { get; }
    public abstract string ExportPermission { get; }

    protected abstract string Title(string culture);

    /// <summary>Whose menu it goes in.</summary>
    protected abstract ReportArea Area(string culture);

    /// <summary>In their order. It opens on the first one.</summary>
    protected abstract IReadOnlyList<IReportTab<TData>> Tabs { get; }

    /// <summary>
    /// What the tabs are made of. <see cref="ReportQuery.Tab"/> says which one is asked for, to leave out what only another one needs; the
    /// ones that say how many records they have always need theirs.
    /// </summary>
    protected abstract Task<Result<ReportData<TData>>> LoadAsync(ReportQuery query, CancellationToken cancellationToken);

    public ReportDescription Describe(string culture) => new(Title(culture), Area(culture), [.. Tabs.Select(tab => tab.Describe(culture))]);

    public async Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (tabs, report) = (Tabs, Describe(query.Culture));
        var tab = query.Tab is null ? tabs[0] : tabs.FirstOrDefault(tab => tab.Id == query.Tab);
        if (tab is null || query.Filters.Keys.Any(asked => report.Tabs.All(other => !Has(other, asked)))) return ReportErrors.RequestInvalid;
        var own = Own(tab);
        if (!tab.Accepts(own)) return ReportErrors.RequestInvalid;
        var data = await LoadAsync(own, cancellationToken);
        if (data.IsFailure) return data.Error;
        var content = data.Value.Content;
        var read = tab.Read(data.Value, report, own, Known, cancellationToken);
        if (read.IsFailure || !query.ForScreen) return read;
        // Each one with its own filters, which are the ones it opens with; what is searched stays in its tab.
        return read.Value with { Counts = tabs.Where(other => other.Counted).ToDictionary(other => other.Id, other => other.Count(content, Own(other) with { Search = null })) };

        ReportOption? Known(string filter, string value) =>
            tabs.Where(other => other.Id != tab.Id).Select(other => other.Find(content, Own(other), filter, value)).FirstOrDefault(found => found is not null);

        ReportQuery Own(IReportTab<TData> asked)
        {
            var sheet = report.Tabs.Single(other => other.Id == asked.Id);
            return query with { Tab = asked.Id, Filters = query.Filters.Where(filter => Has(sheet, filter.Key)).ToDictionary(StringComparer.Ordinal) };
        }
    }

    private static bool Has(ReportTabDescription tab, string filter) => tab.Filters.Any(own => own.Id == filter);
}
