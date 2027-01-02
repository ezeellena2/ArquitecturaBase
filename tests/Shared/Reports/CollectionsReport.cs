using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Tests.Shared.Reports;

/// <summary>What is waited for first: the order of the list.</summary>
internal enum DueState { Overdue, Soon, Later, Undated, Far }

/// <summary>A receipt without <paramref name="Posted"/> was not entered yet.</summary>
internal sealed record Receipt(string Number, DateOnly Date, decimal Amount, decimal? Posted);

internal sealed record Invoice(string Number, string Customer, string Branch, string? Collector, string Year, DateOnly? DueOn, decimal Billed, decimal Collected,
    IReadOnlyList<Receipt> Receipts)
{
    public decimal Pending => Math.Max(Billed - Collected, 0);
    public IReadOnlyList<Receipt> Missing => [.. Receipts.Where(receipt => receipt.Posted is null)];

    public DueState State => DueOn is not { } day ? DueState.Undated : (day.DayNumber - CollectionsReport.Today.DayNumber) switch
    {
        < 0 => DueState.Overdue,
        <= 30 => DueState.Soon,
        <= 60 => DueState.Later,
        _ => DueState.Far,
    };
}

internal sealed record Movement(string Branch, string Year, decimal Cash, decimal Checks);

/// <summary>What the report reads once for all its tabs.</summary>
internal sealed record Ledger(IReadOnlyList<Invoice> Invoices, IReadOnlyList<Movement> Movements);

/// <summary>What a customer owes through the same collector.</summary>
internal sealed record Debt(string Customer, string? Collector, IReadOnlyList<Invoice> Invoices)
{
    public decimal Pending => Invoices.Sum(invoice => invoice.Pending);
    public DueState State => Invoices.Min(invoice => invoice.State);
}

/// <summary>A cash box with the years asked for. <paramref name="Elsewhere"/> is what it has from the others.</summary>
internal sealed record Box(string Branch, decimal Cash, decimal Checks, decimal? Elsewhere);

/// <summary>
/// The tabbed report of the tests, with invented collections: what a module writes to answer four questions over the same data. Its tabs
/// have everything a sheet can say: what is touched to filter, what stands out, what counts without being listed and what is missing.
/// </summary>
internal sealed class CollectionsReport(Ledger? ledger = null) : TabbedReportSource<Ledger>
{
    public const string ReportKey = "test-collections";
    public static readonly DateOnly Today = new(2026, 12, 23);

    public int Loads { get; private set; }
    public override string Key => ReportKey;
    public override string ViewPermission => SalesReport.View;
    public override string ExportPermission => SalesReport.Export;

    protected override string Title(string culture) => T(culture, "Cobranzas", "Collections");
    protected override ReportArea Area(string culture) => new(T(culture, "Finanzas", "Finance"), "💵");
    protected override IReadOnlyList<IReportTab<Ledger>> Tabs { get; } = [new PendingTab(), new CustomersTab(), new BoxesTab(), new MissingTab()];

    protected override Task<Result<ReportData<Ledger>>> LoadAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Loads++;
        return Task.FromResult<Result<ReportData<Ledger>>>(new ReportData<Ledger>(ledger ?? Sample, SalesReport.ReadAtUtc) { FromOtherSystem = true });
    }

    private static readonly ReportUnit Pesos = new(0, "$ ");

    private static string T(string culture, string spanish, string english) => culture == "en" ? english : spanish;

    private static string StateName(DueState state, string culture) => state switch
    {
        DueState.Overdue => T(culture, "Vencido", "Overdue"),
        DueState.Soon => T(culture, "Hasta 30 días", "Within 30 days"),
        DueState.Later => T(culture, "31 a 60 días", "31 to 60 days"),
        DueState.Undated => T(culture, "Sin fecha", "No date"),
        _ => T(culture, "Más de 60 días", "Over 60 days"),
    };

    private static ReportTone Tone(DueState state) => state switch
    {
        DueState.Overdue => ReportTone.Danger,
        DueState.Soon => ReportTone.Warning,
        DueState.Far => ReportTone.Success,
        _ => ReportTone.Neutral,
    };

    private static ReportOption StateOption(DueState state, string culture) => new(state.ToString().ToLowerInvariant(), StateName(state, culture));

    private static ReportDetail<Invoice> ReceiptsOf(string culture, Func<Invoice, IEnumerable<Receipt>> receipts) => ReportDetail.Of(T(culture, "recibo", "receipt"), T(culture, "recibos", "receipts"), receipts,
        ReportColumn.Code<Receipt>("receipt", T(culture, "Recibo", "Receipt"), receipt => receipt.Number),
        ReportColumn.Date<Receipt>("receivedOn", T(culture, "Fecha", "Date"), receipt => receipt.Date),
        ReportColumn.Number<Receipt>("received", T(culture, "Recibido ($)", "Received ($)"), receipt => receipt.Amount, decimals: 2),
        ReportColumn.Number<Receipt>("posted", T(culture, "Cargado ($)", "Entered ($)"), receipt => receipt.Posted, decimals: 2)
            with { Without = T(culture, "Sin cargar", "Not entered"), WithoutTone = ReportTone.Warning });

    /// <summary>What is left to collect, with what is overdue first.</summary>
    private sealed class PendingTab : ReportTab<Ledger, Invoice>
    {
        public override string Id => "pending";
        protected override string Name(string culture) => T(culture, "A cobrar", "To collect");
        protected override IReadOnlyList<Invoice> Rows(Ledger content, ReportQuery query) => [.. content.Invoices.Where(invoice => invoice.Pending > 0).OrderByDescending(invoice => invoice.Pending)];

        protected override ReportDefinition<Invoice> Define(string culture) => new()
        {
            Title = T(culture, "Facturas a cobrar", "Invoices to collect"), One = T(culture, "factura", "invoice"), Many = T(culture, "facturas", "invoices"),
            Key = invoice => invoice.Number,
            Sort = "state",
            Empty = T(culture, "No hay facturas a cobrar.", "There are no invoices to collect."),
            Columns =
            [
                Code("number", T(culture, "Número", "Number"), invoice => invoice.Number),
                Text("customer", T(culture, "Cliente", "Customer"), invoice => invoice.Customer),
                Text("branch", T(culture, "Sucursal", "Branch"), invoice => invoice.Branch),
                Number("pending", T(culture, "A cobrar ($)", "To collect ($)"), invoice => invoice.Pending) with { Strong = true, ExactDecimals = 2 },
                Date("dueOn", T(culture, "Vence", "Due"), invoice => invoice.DueOn),
                State("state", T(culture, "Estado", "Status"), invoice => StateName(invoice.State, culture), invoice => Tone(invoice.State), invoice => (int)invoice.State)
                    with { OrderTexts = new(T(culture, "lo más urgente primero", "most urgent first"), T(culture, "lo menos urgente primero", "least urgent first")) },
                Text("collector", T(culture, "Se gestiona con", "Handled by"), invoice => invoice.Collector ?? T(culture, "Directo", "Direct")),
                Number("billed", T(culture, "Facturado ($)", "Billed ($)"), invoice => invoice.Billed) with { ExactDecimals = 2 },
                Number("collected", T(culture, "Cobrado ($)", "Collected ($)"), invoice => invoice.Collected) with { ExactDecimals = 2 },
                Text("year", T(culture, "Año", "Year"), invoice => invoice.Year) with { Hidden = true },
            ],
            Search = new(T(culture, "Buscar número o cliente", "Search number or customer"), invoice => invoice.Number + " " + invoice.Customer),
            Filters =
            [
                ByCustomer<Invoice>(culture, invoice => invoice.Customer) with { Pinned = true, By = T(culture, "por cliente", "by customer") },
                ByBranch<Invoice>(culture, invoice => invoice.Branch),
                ByState<Invoice>(culture, invoice => invoice.State),
                ByCollector<Invoice>(culture, invoice => invoice.Collector),
                Choice("year", T(culture, "Año", "Year"), T(culture, "Todos los años", "Any year"), invoice => new(invoice.Year, invoice.Year)),
                DueMonth("month", T(culture, "Vence en", "Due in"), T(culture, "Cualquier mes", "Any month"), invoice => invoice.DueOn, Today, StateOption(DueState.Overdue, culture),
                    new("later", T(culture, "Más adelante", "Later")), StateOption(DueState.Undated, culture)) with { By = T(culture, "por mes de vencimiento", "by due month") },
            ],
            Measures = [Sum("pending", T(culture, "A cobrar", "To collect"), invoice => invoice.Pending, Pesos)],
            Totals =
            [
                new(T(culture, "A cobrar", "To collect"), "pending"),
                new(T(culture, "Vencido", "Overdue"), "pending") { Choice = new("state", "overdue") },
                new(T(culture, "Vence en 30 días", "Due in 30 days"), "pending") { Choice = new("state", "soon") },
                new(T(culture, "Con cobrador", "Through a collector"), "pending", invoice => invoice.Collector is not null)
                    { Detail = invoices => Pesos.Write(invoices.Where(invoice => invoice.Collector is null).Sum(invoice => invoice.Pending), culture) + T(culture, " directo", " direct") },
            ],
            Charts =
            [
                new("month", "pending") { Highlight = new("state", "overdue") },
                new("customer", "pending") { Highlight = new("state", "overdue", T(culture, "Al día", "On time")) },
            ],
            Detail = ReceiptsOf(culture, invoice => invoice.Receipts),
            Listed = invoice => invoice.Pending >= 100,
            Note = invoices => invoices.Where(invoice => invoice.Pending < 100).ToArray() is { Length: > 0 } small
                ? T(culture, $"{small.Length} de menos de $ 100 suman {Pesos.Write(small.Sum(invoice => invoice.Pending), culture)} y no se listan",
                    $"{small.Length} under $ 100 add {Pesos.Write(small.Sum(invoice => invoice.Pending), culture)} and are not listed") : null,
        };
    }

    /// <summary>With whom each customer is handled.</summary>
    private sealed class CustomersTab : ReportTab<Ledger, Debt>
    {
        public override string Id => "customers";
        protected override string Name(string culture) => T(culture, "Por cliente", "By customer");
        protected override IReadOnlyList<Debt> Rows(Ledger content, ReportQuery query) => [.. content.Invoices.Where(invoice => invoice.Pending > 0)
            .GroupBy(invoice => (invoice.Customer, invoice.Collector)).Select(group => new Debt(group.Key.Customer, group.Key.Collector, [.. group]))];

        protected override ReportDefinition<Debt> Define(string culture) => new()
        {
            Title = T(culture, "Con quién se cobra", "Who to collect with"), One = T(culture, "cliente", "customer"), Many = T(culture, "clientes", "customers"),
            Key = debt => debt.Customer + "|" + debt.Collector,
            Name = debt => debt.Customer + ", " + (debt.Collector ?? T(culture, "directo", "direct")),
            Sort = "-pending",
            Columns =
            [
                Text("customer", T(culture, "Cliente", "Customer"), debt => debt.Customer),
                Number("pending", T(culture, "A cobrar ($)", "To collect ($)"), debt => debt.Pending) with { Strong = true, ExactDecimals = 2 },
                State("state", T(culture, "Estado", "Status"), debt => StateName(debt.State, culture), debt => Tone(debt.State), debt => (int)debt.State),
                Text("collector", T(culture, "Se gestiona con", "Handled by"), debt => debt.Collector ?? T(culture, "Directo", "Direct")),
                Number("invoices", T(culture, "Facturas", "Invoices"), debt => debt.Invoices.Count),
            ],
            Filters = [ByState<Debt>(culture, debt => debt.State), ByCollector<Debt>(culture, debt => debt.Collector) with { Pinned = true }],
            Detail = ReportDetail.Of(T(culture, "factura", "invoice"), T(culture, "facturas", "invoices"), (Debt debt) => debt.Invoices,
                ReportColumn.Code<Invoice>("number", T(culture, "Número", "Number"), invoice => invoice.Number),
                ReportColumn.Number<Invoice>("pending", T(culture, "A cobrar ($)", "To collect ($)"), invoice => invoice.Pending, decimals: 2)),
        };
    }

    /// <summary>What each cash box has. The year narrows what every row adds up, not which rows there are, and nobody says the dollars yet.</summary>
    private sealed class BoxesTab : ReportTab<Ledger, Box>
    {
        public override string Id => "boxes";
        protected override string Name(string culture) => T(culture, "Cajas", "Cash boxes");

        protected override IReadOnlyList<Box> Rows(Ledger content, ReportQuery query)
        {
            var years = query.ValuesOf("year");
            return [.. content.Movements.GroupBy(movement => movement.Branch).Select(box =>
            {
                var asked = box.Where(movement => years.Count == 0 || years.Contains(movement.Year)).ToArray();
                return new Box(box.Key, asked.Sum(movement => movement.Cash), asked.Sum(movement => movement.Checks),
                    years.Count == 0 ? null : box.Except(asked).Sum(movement => movement.Cash + movement.Checks));
            })];
        }

        protected override IReadOnlyDictionary<string, IReadOnlyList<ReportOption>> Options(Ledger content, string culture) => new Dictionary<string, IReadOnlyList<ReportOption>>
        {
            ["year"] = [.. content.Movements.Select(movement => movement.Year).Distinct().OrderDescending(StringComparer.Ordinal).Select(year => new ReportOption(year, year))],
        };

        protected override ReportDefinition<Box> Define(string culture) => new()
        {
            Title = T(culture, "Saldo por caja", "Balance by cash box"), One = T(culture, "caja", "cash box"), Many = T(culture, "cajas", "cash boxes"),
            Key = box => box.Branch,
            Name = box => T(culture, "Caja ", "Cash box ") + box.Branch,
            Sort = "-total",
            Columns =
            [
                Text("branch", T(culture, "Sucursal", "Branch"), box => box.Branch),
                Number("cash", T(culture, "Efectivo ($)", "Cash ($)"), box => box.Cash) with { Added = true, ExactDecimals = 2 },
                Number("checks", T(culture, "Cheques ($)", "Checks ($)"), box => box.Checks) with { Added = true, ExactDecimals = 2 },
                Number("dollars", T(culture, "Dólares", "Dollars"), _ => null) with { Without = T(culture, "Sin dato", "No data") },
                Number("total", T(culture, "Total sin dólares ($)", "Total without dollars ($)"), box => box.Cash + box.Checks) with { Strong = true, Added = true, ExactDecimals = 2 },
            ],
            Filters = [ByBranch<Box>(culture, box => box.Branch), new("year", T(culture, "Año", "Year"), T(culture, "Todos los años", "Any year")) { Pinned = true }],
            Measures = [Sum("cash", T(culture, "Efectivo", "Cash"), box => box.Cash, Pesos), Sum("total", "Total", box => box.Cash + box.Checks, Pesos)],
            Totals =
            [
                new(T(culture, "Efectivo", "Cash"), "cash") { Detail = _ => T(culture, "en todas las cajas", "in every box") },
                new(T(culture, "Total sin dólares", "Total without dollars"), "total") { Detail = _ => T(culture, "falta el dato de los dólares", "the dollars are missing") },
            ],
            Note = boxes => boxes.Any(box => box.Elsewhere is not null)
                ? T(culture, "Otros años: ", "Other years: ") + Pesos.Write(boxes.Sum(box => box.Elsewhere ?? 0), culture) : null,
        };
    }

    /// <summary>The receipts nobody entered: how many there are is seen from any tab.</summary>
    private sealed class MissingTab : ReportTab<Ledger, Invoice>
    {
        public override string Id => "missing";
        public override bool Counted => true;
        protected override string Name(string culture) => T(culture, "Recibos sin cargar", "Receipts not entered");
        protected override IReadOnlyList<Invoice> Rows(Ledger content, ReportQuery query) => [.. content.Invoices.Where(invoice => invoice.Missing.Count > 0)];

        protected override ReportDefinition<Invoice> Define(string culture) => new()
        {
            Title = T(culture, "Facturas con recibos sin cargar", "Invoices with receipts not entered"), One = T(culture, "factura", "invoice"), Many = T(culture, "facturas", "invoices"),
            Key = invoice => invoice.Number,
            Sort = "-missing",
            Empty = T(culture, "No falta cargar ningún recibo.", "No receipt is missing."),
            Columns =
            [
                Code("number", T(culture, "Número", "Number"), invoice => invoice.Number),
                Text("customer", T(culture, "Cliente", "Customer"), invoice => invoice.Customer),
                Number("missing", T(culture, "Sin cargar ($)", "Not entered ($)"), invoice => invoice.Missing.Sum(receipt => receipt.Amount), decimals: 2) with { Strong = true },
                Number("receipts", T(culture, "Recibos", "Receipts"), invoice => invoice.Missing.Count),
            ],
            Search = new(T(culture, "Buscar número o cliente", "Search number or customer"), invoice => invoice.Number + " " + invoice.Customer),
            Filters = [ByCustomer<Invoice>(culture, invoice => invoice.Customer) with { Pinned = true }, ByBranch<Invoice>(culture, invoice => invoice.Branch)],
            Detail = ReceiptsOf(culture, invoice => invoice.Missing),
        };
    }

    // The filters two tabs share: the same id is the same filter, and what is chosen stays when going from one to the other.
    private static ReportFilter<TRow> Shared<TRow>(string id, string title, string any, Func<TRow, ReportOption> option) => new(id, title, any) { Of = row => [option(row)] };
    private static ReportFilter<TRow> ByCustomer<TRow>(string culture, Func<TRow, string> customer) =>
        Shared<TRow>("customer", T(culture, "Cliente", "Customer"), T(culture, "Todos los clientes", "Any customer"), row => new(customer(row), customer(row)));
    private static ReportFilter<TRow> ByBranch<TRow>(string culture, Func<TRow, string> branch) =>
        Shared<TRow>("branch", T(culture, "Sucursal", "Branch"), T(culture, "Todas las sucursales", "Any branch"), row => new(branch(row).ToLowerInvariant(), branch(row))) with { Pinned = true };
    private static ReportFilter<TRow> ByCollector<TRow>(string culture, Func<TRow, string?> collector) =>
        Shared<TRow>("collector", T(culture, "Se gestiona con", "Handled by"), T(culture, "Con cualquiera", "Anyone"), row => collector(row) is { } name ? new(name, name) : new("direct", T(culture, "Directo", "Direct")));
    private static ReportFilter<TRow> ByState<TRow>(string culture, Func<TRow, DueState> state) =>
        Shared<TRow>("state", T(culture, "Vencimiento", "Due date"), T(culture, "Cualquier vencimiento", "Any due date"), row => StateOption(state(row), culture))
            with { Pinned = true, Options = [.. Enum.GetValues<DueState>().Select(option => StateOption(option, culture))] };

    public static Ledger Sample { get; } = Create();

    /// <summary>Invented invoices, always the same ones: fourteen that are listed, two small ones and one already collected.</summary>
    private static Ledger Create()
    {
        // Number, customer, branch, collector, year, due, first receipt, receipts, without entering, collected part.
        (string Number, string Customer, string Branch, string? Collector, string Year, DateOnly? DueOn, decimal Billed, decimal Part, int Receipts, int Missing)[] rows =
        [
            ("F-3002", "Imprenta Demo", "Norte", "Estudio Norte Demo", "2026", new(2026, 11, 30), 356_400.25m, 0, 0, 0),
            ("F-2004", "Taller Demo", "Centro", "Estudio Sur Demo", "2025", new(2026, 12, 5), 176_480, .5m, 6, 2),
            ("F-2002", "Imprenta Demo", "Oeste", "Estudio Norte Demo", "2026", new(2026, 12, 15), 585_120, .35m, 4, 1),
            ("F-1003", "Librería Demo", "Oeste", null, "2026", new(2027, 1, 8), 295_300, .4m, 3, 0),
            ("F-2001", "Óptica Demo", "Oeste", null, "2026", new(2027, 1, 12), 476_900, .3m, 2, 0),
            ("F-2006", "Mutual Demo", "Oeste", null, "2026", new(2027, 1, 20), 238_050, 0, 0, 0),
            ("F-1002", "Estudio Demo", "Centro", "Estudio Sur Demo", "2026", new(2027, 1, 29), 411_200, 0, 0, 0),
            ("F-3003", "Óptica Demo", "Norte", "Estudio Sur Demo", "2026", new(2027, 2, 15), 270_600, 0, 0, 0),
            ("F-1001", "Librería Demo", "Centro", null, "2026", new(2027, 2, 26), 766_000, .25m, 5, 0),
            ("F-1007", "Taller Demo", "Sur", "Estudio Sur Demo", "2026", new(2027, 3, 12), 213_100, .15m, 1, 0),
            ("F-3001", "Ferretería Demo", "Norte", null, "2026", new(2027, 3, 31), 527_400, 0, 0, 0),
            ("F-1005", "Taller Demo", "Centro", "Estudio Sur Demo", "2026", new(2027, 4, 30), 650_200, .2m, 3, 1),
            ("F-3005", "Ferretería Demo", "Norte", null, "2026", new(2028, 5, 28), 331_800, .1m, 1, 0),
            ("F-2008", "Mutual Demo", "Oeste", "Estudio Norte Demo", "2025", null, 147_000, .6m, 2, 0),
            ("F-2010", "Óptica Demo", "Oeste", null, "2026", new(2027, 2, 10), 60, 0, 0, 0),
            ("F-2011", "Óptica Demo", "Oeste", null, "2026", new(2026, 12, 1), 20, 0, 0, 0),
            ("F-2012", "Óptica Demo", "Centro", null, "2026", new(2027, 2, 10), 90_000, 1, 1, 0),
        ];
        var next = 4_120;
        return new([.. rows.Select(row =>
        {
            var collected = Math.Round(row.Billed * row.Part, 2);
            var receipts = Enumerable.Range(0, row.Receipts).Select(index =>
            {
                // The last one takes what is left, so that they add up to what was collected.
                var each = Math.Round(collected / row.Receipts, 2);
                var amount = index == row.Receipts - 1 ? collected - each * index : each;
                return new Receipt("R-" + ++next, new DateOnly(2026, 6, 1).AddDays(index * 9), amount, index >= row.Receipts - row.Missing ? null : amount);
            }).ToArray();
            return new Invoice(row.Number, row.Customer, row.Branch, row.Collector, row.Year, row.DueOn, row.Billed, collected, receipts);
        })],
        [
            new("Centro", "2026", 1_284_400, 246_000), new("Centro", "2025", 77_800, 0), new("Oeste", "2026", 818_000, 0), new("Oeste", "2025", -4_000, 0),
            new("Norte", "2026", 425_000, 108_000), new("Sur", "2026", 96_000, 0),
        ]);
    }
}
