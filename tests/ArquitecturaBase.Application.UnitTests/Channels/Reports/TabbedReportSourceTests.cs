using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Tests.Shared.Reports;

namespace ArquitecturaBase.Application.UnitTests.Channels.Reports;

/// <summary>A report that answers several questions over the same data, and what each of its tabs can say besides a list.</summary>
public sealed class TabbedReportSourceTests
{
    private static readonly Invoice[] Pending = [.. CollectionsReport.Sample.Invoices.Where(invoice => invoice.Pending > 0)];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_opens_on_its_first_tab_and_each_one_has_its_own_sheet_and_rows()
    {
        var first = await Read(Query());
        var boxes = await Read(Query("boxes"));

        Assert.Equal(["pending", "customers", "boxes", "missing"], first.Report.Tabs.Select(tab => tab.Id));
        Assert.Equal(("Cobranzas", new ReportArea("Finanzas", "💵")), (first.Report.Title, first.Report.Area));
        Assert.Equal(("pending", "A cobrar", "Facturas a cobrar"), (first.Tab.Id, first.Tab.Name, first.Tab.Title));
        Assert.Equal((14, 4), (first.Records.Count, first.Totals.Count));
        Assert.Equal(("Cajas", "Saldo por caja"), (boxes.Tab.Name, boxes.Tab.Title));
        Assert.Equal(["Centro", "Oeste", "Norte", "Sur"], boxes.Records.Select(record => record.Key));
        Assert.True(first.FromOtherSystem);
        Assert.Equal(SalesReport.ReadAtUtc, first.ReadAtUtc);
        Assert.Equal(["To collect", "By customer", "Cash boxes", "Receipts not entered"], new CollectionsReport().Describe("en").Tabs.Select(tab => tab.Name));
    }

    [Fact]
    public async Task The_data_are_read_once_even_to_say_how_many_there_are_in_another_tab()
    {
        var source = new CollectionsReport();

        var reading = (await source.ReadAsync(Query("customers") with { ForScreen = true }, Ct)).Value;

        Assert.Equal(1, source.Loads);
        Assert.Equal(3, Assert.Single(reading.Counts, count => count.Key == "missing").Value);
        Assert.Single(reading.Counts);
    }

    [Fact]
    public async Task A_filter_two_tabs_share_stays_and_one_of_another_tab_does_not_bother()
    {
        var filters = Filters(("customer", ["Taller Demo"]), ("state", ["overdue"]));

        var missing = await Read(Query("missing") with { Filters = filters, ForScreen = true });
        var pending = await Read(Query() with { Filters = filters, ForScreen = true });

        // The due date is not of this tab: it neither narrows it nor is said, and going back finds it as it was.
        Assert.Equal(["F-1005", "F-2004"], missing.Records.Select(record => record.Key));
        Assert.Equal(["customer"], missing.Filters.Select(filter => filter.Id));
        Assert.Equal(["F-2004"], pending.Records.Select(record => record.Key));
        Assert.Equal(["customer", "state"], pending.Filters.Select(filter => filter.Id));
        // How many there are goes with the filters of its tab.
        Assert.Equal((2, 2), (missing.Counts["missing"], pending.Counts["missing"]));
    }

    [Fact]
    public async Task An_option_chosen_in_a_tab_keeps_its_name_in_another_one_that_has_nothing_of_it()
    {
        var reading = await Read(Query("missing") with { Filters = Filters(("branch", ["norte", "centro", "nowhere"])) });

        // No invoice of Norte has receipts missing, so the tab by itself would not know how it is called. What nobody knows goes as it was asked.
        Assert.Equal(["Centro", "Norte", "nowhere"], Assert.Single(reading.Filters).Names);
        Assert.Equal(["Centro", "Norte", "Oeste"], reading.Options.Single(options => options.Filter == "branch").Options.Select(option => option.Label));
        Assert.Equal(["Centro", "Oeste"], (await Read(Query("missing"))).Options.Single(options => options.Filter == "branch").Options.Select(option => option.Label));
    }

    [Fact]
    public async Task What_is_searched_stays_in_its_tab()
    {
        var reading = await Read(Query() with { Search = "librería", ForScreen = true });

        Assert.Equal(["F-1003", "F-1001"], reading.Records.Select(record => record.Key));
        Assert.Equal(3, reading.Counts["missing"]);
    }

    [Theory]
    [InlineData("another", null, null, null)]
    [InlineData("pending", "color", null, null)]
    [InlineData("customers", null, "something", null)]
    [InlineData("boxes", null, null, "dueOn")]
    public async Task A_tab_a_filter_a_search_or_an_order_it_does_not_have_is_not_accepted(string tab, string? filter, string? search, string? sort)
    {
        var source = new CollectionsReport();
        var query = Query(tab) with { Filters = filter is null ? Filters() : Filters((filter, ["x"])), Search = search, Sort = sort };

        Assert.Equal(ReportErrors.RequestInvalid, (await source.ReadAsync(query, Ct)).Error);
        Assert.Equal(0, source.Loads);
    }

    [Fact]
    public async Task On_the_screen_what_filters_by_touching_it_also_shows_what_its_own_filter_leaves_out()
    {
        var all = await Read(Query() with { ForScreen = true });
        var reading = await Read(Query() with { ForScreen = true, Filters = Filters(("state", ["overdue"]), ("branch", ["norte"])) });

        var overdue = Pending.Where(invoice => invoice.State == DueState.Overdue && invoice.Branch == "Norte").ToArray();
        var soon = Pending.Where(invoice => invoice.State == DueState.Soon && invoice.Branch == "Norte").ToArray();
        Assert.Equal(overdue.Select(invoice => invoice.Number), reading.Records.Select(record => record.Key));
        // The whole is of what matches; the ones that are touched keep what they had, inside the other filters.
        Assert.Equal([Sum(overdue), Sum(overdue), Sum(soon)], reading.Totals.Take(3).Select(total => total.Value));
        Assert.Equal([null, new("state", "overdue"), new("state", "soon"), null], reading.Totals.Select(total => total.Choice));
        // A chart by another filter is narrowed by this one.
        Assert.Equal(Sum(overdue), reading.Charts[0].Bars.Sum(bar => bar.Value));
        var month = await Read(Query() with { ForScreen = true, Filters = Filters(("month", ["2027-01"])) });
        Assert.Equal(all.Charts[0].Bars, month.Charts[0].Bars);
        Assert.Equal(4, month.Records.Count);
    }

    [Fact]
    public async Task A_file_has_only_what_matches_because_it_can_go_outside()
    {
        var reading = await Read(Query() with { Filters = Filters(("customer", ["Óptica Demo"]), ("state", ["soon"])) });

        var asked = Pending.Where(invoice => invoice.Customer == "Óptica Demo" && invoice.State == DueState.Soon).ToArray();
        Assert.Equal([Sum(asked), 0, Sum(asked)], reading.Totals.Take(3).Select(total => total.Value));
        Assert.Equal(["Óptica Demo"], reading.Charts[1].Bars.Select(bar => bar.Option!.Label));
        Assert.Empty(reading.Counts);
    }

    [Fact]
    public async Task What_is_chosen_is_always_in_sight_among_the_bars()
    {
        var customers = Enumerable.Range(1, 12).Select(number => "Cliente " + number.ToString("00", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var ledger = new Ledger([.. customers.Select((customer, index) => Sample() with { Number = "F-" + index, Customer = customer, Billed = 12_000 - index * 1_000, Collected = 0 })], []);

        var all = (await Read(Query() with { ForScreen = true }, ledger)).Charts[1].Bars;
        var chosen = (await Read(Query() with { ForScreen = true, Filters = Filters(("customer", [customers[^1]])) }, ledger)).Charts[1].Bars;

        Assert.Equal([.. customers.Take(7), null], all.Select(bar => bar.Option?.Label));
        // The smallest one takes the place of the seventh, in its order.
        Assert.Equal([.. customers.Take(6), customers[^1], null], chosen.Select(bar => bar.Option?.Label));
        Assert.Equal((5, 5), (all[^1].Rest, chosen[^1].Rest));
        Assert.Equal(all.Sum(bar => bar.Value), chosen.Sum(bar => bar.Value));
    }

    [Fact]
    public async Task What_stands_out_says_how_much_of_each_bar_it_is()
    {
        var charts = (await Read(Query())).Charts;

        var printing = charts[1].Bars.Single(bar => bar.Option!.Label == "Imprenta Demo");
        var shop = charts[1].Bars.Single(bar => bar.Option!.Label == "Taller Demo");
        Assert.Equal(printing.Value, printing.Marked);
        Assert.Equal(88_240, shop.Marked);
        Assert.InRange(shop.Marked, 1, shop.Value - 1);
        Assert.Equal(new ReportLegend("Vencido", "Al día"), charts[1].Chart.Legend);
        // Where the bars already say it there is no legend: all of the overdue one stands out and nothing of the others.
        Assert.Null(charts[0].Chart.Legend);
        Assert.Equal(["Vencido"], charts[0].Bars.Where(bar => bar.Marked > 0).Select(bar => bar.Option!.Label));
        Assert.Equal(charts[0].Bars[0].Value, charts[0].Bars[0].Marked);
        // One that stands nothing out marks nothing.
        Assert.All((await new SalesReport().ReadAsync(Query(null), Ct)).Value.Charts.SelectMany(chart => chart.Bars), bar => Assert.Equal(0, bar.Marked));
    }

    [Fact]
    public async Task A_chart_of_due_months_goes_from_what_is_overdue_to_what_has_no_date_without_the_ones_years_away()
    {
        var chart = (await Read(Query())).Charts[0];

        Assert.Equal(["Vencido", "12/2026", "01/2027", "02/2027", "03/2027", "04/2027", "Más adelante", "Sin fecha"], chart.Bars.Select(bar => bar.Option!.Label));
        Assert.Equal("A cobrar por mes de vencimiento ($)", chart.Chart.Title);
        // December has nothing left to be due: what was due before today is overdue.
        Assert.Equal((0, 0), (chart.Bars[1].Value, chart.Bars[1].Size));
        Assert.Equal(298_620, chart.Bars[6].Value);
        Assert.Equal(58_800, chart.Bars[7].Value);
    }

    [Fact]
    public async Task What_there_is_none_of_takes_no_bar_at_the_end()
    {
        var due = new Ledger([Sample() with { DueOn = new(2027, 2, 1) }], []);

        var some = (await Read(Query(), due)).Charts[0].Bars;
        var none = (await Read(Query(), new([], []))).Charts[0].Bars;

        Assert.Equal(["Vencido", "12/2026", "01/2027", "02/2027"], some.Select(bar => bar.Option!.Label));
        Assert.Equal(["Vencido", "12/2026"], none.Select(bar => bar.Option!.Label));
    }

    [Fact]
    public async Task What_is_chosen_by_month_keeps_its_name_and_its_place_when_nothing_is_due_then_any_more()
    {
        var due = new Ledger([Sample() with { DueOn = new(2027, 2, 1) }], []);

        var reading = await Read(Query() with { Filters = Filters(("month", ["undated", "2027-04", "later", "2026-10", "nowhere"])), ForScreen = true }, due);

        Assert.Empty(reading.Records);
        Assert.Equal(["10/2026", "04/2027", "Más adelante", "Sin fecha", "nowhere"], Assert.Single(reading.Filters).Names);
        Assert.Equal(["Vencido", "10/2026", "12/2026", "01/2027", "02/2027", "04/2027", "Más adelante", "Sin fecha"], reading.Charts[0].Bars.Select(bar => bar.Option!.Label));
    }

    [Fact]
    public async Task What_is_not_listed_still_adds_up_and_the_line_below_says_it()
    {
        var reading = await Read(Query());

        Assert.DoesNotContain(reading.Records, record => record.Key is "F-2010" or "F-2011");
        Assert.Equal((Sum(Pending), 16), (reading.Totals[0].Value, reading.Totals[0].Records));
        Assert.Equal("2 de menos de $ 100 suman $ 80 y no se listan", reading.Note);
        // It is of what matches.
        Assert.Null((await Read(Query() with { Filters = Filters(("branch", ["norte"])) })).Note);
    }

    [Fact]
    public async Task A_total_can_say_something_else_than_how_many_it_adds_up()
    {
        var totals = (await Read(Query() with { Filters = Filters(("branch", ["norte"])) })).Totals;

        var direct = Pending.Where(invoice => invoice.Branch == "Norte" && invoice.Collector is null).Sum(invoice => invoice.Pending);
        Assert.Equal([null, null, null, new ReportUnit(0, "$ ").Write(direct, "es") + " directo"], totals.Select(total => total.Detail));
    }

    [Fact]
    public async Task A_filter_the_tab_applies_changes_what_each_row_adds_up_and_not_which_rows_there_are()
    {
        var every = await Read(Query("boxes"));
        var reading = await Read(Query("boxes") with { Filters = Filters(("year", ["2025"])) });

        Assert.Equal(4, reading.Records.Count);
        Assert.Equal([1_608_200m, 814_000, 533_000, 96_000], every.Records.Select(Total));
        Assert.Equal([77_800m, 0, 0, -4_000], reading.Records.Select(Total));
        // It is offered and said with its names, as any other.
        Assert.Equal(["2026", "2025"], reading.Options.Single(options => options.Filter == "year").Options.Select(option => option.Label));
        Assert.Equal(["2025"], Assert.Single(reading.Filters).Names);
        Assert.Equal("Otros años: $ 2.977.400", reading.Note);
        Assert.Null(every.Note);

        static decimal? Total(ReportRecord record) => (decimal?)record.Values[^1].Raw;
    }

    [Fact]
    public async Task The_row_of_totals_adds_up_every_listed_record_in_the_columns_that_say_it()
    {
        var every = await Read(Query("boxes"));
        var some = await Read(Query("boxes") with { Filters = Filters(("branch", ["centro", "norte"])) });

        // What nobody says, as the dollars, is not added up as a zero.
        Assert.Equal([null, 2_697_200m, 354_000, null, 3_051_200], every.Foot!);
        Assert.Equal([null, 1_787_200m, 354_000, null, 2_141_200], some.Foot!);
        Assert.Null((await Read(Query())).Foot);
        Assert.Null((await Read(Query("boxes") with { Filters = Filters(("branch", ["none"])) })).Foot);
    }

    [Theory]
    [InlineData(true, "The column 'customer' is not a number and cannot be added up.")]
    [InlineData(false, "The column 'pending' is the first one in sight, where the row of totals says what it is.")]
    public void A_sheet_that_adds_up_what_it_cannot_fails_when_it_is_described(bool text, string expected)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new WrongFoot(text).Describe("es"));

        Assert.Equal(expected, failure.Message);
    }

    [Fact]
    public async Task A_record_says_how_it_is_called_when_it_is_not_what_it_is_and_its_first_datum()
    {
        Assert.Null((await Read(Query())).Records[0].Name);
        Assert.Equal("Caja Centro", (await Read(Query("boxes"))).Records[0].Name);
    }

    [Fact]
    public async Task An_average_of_nothing_is_zero_and_not_a_failure()
    {
        var reading = (await new EmptyAverage().ReadAsync(Query(null), Ct)).Value;

        Assert.Equal(0, Assert.Single(reading.Totals).Value);
    }

    [Fact]
    public void A_sheet_that_touches_a_filter_that_does_not_look_anywhere_fails_when_it_is_described()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new BlindTotal().Describe("es"));

        Assert.Equal("The filter 'state' does not say where it looks.", failure.Message);
    }

    [Theory]
    [InlineData("state", null, "The filter 'state' does not have the option 'late' in a list of its own.")]
    [InlineData(null, "state", "The filter 'state' does not have the option 'late' in a list of its own.")]
    [InlineData(null, "branch", "The filter 'branch' does not have the option 'late' in a list of its own.")]
    public void A_sheet_that_names_an_option_its_filter_does_not_have_fails_when_it_is_described(string? total, string? highlight, string expected)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new LostOption(total, highlight).Describe("es"));

        Assert.Equal(expected, failure.Message);
    }

    private static decimal Sum(IEnumerable<Invoice> invoices) => invoices.Sum(invoice => invoice.Pending);

    private static Invoice Sample() => CollectionsReport.Sample.Invoices[0] with { Receipts = [] };

    private static ReportQuery Query(string? tab = "pending") => new(Guid.NewGuid(), "es", TimeZoneInfo.Utc, 10_000) { Tab = tab == "pending" ? null : tab };

    private static Dictionary<string, IReadOnlyList<string>> Filters(params (string Id, string[] Values)[] filters) =>
        filters.ToDictionary(filter => filter.Id, filter => (IReadOnlyList<string>)filter.Values, StringComparer.Ordinal);

    private static async Task<ReportReading> Read(ReportQuery query, Ledger? ledger = null)
    {
        var result = await new CollectionsReport(ledger).ReadAsync(query, Ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        return result.Value;
    }

    private abstract class Bare : ReportSource<decimal>
    {
        public override string Key => "test-bare";
        public override string ViewPermission => SalesReport.View;
        public override string ExportPermission => SalesReport.Export;
        protected override ReportArea Area(string culture) => new("Comercial", "🛒");
        protected override Task<Result<ReportRows<decimal>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<Result<ReportRows<decimal>>>(new ReportRows<decimal>([], SalesReport.ReadAtUtc));
    }

    private sealed class EmptyAverage : Bare
    {
        protected override ReportDefinition<decimal> Define(string culture) => new()
        {
            Title = "Tiempos", One = "tiempo", Many = "tiempos", Key = row => row.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Columns = [Number("time", "Tiempo", row => row)],
            Measures = [new("average", "Promedio", rows => rows.Average()) { Adds = false }],
            Totals = [new("Promedio", "average")],
        };
    }

    private sealed class BlindTotal : Bare
    {
        protected override ReportDefinition<decimal> Define(string culture) => new()
        {
            Title = "Tiempos", One = "tiempo", Many = "tiempos", Key = row => row.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Columns = [Number("time", "Tiempo", row => row)],
            Filters = [new("state", "Estado", "Cualquiera")],
            Measures = [Sum("time", "Tiempo", row => row)],
            Totals = [new("Vencido", "time") { Choice = new("state", "overdue") }],
        };
    }

    private sealed class WrongFoot(bool text) : Bare
    {
        protected override ReportDefinition<decimal> Define(string culture) => new()
        {
            Title = "Ventas", One = "venta", Many = "ventas", Key = row => row.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Columns = text ? [Code("number", "Número", _ => "1"), Text("customer", "Cliente", _ => "Demo") with { Added = true }] : [Number("pending", "A cobrar", row => row) with { Added = true }],
        };
    }

    /// <summary>A sheet with an option written wrong: its total would always be zero.</summary>
    private sealed class LostOption(string? total, string? highlight) : Bare
    {
        protected override ReportDefinition<decimal> Define(string culture) => new()
        {
            Title = "Tiempos", One = "tiempo", Many = "tiempos", Key = row => row.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Columns = [Number("time", "Tiempo", row => row)],
            Filters =
            [
                Choice("state", "Estado", "Cualquiera", _ => new("overdue", "Vencido")) with { By = "por estado", Options = [new("overdue", "Vencido")] },
                Choice("branch", "Sucursal", "Todas", _ => new("late", "Late")),
            ],
            Measures = [Sum("time", "Tiempo", row => row)],
            Totals = total is null ? [] : [new("Vencido", "time") { Choice = new(total, "late") }],
            Charts = highlight is null ? [] : [new("state", "time") { Highlight = new(highlight, "late", "Al día") }],
        };
    }
}
