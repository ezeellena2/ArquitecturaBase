using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Lighthouse.Models;
using ArquitecturaBase.Domain.Modules.Lighthouse;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Channels;

/// <summary>A report of a private module: only its sheet and where its rows come from (docs/guides/agregar-un-reporte.md).</summary>
internal sealed class SignalReport(ISignalReader signals, TimeProvider clock) : ReportSource<SignalRow>
{
    public override string Key => "lighthouse-signals";
    public override string ViewPermission => LighthousePermissions.Read;
    public override string ExportPermission => LighthousePermissions.Export;

    protected override ReportArea Area(string culture) => new(LighthouseTexts.Get("Report.Area", culture), "🧭");

    protected override ReportDefinition<SignalRow> Define(string culture)
    {
        string T(string key) => LighthouseTexts.Get("Report." + key, culture);
        return new()
        {
            Title = T("Title"),
            One = T("One"),
            Many = T("Many"),
            Key = signal => signal.Code,
            Sort = "code",
            Columns =
            [
                Code("code", T("Code"), signal => signal.Code),
                Text("coast", T("Coast"), signal => signal.Coast),
                Number("range", T("Range"), signal => signal.RangeKm),
            ],
            Filters = [Choice("coast", T("Coast"), T("AnyCoast"), signal => new(signal.Coast, signal.Coast)) with { Pinned = true }],
            Measures = [Count("count", T("Count"))],
            Totals = [new(T("Total"), "count")],
        };
    }

    protected override async Task<Result<ReportRows<SignalRow>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) =>
        new ReportRows<SignalRow>(await signals.ListAsync(cancellationToken), clock.GetUtcNow().UtcDateTime);
}
