using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// A report from its sheet and its rows (ADR 0055): whoever writes one says what it has (<see cref="Define"/>) and where its rows come
/// from (<see cref="ListAsync"/>), and the filters, the search, the order, the totals and the charts are calculated here, once, for
/// the screen and for every file.
/// </summary>
/// <remarks>
/// There are two ways to list. The rows that arrive whole, such as the ones of another system, are filtered and ordered here. A
/// listing that already filters and orders in its own query keeps doing it: its filters and its search are declared without
/// saying where they look, its order with <see cref="ReportDefinition{TRow}.SourceSorts"/>, and it names what was chosen.
/// </remarks>
public abstract class ReportSource<TRow> : IReportSource
{
    public abstract string Key { get; }
    public abstract string ViewPermission { get; }
    public abstract string ExportPermission { get; }

    /// <summary>The sheet, with its texts in the language asked for («es» or «en»).</summary>
    protected abstract ReportDefinition<TRow> Define(string culture);

    protected abstract Task<Result<ReportRows<TRow>>> ListAsync(ReportQuery query, CancellationToken cancellationToken);

    public ReportDescription Describe(string culture) => ReportCalculation<TRow>.Describe(Define(culture));

    public async Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var calculation = new ReportCalculation<TRow>(Define(query.Culture), query);
        if (!calculation.Accepts()) return ReportErrors.RequestInvalid;
        var listed = await ListAsync(query, cancellationToken);
        return listed.IsFailure ? listed.Error : calculation.Read(listed.Value, cancellationToken);
    }

    // The pieces of a sheet, for its own rows: Text("customer", "Cliente", sale => sale.Customer).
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

    protected static ReportMeasure<TRow> Sum(string id, string title, Func<TRow, decimal> value, ReportUnit? unit = null) =>
        new(id, title, rows => rows.Sum(value)) { Unit = unit ?? new(0) };

    /// <summary>How many records there are.</summary>
    protected static ReportMeasure<TRow> Count(string id, string title) => new(id, title, rows => rows.Count);
}
