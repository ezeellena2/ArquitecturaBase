using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Tests.Shared.Reports;

namespace ArquitecturaBase.Application.UnitTests.Services.Reports;

public sealed class ReportServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_report_that_is_not_installed_does_not_exist_and_one_without_its_permission_is_forbidden()
    {
        var fixture = new ReportFixture();

        Assert.Equal(ReportErrors.NotFound, (await fixture.Reports.GetAsync("another", Ct)).Error);
        Assert.Equal(ReportErrors.NotFound, (await fixture.Reports.SearchAsync("another", Search(), Ct)).Error);
        fixture.Grant(SalesReport.Export);
        // Exporting without seeing it opens nothing.
        Assert.Equal(ReportErrors.Forbidden, (await fixture.Reports.GetAsync(SalesReport.ReportKey, Ct)).Error);
        Assert.Equal(ReportErrors.Forbidden, (await fixture.Reports.SearchAsync(SalesReport.ReportKey, Search(), Ct)).Error);
    }

    [Theory]
    [InlineData("es", "Ábaco|Pagos|Ventas", "Comercial")]
    [InlineData("en", "Abacus|Sales|Zones", "Sales team")]
    public async Task The_list_has_what_the_account_can_see_by_name_with_the_area_of_each_one(string culture, string titles, string area)
    {
        using var scope = new CultureScope(culture);
        var fixture = new ReportFixture(others: [new NamedReport("payments", "payments.read", "Pagos", "Zones"), new NamedReport("abacus", "abacus.read", "Ábaco", "Abacus"),
            new NamedReport("secret", "secret.read", "Caja", "Cash")]);
        fixture.Grant(SalesReport.View, "payments.read", "abacus.read", "secret.read.export");

        var listed = (await fixture.Reports.ListAsync(Ct)).Value;

        Assert.Equal(titles.Split('|'), listed.Select(report => report.Title));
        Assert.Equal(new ReportArea(area, "🛒"), listed.Single(report => report.Key == SalesReport.ReportKey).Area);
        Assert.All(listed.Where(report => report.Key != SalesReport.ReportKey), report => Assert.Equal(new("Caja", "🧾"), report.Area));
    }

    [Fact]
    public async Task Whoever_can_see_no_report_gets_an_empty_list()
    {
        var fixture = new ReportFixture();
        fixture.Grant(SalesReport.Export);

        Assert.Empty((await fixture.Reports.ListAsync(Ct)).Value);
    }

    [Theory]
    [InlineData("es", "Ventas", "Todos los vendedores", "artículos")]
    [InlineData("en-US", "Sales", "Any salesperson", "items")]
    public async Task The_sheet_goes_in_the_language_of_the_request(string culture, string title, string any, string detail)
    {
        using var scope = new CultureScope(culture);

        var report = (await new ReportFixture().Reports.GetAsync(SalesReport.ReportKey, Ct)).Value;

        var tab = Assert.Single(report.Tabs);
        Assert.Equal((title, any, detail), (report.Title, tab.Filters[0].Any, tab.Detail!.Many));
        Assert.Equal((10_000, true), (report.MaximumRecords, report.CanExport));
    }

    [Fact]
    public async Task Whoever_can_only_see_it_is_told_that_it_cannot_export()
    {
        var fixture = new ReportFixture();
        fixture.Grant(SalesReport.View);

        Assert.False((await fixture.Reports.GetAsync(SalesReport.ReportKey, Ct)).Value.CanExport);
    }

    [Fact]
    public async Task A_page_comes_written_with_the_totals_and_the_charts_of_everything_that_matches()
    {
        using var scope = new CultureScope("es");

        var found = (await new ReportFixture().Reports.SearchAsync(SalesReport.ReportKey, Search() with { Page = 2, PageSize = 50 }, Ct)).Value;

        Assert.Equal((2, 50, 120, 50), (found.Page.Page, found.Page.PageSize, found.Page.TotalCount, found.Page.Items.Count));
        // Nine columns in sight; the hidden ones do not travel.
        Assert.All(found.Page.Items, row => Assert.Equal(9, row.Cells.Count));
        var sale = SalesReport.Sample.Single(sale => sale.Number == found.Page.Items[0].Key);
        Assert.Equal([sale.Number, sale.Date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture), sale.Customer], found.Page.Items[0].Cells.Take(3).Select(cell => cell.Text));
        Assert.Equal(sale.Amount.ToString("#,0.00", System.Globalization.CultureInfo.GetCultureInfo("es-AR")), found.Page.Items[0].Cells[5].Text);
        var overdue = found.Page.Items.SelectMany(row => row.Cells).First(cell => cell.Text == "Vencida");
        Assert.Equal(ReportTone.Danger, overdue.Tone);
        var total = SalesReport.Sample.Sum(sale => sale.Amount);
        Assert.Equal(new ReportTotalResponse("Vendido", "$ " + total.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("es-AR")), "120 ventas"), found.Totals[0]);
        Assert.Equal("Otras 4 opciones", found.Charts[1].Bars[^1].Label);
        Assert.Equal(("12/2026", true), (found.Charts[0].Bars[^1].Label, found.Charts[0].Bars[^1].Brief.EndsWith(" M", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_screen_goes_past_what_a_file_takes_so_that_there_are_options_to_narrow_it()
    {
        var fixture = new ReportFixture(SalesReport.Sales(10_001));

        var last = (await fixture.Reports.SearchAsync(SalesReport.ReportKey, Search() with { Page = 501 }, Ct)).Value;
        var beyond = (await fixture.Reports.SearchAsync(SalesReport.ReportKey, Search() with { Page = PagedRequest.MaxPage, PageSize = PagedRequest.MaxPageSize }, Ct)).Value;

        Assert.Equal((10_001, 1), (last.Page.TotalCount, last.Page.Items.Count));
        Assert.All(last.Options, options => Assert.NotEmpty(options.Options));
        Assert.Equal((10_001, 0), (beyond.Page.TotalCount, beyond.Page.Items.Count));
        Assert.Equal(ReportErrors.TooManyRecords, (await new ReportFixture(SalesReport.Sales(100_001)).Reports.SearchAsync(SalesReport.ReportKey, Search(), Ct)).Error);
    }

    [Fact]
    public async Task One_record_is_counted_in_singular()
    {
        using var scope = new CultureScope("es");

        var found = (await new ReportFixture([SalesReport.Sample[0]]).Reports.SearchAsync(SalesReport.ReportKey, Search(), Ct)).Value;

        Assert.Equal("1 venta", found.Totals[0].Detail);
    }

    [Fact]
    public async Task A_page_or_a_filter_out_of_shape_is_told_on_its_field()
    {
        var fixture = new ReportFixture();

        var size = Assert.IsType<ValidationError>((await fixture.Reports.SearchAsync(SalesReport.ReportKey, Search() with { PageSize = 500 }, Ct)).Error);
        var repeated = Assert.IsType<ValidationError>((await fixture.Reports.SearchAsync(SalesReport.ReportKey,
            new(new Dictionary<string, IReadOnlyList<string>> { ["branch"] = ["norte", "norte"] }), Ct)).Error);

        Assert.Equal(["pageSize"], size.Errors.Keys);
        Assert.Equal(["filters"], repeated.Errors.Keys);
    }

    [Fact]
    public async Task The_sheet_brings_every_tab_with_what_its_screen_needs_before_reading()
    {
        using var scope = new CultureScope("es");

        var report = (await Collections().Reports.GetAsync(CollectionsReport.ReportKey, Ct)).Value;

        Assert.Equal(["A cobrar", "Por cliente", "Cajas", "Recibos sin cargar"], report.Tabs.Select(tab => tab.Name));
        var first = report.Tabs[0];
        Assert.Equal(("Facturas a cobrar", 4, "No hay facturas a cobrar."), (first.Title, first.Totals, first.Empty));
        Assert.Equal([(true, null), (false, new ReportLegend("Vencido", "Al día"))], first.Charts.Select(chart => (chart.ByPeriod, chart.Legend)));
        Assert.Equal(new ReportOrderTexts("lo más urgente primero", "lo menos urgente primero"), first.Columns.Single(column => column.Id == "state").OrderTexts);
        Assert.Equal((0, 0, null), (report.Tabs[1].Totals, report.Tabs[1].Charts.Count, report.Tabs[1].Empty));
    }

    [Fact]
    public async Task A_tab_comes_with_its_line_below_how_many_the_others_have_and_what_its_totals_and_its_bars_filter()
    {
        using var scope = new CultureScope("es");

        var found = (await Collections().Reports.SearchAsync(CollectionsReport.ReportKey, Search(), Ct)).Value;

        Assert.Equal("Datos del 23/12/2026, 8:40", found.DataFrom);
        Assert.Equal("2 de menos de $ 100 suman $ 80 y no se listan", found.Note);
        Assert.Equal([new("missing", 3)], found.Counts);
        Assert.Equal([null, new("state", "overdue"), new("state", "soon"), null], found.Totals.Select(total => total.Choice));
        Assert.EndsWith(" directo", found.Totals[3].Detail, StringComparison.Ordinal);
        Assert.Equal("4 facturas", found.Totals[1].Detail);
        var shop = found.Charts[1].Bars.Single(bar => bar.Label == "Taller Demo");
        Assert.Equal(new ReportMarkResponse(88_240, "88.240"), shop.Marked);
        Assert.Null(found.Charts[1].Bars.Single(bar => bar.Label == "Ferretería Demo").Marked);
        Assert.Equal(new ReportLegend("Vencido", "Al día"), found.Charts[1].Legend);
    }

    [Theory]
    [InlineData("es", "2.697.200", "354.000", "3.051.200")]
    [InlineData("en", "2,697,200", "354,000", "3,051,200")]
    public async Task The_row_of_totals_is_of_every_record_and_not_of_the_page(string culture, string cash, string checks, string total)
    {
        using var scope = new CultureScope(culture);

        var boxes = (await Collections().Reports.SearchAsync(CollectionsReport.ReportKey, Search() with { Tab = "boxes", PageSize = 1 }, Ct)).Value;

        Assert.Single(boxes.Page.Items);
        Assert.Equal(["Total (4)", cash, checks, null, total], boxes.Foot!.Select(cell => cell.Text));
        Assert.Null((await Collections().Reports.SearchAsync(CollectionsReport.ReportKey, Search(), Ct)).Value.Foot);
    }

    [Fact]
    public async Task What_a_record_does_not_have_goes_with_the_words_of_its_column()
    {
        using var scope = new CultureScope("es");

        var boxes = (await Collections().Reports.SearchAsync(CollectionsReport.ReportKey, Search() with { Tab = "boxes" }, Ct)).Value;
        var pending = (await Collections().Reports.SearchAsync(CollectionsReport.ReportKey, Search() with { Search = "F-2008" }, Ct)).Value;

        Assert.All(boxes.Page.Items, row => Assert.Equal(new("Sin dato", ReportTone.Muted), row.Cells[3]));
        // Without words of its own the screen puts its line.
        Assert.Equal(new(null, ReportTone.Neutral), Assert.Single(pending.Page.Items).Cells[4]);
    }

    [Fact]
    public async Task A_record_opens_with_all_its_data_every_decimal_and_what_it_has_inside()
    {
        using var scope = new CultureScope("es");
        var fixture = Collections();

        var opened = (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("F-2004"), Ct)).Value;

        Assert.Equal(("Factura F-2004", new ReportCellResponse("Vencido", ReportTone.Danger)), (opened.Title, opened.State));
        // Without its number, which is in how it is called, nor its state, which goes beside it, and with the year the table leaves out.
        Assert.Equal(["Cliente: Taller Demo", "Sucursal: Centro", "A cobrar ($): 88.240,00", "Vence: 05/12/2026", "Se gestiona con: Estudio Sur Demo", "Facturado ($): 176.480,00",
            "Cobrado ($): 88.240,00", "Año: 2025"], opened.Data.Select(datum => datum.Title + ": " + datum.Value.Text));
        Assert.Equal(("Recibos (6)", 6), (opened.Inside!.Title, opened.Inside.Rows.Count));
        Assert.Equal([false, false, true, true], opened.Inside.Columns.Select(column => column.Numeric));
        Assert.Equal(new("Sin cargar", ReportTone.Warning), opened.Inside.Rows[^1][3]);
    }

    [Fact]
    public async Task A_record_is_opened_as_its_tab_calls_it_and_without_a_state_when_it_has_none()
    {
        using var scope = new CultureScope("es");
        var fixture = Collections();

        var customer = (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("Imprenta Demo|Estudio Norte Demo") with { Tab = "customers" }, Ct)).Value;
        var box = (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("Centro", ("year", ["2025"])) with { Tab = "boxes" }, Ct)).Value;

        Assert.Equal(("Imprenta Demo, Estudio Norte Demo", "Facturas (2)"), (customer.Title, customer.Inside!.Title));
        Assert.Equal(("Caja Centro", null, null), (box.Title, box.State, box.Inside));
        // It is read as the list was: with the year that is chosen.
        Assert.Equal("77.800,00", box.Data[0].Value.Text);
        Assert.Equal(new("Sin dato", ReportTone.Muted), box.Data[2].Value);
    }

    [Fact]
    public async Task A_record_that_is_no_longer_in_the_list_is_told_and_it_opens_only_for_whoever_can_see_the_report()
    {
        var fixture = Collections();

        Assert.Equal(ReportErrors.RecordNotFound, (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("F-0000"), Ct)).Error);
        Assert.Equal(ReportErrors.RecordNotFound, (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("F-2004", ("branch", ["norte"])), Ct)).Error);
        Assert.Equal(["record"], Assert.IsType<ValidationError>((await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open(" "), Ct)).Error).Errors.Keys);
        Assert.Equal(ReportErrors.NotFound, (await fixture.Reports.OpenAsync("another", Open("F-2004"), Ct)).Error);
        fixture.Grant(SalesReport.Export);
        Assert.Equal(ReportErrors.Forbidden, (await fixture.Reports.OpenAsync(CollectionsReport.ReportKey, Open("F-2004"), Ct)).Error);
    }

    [Fact]
    public async Task The_source_is_told_when_what_is_inside_is_needed_and_when_to_read_again()
    {
        var source = new Asked();
        var fixture = new ReportFixture(source: source);

        await fixture.Reports.SearchAsync(Asked.ReportKey, Search(), Ct);
        await fixture.Reports.SearchAsync(Asked.ReportKey, Search() with { Refresh = true }, Ct);
        await fixture.Reports.OpenAsync(Asked.ReportKey, Open("1"), Ct);
        ExportReportRequest excel = new(ReportFile.Excel, new Dictionary<string, IReadOnlyList<string>>());
        await fixture.Exports.ExportAsync(Asked.ReportKey, excel, Ct);
        await fixture.Exports.ExportAsync(Asked.ReportKey, excel with { Detail = true }, Ct);
        // The dialog says how many rows the file with a row of each would have.
        await fixture.Exports.PreviewAsync(Asked.ReportKey, excel, 1, Ct);

        Assert.Equal([(false, false), (false, true), (true, false), (false, false), (true, false), (true, false)], source.Queries.Select(query => (query.WithDetail, query.Refresh)));
    }

    /// <summary>The test report, keeping what it was asked.</summary>
    private sealed class Asked : IReportSource
    {
        public const string ReportKey = SalesReport.ReportKey;
        private readonly SalesReport sales = new(null, false);
        public List<ReportQuery> Queries { get; } = [];
        public string Key => sales.Key;
        public string ViewPermission => sales.ViewPermission;
        public string ExportPermission => sales.ExportPermission;
        public ReportDescription Describe(string culture) => sales.Describe(culture);

        public Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return sales.ReadAsync(query, cancellationToken);
        }
    }

    private static SearchReportRequest Search() => new(new Dictionary<string, IReadOnlyList<string>>());

    private static OpenReportRecordRequest Open(string record, params (string Id, string[] Values)[] filters) =>
        new(record, filters.ToDictionary(filter => filter.Id, filter => (IReadOnlyList<string>)filter.Values, StringComparer.Ordinal));

    private static ReportFixture Collections() => new(source: new CollectionsReport());

    /// <summary>A report of another area, which only answers how it is called: the list reads no rows.</summary>
    private sealed class NamedReport(string key, string permission, string spanish, string english) : ReportSource<string>
    {
        public override string Key => key;
        public override string ViewPermission => permission;
        public override string ExportPermission => permission + ".export";
        protected override ReportArea Area(string culture) => new("Caja", "🧾");

        protected override ReportDefinition<string> Define(string culture) =>
            new() { Title = culture == "en" ? english : spanish, One = "x", Many = "x", Key = row => row, Columns = [Text("name", "x", row => row)] };

        protected override Task<Result<ReportRows<string>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
