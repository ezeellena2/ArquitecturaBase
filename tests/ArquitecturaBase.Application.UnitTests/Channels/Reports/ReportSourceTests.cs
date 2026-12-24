using System.Globalization;
using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Tests.Shared.Reports;

namespace ArquitecturaBase.Application.UnitTests.Channels.Reports;

/// <summary>What a report gets from the core by writing only its sheet: filters, search, order, totals and charts from one reading.</summary>
public sealed class ReportSourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_anything_asked_it_gives_every_record_in_the_usual_order()
    {
        var reading = await Read(Query());

        Assert.Equal(120, reading.Records.Count);
        var dates = reading.Records.Select(record => (DateOnly)Value(reading, record, "date")!).ToArray();
        Assert.Equal(dates.OrderDescending(), dates);
        Assert.Equal(SalesReport.ReadAtUtc, reading.ReadAtUtc);
        Assert.Empty(reading.Filters);
    }

    [Fact]
    public async Task Inside_a_filter_any_option_is_enough_and_between_filters_all_have_to_match()
    {
        var reading = await Read(Query() with { Filters = Filters(("seller", ["Carla Paz", "Bruno Díaz"]), ("branch", ["norte"])) });

        Assert.NotEmpty(reading.Records);
        Assert.All(reading.Records, record =>
        {
            Assert.Contains((string)Value(reading, record, "seller")!, new[] { "Bruno Díaz", "Carla Paz" });
            Assert.Equal("Norte", Value(reading, record, "branch"));
        });
        Assert.Equal(SalesReport.Sample.Count(sale => sale.Seller is "Bruno Díaz" or "Carla Paz" && sale.Branch == "Norte"), reading.Records.Count);
        // Named whole, by what a person reads and in the order of their list.
        Assert.Equal(["Vendedor: Bruno Díaz, Carla Paz", "Sucursal: Norte"], reading.Filters.Select(filter => filter.Title + ": " + string.Join(", ", filter.Names)));
    }

    [Fact]
    public async Task An_option_that_is_no_longer_there_finds_nothing_and_is_still_said()
    {
        var reading = await Read(Query() with { Filters = Filters(("seller", ["Quien ya no está"])) });
        var both = await Read(Query() with { Filters = Filters(("seller", ["Quien ya no está", "Carla Paz"])) });

        Assert.Empty(reading.Records);
        Assert.Equal(["Quien ya no está"], Assert.Single(reading.Filters).Names);
        Assert.NotEmpty(both.Records);
        Assert.Equal(["Carla Paz", "Quien ya no está"], Assert.Single(both.Filters).Names);
    }

    [Fact]
    public async Task A_month_that_nobody_has_any_more_is_still_said_as_a_month()
    {
        var reading = await Read(Query() with { Filters = Filters(("month", ["2020-05"])) });

        Assert.Empty(reading.Records);
        Assert.Equal(["05/2020"], Assert.Single(reading.Filters).Names);
        Assert.Equal(new ReportOption("2020-05", "05/2020"), reading.Options.Single(options => options.Filter == "month").Options[^1]);
    }

    [Theory]
    [InlineData("optica")]
    [InlineData("ÓPTICA")]
    [InlineData("  óptica demo ")]
    public async Task The_search_ignores_case_accents_and_the_spaces_around(string search)
    {
        var reading = await Read(Query() with { Search = search });

        Assert.NotEmpty(reading.Records);
        Assert.All(reading.Records, record => Assert.Equal("Óptica Demo", Value(reading, record, "customer")));
    }

    [Fact]
    public async Task It_orders_by_any_column_with_the_empty_ones_last_in_both_directions()
    {
        Sale[] sales = [Of("V-10", 5, "beta"), Of("V-2", 30, "Álamo"), Of("V-1", 20, ""), Of("V-30", 1, "alamo 2")];

        Assert.Equal(["V-1", "V-2", "V-10", "V-30"], await Numbers("number", sales));
        Assert.Equal(["V-30", "V-10", "V-2", "V-1"], await Numbers("-number", sales));
        Assert.Equal(["V-30", "V-10", "V-1", "V-2"], await Numbers("amount", sales));
        // Without accents or case, and the empty one stays last from Z to A too.
        Assert.Equal(["V-2", "V-30", "V-10", "V-1"], await Numbers("customer", sales));
        Assert.Equal(["V-10", "V-30", "V-2", "V-1"], await Numbers("-customer", sales));
    }

    [Fact]
    public async Task Two_equal_ones_keep_the_order_they_came_in_in_both_directions()
    {
        Sale[] sales = [Of("V-3", 5, "Demo"), Of("V-1", 9, "Demo"), Of("V-2", 5, "Demo")];

        Assert.Equal(["V-3", "V-2", "V-1"], await Numbers("amount", sales));
        Assert.Equal(["V-1", "V-3", "V-2"], await Numbers("-amount", sales));
    }

    [Fact]
    public async Task A_state_is_ordered_by_its_circuit_and_not_by_its_name()
    {
        var reading = await Read(Query() with { Sort = "state" });

        Assert.Equal(["Cobrada", "A cobrar", "Vencida"], reading.Records.Select(record => (string)Value(reading, record, "state")!).Distinct());
    }

    [Fact]
    public async Task The_totals_add_up_the_same_records_it_gives()
    {
        var reading = await Read(Query() with { Filters = Filters(("branch", ["centro", "sur"])) });

        var sales = SalesReport.Sample.Where(sale => sale.Branch is "Centro" or "Sur").ToArray();
        Assert.Equal(["Vendido", "Cobrado", "A cobrar", "Vencido"], reading.Totals.Select(total => total.Title));
        Assert.Equal([sales.Sum(sale => sale.Amount), .. Enum.GetValues<SaleState>().Select(state => sales.Where(sale => sale.State == state).Sum(sale => sale.Amount))],
            reading.Totals.Select(total => total.Value));
        Assert.Equal(sales.Length, reading.Totals[0].Records);
        Assert.Equal(reading.Records.Sum(record => (decimal)Value(reading, record, "amount")!), reading.Totals[0].Value);
        Assert.Equal(reading.Totals[0].Records, reading.Totals.Skip(1).Sum(total => total.Records));
    }

    [Fact]
    public async Task A_chart_by_period_has_every_month_in_a_row_also_the_ones_without_anything()
    {
        Sale[] sales = [Of("V-1", 10, "A", new(2026, 12, 3)), Of("V-2", 30, "A", new(2026, 9, 1)), Of("V-3", 20, "B", new(2026, 9, 30))];

        var chart = (await Read(Query(), sales)).Charts[0];

        Assert.Equal(("Ventas por mes ($)", true), (chart.Chart.Title, chart.Chart.ByPeriod));
        Assert.Equal(["09/2026", "10/2026", "11/2026", "12/2026"], chart.Bars.Select(bar => bar.Option!.Label));
        Assert.Equal([50m, 0, 0, 10], chart.Bars.Select(bar => bar.Value));
        Assert.Equal([1, 0, 0, .2], chart.Bars.Select(bar => bar.Size));
    }

    [Fact]
    public async Task A_distribution_goes_from_the_largest_and_what_does_not_fit_is_added_in_one_bar()
    {
        var reading = await Read(Query());

        var chart = reading.Charts[1];
        Assert.Equal(("Ventas por cliente ($)", false), (chart.Chart.Title, chart.Chart.ByPeriod));
        Assert.Equal(8, chart.Bars.Count);
        var shown = chart.Bars.Take(7).ToArray();
        Assert.Equal(shown.Select(bar => bar.Value).OrderDescending(), shown.Select(bar => bar.Value));
        // Each bar against the longest, which here is the one of the rest.
        Assert.Equal(chart.Bars.Select(bar => (double)(bar.Value / chart.Bars.Max(other => other.Value))), chart.Bars.Select(bar => bar.Size));
        // Eleven customers: seven with their bar and four together.
        var rest = chart.Bars[^1];
        Assert.Equal((null, 4), (rest.Option, rest.Rest));
        Assert.Equal(reading.Totals[0].Value, chart.Bars.Sum(bar => bar.Value));
        Assert.Equal(100, Math.Round(chart.Bars.Sum(bar => bar.Share!.Value), 6));
    }

    [Fact]
    public async Task What_does_not_add_up_to_the_whole_has_no_percentages()
    {
        var chart = Assert.Single((await new AverageSource().ReadAsync(Query(), Ct)).Value.Charts);

        Assert.Equal(["Norte 30", "Sur 10"], chart.Bars.Select(bar => bar.Option!.Label + " " + bar.Value.ToString("0", CultureInfo.InvariantCulture)));
        Assert.All(chart.Bars, bar => Assert.Null(bar.Share));
    }

    [Fact]
    public async Task The_options_of_a_filter_are_all_of_them_whatever_is_chosen()
    {
        var reading = await Read(Query() with { Filters = Filters(("branch", ["norte"]), ("seller", ["Carla Paz"])) });

        IReadOnlyList<ReportOption> Options(string filter) => reading.Options.Single(options => options.Filter == filter).Options;
        Assert.Equal(["Centro", "Norte", "Oeste", "Sur"], Options("branch").Select(option => option.Label));
        // A list with an order of its own keeps it, and the months go from the last one.
        Assert.Equal(["Cobrada", "A cobrar", "Vencida"], Options("state").Select(option => option.Label));
        Assert.Equal(Options("month").Select(option => option.Value).OrderDescending(StringComparer.Ordinal), Options("month").Select(option => option.Value));
    }

    [Theory]
    [InlineData("color", null, null)]
    [InlineData(null, "color", null)]
    [InlineData(null, "-", null)]
    [InlineData(null, null, "2026-11,2026-12")]
    public async Task What_the_sheet_does_not_declare_is_not_accepted(string? filter, string? sort, string? months)
    {
        var filters = filter is not null ? Filters((filter, ["rojo"])) : months is not null ? Filters(("month", months.Split(','))) : Filters();

        var result = await new SalesReport().ReadAsync(Query() with { Filters = filters, Sort = sort }, Ct);

        Assert.Equal(ReportErrors.RequestInvalid, result.Error);
    }

    [Fact]
    public async Task More_records_than_the_limit_is_an_error_and_not_a_cut()
    {
        var source = new SalesReport();

        Assert.Equal(ReportErrors.TooManyRecords, (await source.ReadAsync(Query() with { Limit = 119 }, Ct)).Error);
        Assert.True((await source.ReadAsync(Query() with { Limit = 120 }, Ct)).IsSuccess);
        // What counts is what matches: with a filter that leaves less, it can be read.
        Assert.True((await source.ReadAsync(Query() with { Limit = 119, Filters = Filters(("branch", ["norte"])) }, Ct)).IsSuccess);
    }

    [Fact]
    public async Task A_record_is_built_when_it_is_asked_for_so_a_page_does_not_build_the_others()
    {
        var source = new QuerySource();

        var records = (await source.ReadAsync(Query(), Ct)).Value.Records;
        Assert.Equal((3, 0), (records.Count, source.Built));
        Assert.Equal("c", records[1].Key);

        Assert.Equal(1, source.Built);
    }

    [Fact]
    public async Task What_a_record_has_inside_comes_only_when_it_is_asked_for()
    {
        var reading = await Read(Query() with { Sort = "number" });

        var record = reading.Records[1];
        var sale = SalesReport.Sample.Single(sale => sale.Number == record.Key);
        Assert.Equal(sale.Items.Select(item => (object?)item.Article), record.Detail!().Select(row => row[0].Raw));
        Assert.Equal(("artículo", "artículos"), (reading.Tab.Detail!.One, reading.Tab.Detail.Many));
    }

    [Fact]
    public async Task A_source_that_filters_and_orders_in_its_query_keeps_its_rows_and_names_what_was_chosen()
    {
        var source = new QuerySource();

        var read = await source.ReadAsync(Query() with { Filters = Filters(("role", ["7", "9"])), Sort = "-name", Search = "algo" }, Ct);

        Assert.True(read.IsSuccess);
        Assert.Equal(["7", "9"], source.Asked!.ValuesOf("role"));
        Assert.Equal(["b", "c", "a"], read.Value.Records.Select(record => record.Key));
        Assert.Equal(["Rol: Auditor, Soporte", "Búsqueda: algo"], read.Value.Filters.Select(filter => filter.Title + ": " + string.Join(", ", filter.Names)));
        // Its order takes only the fields it declares, and one more row than the limit says that there are too many.
        Assert.Equal(ReportErrors.RequestInvalid, (await source.ReadAsync(Query() with { Sort = "id" }, Ct)).Error);
        Assert.Equal(ReportErrors.TooManyRecords, (await source.ReadAsync(Query() with { Limit = 2 }, Ct)).Error);
    }

    [Fact]
    public void The_description_carries_the_sheet_in_the_language_asked_for()
    {
        var report = new SalesReport().Describe("es");
        var english = new SalesReport().Describe("en");

        // Without tabs of its own it has a single one, with everything.
        var spanish = Assert.Single(report.Tabs);
        Assert.Equal(("Ventas", new ReportArea("Comercial", "🛒")), (report.Title, report.Area));
        Assert.Equal((ReportDescription.OnlyTab, "Ventas", "Ventas", "venta", "ventas", "Buscar número o cliente"),
            (spanish.Id, spanish.Name, spanish.Title, spanish.One, spanish.Many, spanish.SearchLabel));
        Assert.Equal(("Sales", "Sales team", "sale", "sales"), (english.Title, english.Area.Name, english.Tabs[0].One, english.Tabs[0].Many));
        Assert.Equal((4, "-date"), (spanish.Totals, spanish.Sort));
        Assert.Equal([("month", "Ventas por mes ($)", true), ("customer", "Ventas por cliente ($)", false)], spanish.Charts.Select(chart => (chart.Filter, chart.Title, chart.ByPeriod)));
        Assert.Equal(["payment", "loadedAt"], spanish.Columns.Where(column => column.Hidden).Select(column => column.Id));
        Assert.Equal([ReportFile.Pdf, ReportFile.Excel], spanish.Files);
    }

    private static ReportQuery Query() => new(Guid.NewGuid(), "es", TimeZoneInfo.Utc, 10_000);

    private static Dictionary<string, IReadOnlyList<string>> Filters(params (string Id, string[] Values)[] filters) =>
        filters.ToDictionary(filter => filter.Id, filter => (IReadOnlyList<string>)filter.Values, StringComparer.Ordinal);

    private static async Task<ReportReading> Read(ReportQuery query, IReadOnlyList<Sale>? sales = null)
    {
        var result = await new SalesReport(sales).ReadAsync(query, Ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        return result.Value;
    }

    private static async Task<IEnumerable<string>> Numbers(string sort, Sale[] sales) => (await Read(Query() with { Sort = sort }, sales)).Records.Select(record => record.Key);

    private static object? Value(ReportReading reading, ReportRecord record, string column) =>
        record.Values[reading.Tab.Columns.Select((info, index) => (info.Id, index)).Single(pair => pair.Id == column).index].Raw;

    private static Sale Of(string number, decimal amount, string customer, DateOnly? date = null) => new(number, date ?? new(2026, 12, 1), customer, "Centro", "Carla Paz", "Efectivo",
        new(2027, 1, 1), SaleState.Paid, new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), [new("Silla", 1, amount)]);

    /// <summary>Its chart is of an average, whose parts do not add up.</summary>
    private sealed class AverageSource : ReportSource<(string Branch, decimal Value)>
    {
        public override string Key => "test-average";
        public override string ViewPermission => "test-reports.read";
        public override string ExportPermission => "test-reports.export";
        protected override ReportArea Area(string culture) => new("Comercial", "🛒");

        protected override ReportDefinition<(string Branch, decimal Value)> Define(string culture) => new()
        {
            Title = "Tiempos", One = "tiempo", Many = "tiempos", Key = row => row.Branch,
            Columns = [Text("branch", "Sucursal", row => row.Branch)],
            Filters = [Choice("branch", "Sucursal", "Cualquiera", row => new(row.Branch, row.Branch)) with { By = "por sucursal" }],
            Measures = [new("average", "Promedio", rows => rows.Average(row => row.Value)) { Adds = false }],
            Charts = [new("branch", "average")],
        };

        protected override Task<Result<ReportRows<(string Branch, decimal Value)>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<Result<ReportRows<(string Branch, decimal Value)>>>(new ReportRows<(string Branch, decimal Value)>([("Sur", 10), ("Norte", 20), ("Norte", 40)], SalesReport.ReadAtUtc));
    }

    /// <summary>A report over a listing that already filters, searches and orders in its own query.</summary>
    private sealed class QuerySource : ReportSource<string>
    {
        public ReportQuery? Asked { get; private set; }
        public int Built { get; private set; }
        public override string Key => "test-query";
        public override string ViewPermission => "test-reports.read";
        public override string ExportPermission => "test-reports.export";
        protected override ReportArea Area(string culture) => new("Comercial", "🛒");

        protected override ReportDefinition<string> Define(string culture) => new()
        {
            Title = "Cuentas", One = "cuenta", Many = "cuentas", Key = row => row,
            Columns = [Text("name", "Nombre", row => { Built++; return row; })],
            Search = new("Buscar"),
            Filters = [new("role", "Rol", "Cualquier rol")],
            SourceSorts = ["name"],
        };

        protected override Task<Result<ReportRows<string>>> ListAsync(ReportQuery query, CancellationToken cancellationToken)
        {
            Asked = query;
            return Task.FromResult<Result<ReportRows<string>>>(new ReportRows<string>(["b", "c", "a"], SalesReport.ReadAtUtc)
            {
                Names = new Dictionary<string, IReadOnlyList<string>> { ["role"] = ["Auditor", "Soporte"] },
            });
        }
    }
}
