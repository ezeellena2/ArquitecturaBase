using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// A report from its sheet and its rows (ADR 0055): whoever writes one says what it has (<see cref="ReportSheet{TRow}.Define"/>) and
/// where its rows come from (<see cref="ListAsync"/>), and the filters, the search, the order, the totals and the charts are calculated
/// here, once, for the screen and for every file. One that answers several questions has a tab for each: <see cref="TabbedReportSource{TData}"/>.
/// </summary>
/// <remarks>
/// There are two ways to list. The rows that arrive whole, such as the ones of another system, are filtered and ordered here. A
/// listing that already filters and orders in its own query keeps doing it: its filters and its search are declared without
/// saying where they look, its order with <see cref="ReportDefinition{TRow}.SourceSorts"/>, and it names what was chosen.
/// </remarks>
public abstract class ReportSource<TRow> : ReportSheet<TRow>, IReportSource
{
    public abstract string Key { get; }
    public abstract string ViewPermission { get; }
    public abstract string ExportPermission { get; }

    /// <summary>Whose menu it goes in.</summary>
    protected abstract ReportArea Area(string culture);

    protected abstract Task<Result<ReportRows<TRow>>> ListAsync(ReportQuery query, CancellationToken cancellationToken);

    public ReportDescription Describe(string culture) => Describe(Define(culture), culture);

    public async Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var definition = Define(query.Culture);
        var calculation = new ReportCalculation<TRow>(definition, query);
        if (query.Tab is not (null or ReportDescription.OnlyTab) || !calculation.Accepts()) return ReportErrors.RequestInvalid;
        var listed = await ListAsync(query, cancellationToken);
        if (listed.IsFailure) return listed.Error;
        var report = Describe(definition, query.Culture);
        return calculation.Read(listed.Value, report, report.Tabs[0], cancellationToken);
    }

    private ReportDescription Describe(ReportDefinition<TRow> definition, string culture) =>
        new(definition.Title, Area(culture), [ReportCalculation<TRow>.Describe(definition, ReportDescription.OnlyTab, definition.Title)]);
}
