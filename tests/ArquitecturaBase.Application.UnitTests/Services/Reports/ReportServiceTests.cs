using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Common.Pagination;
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
        Assert.All(listed.Where(report => report.Key != SalesReport.ReportKey), report => Assert.Null(report.Area));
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

        Assert.Equal((title, any, detail), (report.Title, report.Filters[0].Any, report.Detail!.Many));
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

    private static SearchReportRequest Search() => new(new Dictionary<string, IReadOnlyList<string>>());

    /// <summary>A report without an area, which only answers how it is called: the list reads no rows.</summary>
    private sealed class NamedReport(string key, string permission, string spanish, string english) : ReportSource<string>
    {
        public override string Key => key;
        public override string ViewPermission => permission;
        public override string ExportPermission => permission + ".export";

        protected override ReportDefinition<string> Define(string culture) =>
            new() { Title = culture == "en" ? english : spanish, One = "x", Many = "x", Key = row => row, Columns = [Text("name", "x", row => row)] };

        protected override Task<Result<ReportRows<string>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
