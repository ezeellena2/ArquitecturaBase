using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>A tab of a report, whatever its rows are. The way to write one is <see cref="ReportTab{TData, TRow}"/>.</summary>
public interface IReportTab<TData>
{
    /// <summary>Its name in the address: lower case, digits and hyphens. No other tab of the report has it.</summary>
    string Id { get; }

    /// <summary>It says how many records it has, also from the other tabs: for what is waiting for someone.</summary>
    bool Counted { get; }

    ReportTabDescription Describe(string culture);

    /// <summary>Whether what was asked belongs to its sheet.</summary>
    bool Accepts(ReportQuery query);

    /// <summary>What it says, with <paramref name="known"/> to name an option chosen in another tab, by its filter and its value.</summary>
    Result<ReportReading> Read(ReportData<TData> data, ReportDescription report, ReportQuery query, Func<string, string, ReportOption?> known, CancellationToken cancellationToken);

    /// <summary>An option of one of its filters, by its value, if it has something of it.</summary>
    ReportOption? Find(TData content, ReportQuery query, string filter, string value);

    /// <summary>How many records it lists with those filters.</summary>
    int Count(TData content, ReportQuery query);
}

/// <summary>
/// A tab of a <see cref="TabbedReportSource{TData}"/>: its sheet (<see cref="ReportSheet{TRow}.Define"/>) and which rows it takes from what
/// the report read (<see cref="Rows"/>). The rest is calculated as in any report.
/// </summary>
public abstract class ReportTab<TData, TRow> : ReportSheet<TRow>, IReportTab<TData>
{
    private static readonly Dictionary<string, IReadOnlyList<ReportOption>> NoOptions = [];

    public abstract string Id { get; }
    public virtual bool Counted => false;

    /// <summary>What its tab says: «A cobrar».</summary>
    protected abstract string Name(string culture);

    /// <summary>
    /// Its rows, in the order two equal ones keep. A filter that is declared without saying where it looks is applied here, such as the one
    /// that narrows what each row adds up.
    /// </summary>
    protected abstract IReadOnlyList<TRow> Rows(TData content, ReportQuery query);

    /// <summary>The options of the filters <see cref="Rows"/> applies, by their id.</summary>
    protected virtual IReadOnlyDictionary<string, IReadOnlyList<ReportOption>> Options(TData content, string culture) => NoOptions;

    public ReportTabDescription Describe(string culture) => ReportCalculation<TRow>.Describe(Define(culture), Id, Name(culture));

    bool IReportTab<TData>.Accepts(ReportQuery query) => Calculation(query).Accepts();

    Result<ReportReading> IReportTab<TData>.Read(ReportData<TData> data, ReportDescription report, ReportQuery query, Func<string, string, ReportOption?> known,
        CancellationToken cancellationToken) =>
        Calculation(query, known).Read(new(Rows(data.Content, query), data.ReadAtUtc) { FromOtherSystem = data.FromOtherSystem, Options = Options(data.Content, query.Culture) },
            report, report.Tabs.Single(tab => tab.Id == Id), cancellationToken);

    ReportOption? IReportTab<TData>.Find(TData content, ReportQuery query, string filter, string value) => Calculation(query).Find(Rows(content, query), filter, value);

    int IReportTab<TData>.Count(TData content, ReportQuery query) => Calculation(query).Count(Rows(content, query));

    private ReportCalculation<TRow> Calculation(ReportQuery query, Func<string, string, ReportOption?>? known = null) => new(Define(query.Culture), query, known);
}
