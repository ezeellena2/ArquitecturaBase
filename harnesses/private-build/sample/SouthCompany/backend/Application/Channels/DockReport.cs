using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Modules.Harbor.Models;
using ArquitecturaBase.Domain.Modules.Harbor;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Harbor.Channels;

internal sealed class DockReport(TimeProvider clock) : ReportSource<DockRow>
{
    private static readonly DockRow[] Docks = [new("D-1", 120), new("D-2", 80)];

    public override string Key => "harbor-docks";
    public override string ViewPermission => HarborPermissions.Read;
    public override string ExportPermission => HarborPermissions.Export;

    protected override ReportArea Area(string culture) => new(HarborTexts.Get("Report.Area", culture), "⚓");

    protected override ReportDefinition<DockRow> Define(string culture)
    {
        string T(string key) => HarborTexts.Get("Report." + key, culture);
        return new()
        {
            Title = T("Title"),
            One = T("One"),
            Many = T("Many"),
            Key = dock => dock.Code,
            Sort = "code",
            Columns = [Code("code", T("Code"), dock => dock.Code), Number("length", T("Length"), dock => dock.LengthMeters)],
            Measures = [Count("count", T("Count"))],
            Totals = [new(T("Total"), "count")],
        };
    }

    protected override Task<Result<ReportRows<DockRow>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<Result<ReportRows<DockRow>>>(new ReportRows<DockRow>(Docks, clock.GetUtcNow().UtcDateTime));
}
