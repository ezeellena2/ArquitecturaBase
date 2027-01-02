using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Tests.Shared.Reports;

namespace ArquitecturaBase.Application.UnitTests.Services.Reports;

public sealed class ReportExportServiceTests
{
    private static readonly CultureInfo Argentina = CultureInfo.GetCultureInfo("es-AR");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seeing_a_report_is_not_enough_to_export_it_nor_to_preview_its_files()
    {
        var fixture = new ReportFixture();
        fixture.Grant(SalesReport.View);

        Assert.Equal(ReportErrors.Forbidden, (await fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf(), Ct)).Error);
        Assert.Equal(ReportErrors.Forbidden, (await fixture.Exports.PreviewAsync(SalesReport.ReportKey, Excel(), 1, Ct)).Error);
        Assert.Null(fixture.Renderer.Report);
        Assert.Equal(ReportErrors.NotFound, (await fixture.Exports.ExportAsync("another", Pdf(), Ct)).Error);
    }

    [Fact]
    public async Task The_total_of_the_screen_is_the_one_of_the_pdf_and_the_sum_of_the_excel()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();
        var filters = Filters(("branch", ["norte", "sur"]), ("seller", ["Carla Paz", "Bruno Díaz", "Diego Luna"]));

        var screen = (await fixture.Reports.SearchAsync(SalesReport.ReportKey, new(filters), Ct)).Value;
        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf(filters), Ct);
        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel(filters), Ct);

        Assert.Equal(screen.Totals.Select(total => (total.Title, total.Value, (string?)total.Detail)), fixture.Renderer.Report!.Totals.Select(total => (total.Title, total.Value, total.Detail)));
        var sheet = Assert.Single(fixture.Workbooks.Request!.Sheets);
        var amount = sheet.Headers.ToList().IndexOf("Importe ($)");
        Assert.Equal(screen.Totals[0].Value, "$ " + sheet.Rows.Sum(row => (decimal)row[amount].Value!).ToString("#,0", Argentina));
        Assert.Equal(screen.Page.TotalCount, sheet.Rows.Count);
        Assert.Equal(screen.Page.TotalCount, fixture.Renderer.Report.Table!.Rows.Count);
        // The same order and the same charts, too.
        Assert.Equal(screen.Page.Items.Select(row => row.Key), fixture.Renderer.Report.Table.Rows.Take(20).Select(row => row[0].Text));
        Assert.Equal(screen.Charts.Select(chart => chart.Title), fixture.Renderer.Report.Charts.Select(chart => chart.Title));
    }

    [Fact]
    public async Task The_excel_has_typed_cells_and_takes_the_columns_in_sight_or_all_of_them()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();

        await using (var file = (await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel(), Ct)).Value.Content)
        {
            Assert.Equal(1, file.Length);
        }

        var sheet = fixture.Workbooks.Request!.Sheets[0];
        Assert.Equal(("Ventas", "dd/mm/yyyy", "dd/mm/yyyy\", \"h:mm"), (sheet.Name, sheet.DateFormat, sheet.DateTimeFormat));
        Assert.Equal(["Número", "Fecha", "Cliente", "Sucursal", "Vendedor", "Importe ($)", "A cobrar ($)", "Vence", "Estado"], sheet.Headers);
        Assert.Equal(["text", "date", "text", "text", "text", "decimal", "decimal", "date", "text"], sheet.Rows[0].Select(cell => cell.Kind));
        Assert.Equal("#,##0.00", sheet.Rows[0][5].Format);
        Assert.IsType<DateTime>(sheet.Rows[0][1].Value);

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel() with { Columns = ["amount", "number", "loadedAt"] }, Ct);

        // In the order of the report, whatever the order they were asked in.
        Assert.Equal(["Número", "Importe ($)", "Cargada"], fixture.Workbooks.Request!.Sheets[0].Headers);
        Assert.Equal("dateTime", fixture.Workbooks.Request.Sheets[0].Rows[0][2].Kind);
    }

    [Fact]
    public async Task A_moment_goes_in_the_zone_of_the_account_that_exports()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();
        var account = await fixture.Accounts.CreateAsync(Email.Create("ana@example.com").Value, null, false, "Ana", "es", Ct, "America/Argentina/Buenos_Aires");
        fixture.SignInAs(account.Id);

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel() with { Columns = ["loadedAt"] }, Ct);
        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf(), Ct);

        // Entered at 15:30 UTC, and read at 11:40 UTC.
        Assert.Equal(new TimeSpan(12, 30, 0), ((DateTime)fixture.Workbooks.Request!.Sheets[0].Rows[0][0].Value!).TimeOfDay);
        Assert.Equal("Datos del 23/12/2026, 8:40", fixture.Renderer.Report!.Moment);
    }

    [Fact]
    public async Task With_a_row_per_item_the_texts_repeat_and_only_the_numbers_of_the_item_go()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel() with { Detail = true }, Ct);

        var sheet = fixture.Workbooks.Request!.Sheets[0];
        // The amount of the sale would be added up once per item.
        Assert.Equal(["Número", "Fecha", "Cliente", "Sucursal", "Vendedor", "Vence", "Estado", "Artículo", "Cantidad", "Precio ($)"], sheet.Headers);
        Assert.Equal(SalesReport.Sample.Sum(sale => sale.Items.Count), sheet.Rows.Count);
        Assert.Equal(SalesReport.Sample.Sum(sale => sale.Items.Sum(item => item.Quantity)), sheet.Rows.Sum(row => (decimal)row[8].Value!));
        Assert.Equal(120, sheet.GroupStarts!.Count);
        Assert.All(sheet.GroupStarts.Skip(1), start => Assert.NotEqual(sheet.Rows[start - 1][0].Value, sheet.Rows[start][0].Value));
    }

    [Fact]
    public async Task With_a_row_per_item_a_record_without_any_keeps_its_own()
    {
        var fixture = new ReportFixture([SalesReport.Sample[0] with { Number = "V-0", Items = [] }, SalesReport.Sample[2]]);

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel() with { Detail = true }, Ct);

        var rows = fixture.Workbooks.Request!.Sheets[0].Rows;
        Assert.Equal(1 + SalesReport.Sample[2].Items.Count, rows.Count);
        Assert.All(rows.Single(row => "V-0".Equals(row[0].Value)).TakeLast(3), cell => Assert.Null(cell.Value));
    }

    [Fact]
    public async Task Data_of_another_system_say_in_each_row_when_they_were_read()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture(fromOtherSystem: true);

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Excel(), Ct);

        var sheet = fixture.Workbooks.Request!.Sheets[0];
        Assert.Equal("Datos del", sheet.Headers[^1]);
        // In the zone of the business, since the account has none of its own here: 11:40 UTC.
        Assert.All(sheet.Rows, row => Assert.Equal(new WorkbookCell("dateTime", new DateTime(2026, 12, 23, 8, 40, 0)), row[^1]));
    }

    [Fact]
    public async Task The_pdf_has_the_chosen_parts_the_whole_filters_and_the_brand_of_the_installation()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();
        fixture.Settings.Presentation = SystemPresentationResponse.Defaults with
        {
            Brand = new("Empresa Demo", "v1", null),
            Appearance = SystemAppearanceResponse.Defaults with { PrimaryColor = "#1F4E79", HeaderColor = "#1B2A49" },
        };
        fixture.Settings.Logo = new("branding/logo/a.png", "image/png", "v1");
        await fixture.Files.WriteAsync("branding/logo/a.png", new MemoryStream([9, 8]), "image/png", Ct);

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf(Filters(("seller", ["Elena Ríos", "Bruno Díaz", "Carla Paz", "Diego Luna"]))) with { Parts = [ReportPart.Totals, ReportPart.Charts], Search = "demo" }, Ct);

        var report = fixture.Renderer.Report!;
        Assert.Null(report.Table);
        Assert.Equal((4, 2), (report.Totals.Count, report.Charts.Count));
        // Only what a chart leaves out is drawn apart.
        Assert.Equal([.. Enumerable.Repeat(false, 7), true], report.Charts[1].Bars.Select(bar => bar.Rest));
        Assert.Equal([new("Vendedor", "Bruno Díaz, Carla Paz, Diego Luna, Elena Ríos"), new("Búsqueda", "demo")], report.Filters);
        Assert.Equal(("Empresa Demo", "#1F4E79", "#1B2A49"), (report.Brand.Name, report.Brand.BarColor, report.Brand.HeaderColor));
        Assert.Equal([9, 8], report.Brand.Logo!);
        Assert.Equal("Página 1 de 1.200", report.PageLabel(1, 1200));

        await fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf() with { Parts = [ReportPart.Table] }, Ct);

        Assert.Equal((0, 0), (fixture.Renderer.Report!.Totals.Count, fixture.Renderer.Report.Charts.Count));
        Assert.Equal(ReportPdfColumnKind.Number, fixture.Renderer.Report.Table!.Columns.Single(column => column.Title == "Importe ($)").Kind);
        Assert.Contains(fixture.Renderer.Report.Table.Rows, row => row[^1] == new ReportPdfCell("Vencida", ReportTone.Danger));
    }

    [Theory]
    [InlineData("es", "Ventas 23-12-2026, Bruno Díaz, Carla Paz y 2 más, Norte, Sur.pdf")]
    [InlineData("en-US", "Sales 12-23-2026, Bruno Díaz, Carla Paz and 2 more, Norte, Sur.pdf")]
    public async Task The_file_is_named_after_the_report_the_day_and_what_was_filtered(string culture, string expected)
    {
        using var scope = new CultureScope(culture);
        var filters = Filters(("seller", ["Elena Ríos", "Bruno Díaz", "Carla Paz", "Diego Luna"]), ("branch", ["norte", "sur"]));

        var exported = (await new ReportFixture().Exports.ExportAsync(SalesReport.ReportKey, Pdf(filters), Ct)).Value;
        var preview = (await new ReportFixture().Exports.PreviewAsync(SalesReport.ReportKey, Pdf(filters), 1, Ct)).Value;

        Assert.Equal((expected, "application/pdf"), (exported.FileName, exported.ContentType));
        Assert.Equal(expected, preview.FileName);
    }

    [Fact]
    public async Task A_name_keeps_only_what_every_computer_accepts_and_does_not_grow_without_end()
    {
        using var scope = new CultureScope("es");
        var sale = SalesReport.Sample[0] with { Customer = "Ana / Beto: \"Hijos\" <" + new string('x', 150) + ">", Branch = "A?B*|\\" };

        var name = (await new ReportFixture([sale]).Exports.ExportAsync(SalesReport.ReportKey,
            Excel(Filters(("branch", [sale.Branch.ToLowerInvariant()]), ("customer", [sale.Customer]))), Ct)).Value.FileName;

        Assert.Equal("Ventas 23-12-2026, A B.xlsx", name);
    }

    [Fact]
    public async Task The_preview_says_what_goes_out_and_shows_the_sheet_or_the_first_rows()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture();
        var filters = Filters(("branch", ["norte"]));

        var pdf = (await fixture.Exports.PreviewAsync(SalesReport.ReportKey, Pdf(filters), 2, Ct)).Value;
        var excel = (await fixture.Exports.PreviewAsync(SalesReport.ReportKey, Excel() with { Detail = true }, 1, Ct)).Value;

        Assert.Equal((2, 2, 3), (fixture.Renderer.Page!.Value, pdf.Sheet!.Number, pdf.Sheet.Count));
        Assert.Null(pdf.Rows);
        Assert.Equal((30, (int?)SalesReport.Sample.Where(sale => sale.Branch == "Norte").Sum(sale => sale.Items.Count)), (pdf.Records, pdf.DetailRows));
        Assert.Equal(("Sucursal", "Norte"), (pdf.Filters[0].Title, pdf.Filters[0].Names[0]));
        Assert.Null(excel.Sheet);
        Assert.Equal((20, 10), (excel.Rows!.Items.Count, excel.Rows.Columns.Count));
        Assert.Equal([false, false, false, false, false, false, false, false, true, true], excel.Rows.Columns.Select(column => column.Numeric));
        // Newest first: the sale of 22/12/2026 has one item and the next one, two.
        Assert.Equal([true, true, false], excel.Rows.Items.Take(3).Select(row => row.Starts));
        Assert.Equal("22/12/2026", excel.Rows.Items[0].Cells[1]);
        Assert.Null(fixture.Workbooks.Request);
    }

    [Fact]
    public async Task What_the_report_does_not_offer_cannot_be_asked_for()
    {
        var fixture = new ReportFixture();
        foreach (var request in new[] { Excel() with { Columns = ["color"] }, Excel() with { Columns = [] }, Pdf() with { Parts = [] }, Pdf() with { Detail = true }, Pdf(Filters(("color", ["rojo"]))) })
            Assert.Equal(ReportErrors.RequestInvalid, (await fixture.Exports.ExportAsync(SalesReport.ReportKey, request, Ct)).Error);
        // What another tab has does not count either.
        var tabs = new ReportFixture(source: new CollectionsReport());
        foreach (var request in new[] { Pdf() with { Tab = "another" }, Pdf() with { Tab = "customers", Parts = [ReportPart.Charts] }, Excel() with { Tab = "boxes", Detail = true }, Excel() with { Tab = "boxes", Columns = ["number"] } })
            Assert.Equal(ReportErrors.RequestInvalid, (await tabs.Exports.ExportAsync(CollectionsReport.ReportKey, request, Ct)).Error);
    }

    [Fact]
    public async Task A_tab_is_exported_with_its_name_its_marks_its_legend_and_its_line_below()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture(source: new CollectionsReport());

        var pdf = (await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Pdf(), Ct)).Value;

        var report = fixture.Renderer.Report!;
        Assert.Equal(("Cobranzas · Facturas a cobrar", "Facturas a cobrar 23-12-2026.pdf"), (report.Title, pdf.FileName));
        Assert.Equal((14, "2 de menos de $ 100 suman $ 80 y no se listan"), (report.Table!.Rows.Count, report.Table.Note));
        Assert.Equal([null, new ReportLegend("Vencido", "Al día")], report.Charts.Select(chart => chart.Legend));
        Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0], report.Charts[0].Bars.Select(bar => bar.Marked));
        var shop = report.Charts[1].Bars.Single(bar => bar.Label == "Taller Demo");
        Assert.InRange(shop.Marked, .1, .2);
    }

    [Fact]
    public async Task The_row_of_totals_goes_in_the_pdf_apart_from_the_records()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture(source: new CollectionsReport());

        await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Pdf() with { Tab = "boxes" }, Ct);

        var table = fixture.Renderer.Report!.Table!;
        Assert.Equal(4, table.Rows.Count);
        Assert.Equal(["Total (4)", "2.697.200", "354.000", "", "3.051.200"], table.Foot!.Select(cell => cell.Text));
    }

    [Fact]
    public async Task The_filters_of_a_tab_narrow_its_file_and_the_others_do_not_go_in_it()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture(source: new CollectionsReport());
        var filters = Filters(("customer", ["Taller Demo"]), ("state", ["overdue"]));

        var missing = (await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Excel(filters) with { Tab = "missing" }, Ct)).Value;
        var pending = (await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Pdf(filters), Ct)).Value;

        Assert.Equal("Facturas con recibos sin cargar 23-12-2026, Taller Demo.xlsx", missing.FileName);
        Assert.Equal(["F-1005", "F-2004"], fixture.Workbooks.Request!.Sheets[0].Rows.Select(row => row[0].Value));
        Assert.Equal("Facturas a cobrar 23-12-2026, Taller Demo, Vencido.pdf", pending.FileName);
        // A file does not say what is outside the filters: nothing else is due and there is no other customer.
        Assert.Equal(["$ 88.240", "$ 88.240", "$ 0"], fixture.Renderer.Report!.Totals.Take(3).Select(total => total.Value));
        Assert.Equal(["Taller Demo"], fixture.Renderer.Report.Charts[1].Bars.Select(bar => bar.Label));
    }

    [Fact]
    public async Task The_excel_of_a_tab_has_every_decimal_and_the_words_of_what_is_missing()
    {
        using var scope = new CultureScope("es");
        var fixture = new ReportFixture(source: new CollectionsReport());

        await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Excel() with { Tab = "boxes" }, Ct);

        var sheet = fixture.Workbooks.Request!.Sheets[0];
        Assert.Equal(("Saldo por caja", "#,##0.00"), (sheet.Name, sheet.Rows[0][1].Format));
        Assert.All(sheet.Rows, row => Assert.Equal(new WorkbookCell("text", "Sin dato"), row[3]));
        await fixture.Exports.ExportAsync(CollectionsReport.ReportKey, Pdf() with { Tab = "boxes" }, Ct);
        Assert.Equal(("1.362.200", new ReportPdfCell("Sin dato", ReportTone.Muted)), (fixture.Renderer.Report!.Table!.Rows[0][1].Text, fixture.Renderer.Report.Table.Rows[0][3]));
        // An Excel has only rows: what it leaves out is said before downloading it.
        var preview = (await fixture.Exports.PreviewAsync(CollectionsReport.ReportKey, Excel(), 1, Ct)).Value;
        Assert.Equal((14, "2 de menos de $ 100 suman $ 80 y no se listan"), (preview.Records, preview.Rows!.Note));
    }

    [Fact]
    public async Task Nothing_to_export_and_too_much_are_errors_and_not_an_empty_or_a_cut_file()
    {
        Assert.Equal(ReportErrors.Empty, (await new ReportFixture([]).Exports.ExportAsync(SalesReport.ReportKey, Pdf(), Ct)).Error);
        Assert.Equal(ReportErrors.TooManyRecords, (await new ReportFixture(SalesReport.Sales(10_001)).Exports.ExportAsync(SalesReport.ReportKey, Pdf(), Ct)).Error);
        var heavy = SalesReport.Sample[0] with { Items = [.. Enumerable.Repeat(SalesReport.Sample[0].Items[0], 1_001)] };
        var many = new ReportFixture([.. Enumerable.Repeat(heavy, 100)]);
        Assert.Equal(ReportErrors.TooManyRows, (await many.Exports.ExportAsync(SalesReport.ReportKey, Excel() with { Detail = true }, Ct)).Error);
        Assert.True((await many.Exports.ExportAsync(SalesReport.ReportKey, Excel(), Ct)).IsSuccess);
    }

    [Fact]
    public async Task A_report_that_takes_too_long_stops_at_half_a_minute()
    {
        var slow = new SlowSource();
        var fixture = new ReportFixture(source: slow);

        var pending = fixture.Exports.ExportAsync(SalesReport.ReportKey, Pdf(), Ct);
        await slow.Started.Task.WaitAsync(Ct);
        fixture.Clock.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(ReportErrors.BudgetExceeded, (await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Error);
    }

    private static ExportReportRequest Pdf(IReadOnlyDictionary<string, IReadOnlyList<string>>? filters = null) => new(ReportFile.Pdf, filters ?? Filters());
    private static ExportReportRequest Excel(IReadOnlyDictionary<string, IReadOnlyList<string>>? filters = null) => new(ReportFile.Excel, filters ?? Filters());

    private static Dictionary<string, IReadOnlyList<string>> Filters(params (string Id, string[] Values)[] filters) =>
        filters.ToDictionary(filter => filter.Id, filter => (IReadOnlyList<string>)filter.Values, StringComparer.Ordinal);

    private sealed class SlowSource : IReportSource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Key => SalesReport.ReportKey;
        public string ViewPermission => SalesReport.View;
        public string ExportPermission => SalesReport.Export;
        public ReportDescription Describe(string culture) => new SalesReport().Describe(culture);

        public async Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken)
        {
            Started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return ReportErrors.NotFound;
        }
    }
}
