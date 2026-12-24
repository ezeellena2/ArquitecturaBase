using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Tests.Shared.Reports;

internal enum SaleState { Paid, Pending, Overdue }

internal sealed record SaleItem(string Article, int Quantity, decimal Price);

internal sealed record Sale(string Number, DateOnly Date, string Customer, string Branch, string Seller, string Payment, DateOnly DueOn, SaleState State,
    DateTime LoadedAtUtc, IReadOnlyList<SaleItem> Items)
{
    public decimal Amount => Items.Sum(item => item.Quantity * item.Price);
    public decimal Pending => State == SaleState.Paid ? 0 : Amount;
}

/// <summary>
/// The report of the tests, with invented sales: what a module writes to have its screen, its Excel and its PDF. It is only its sheet
/// and where its rows come from.
/// </summary>
internal sealed class SalesReport(IReadOnlyList<Sale>? sales = null, bool fromOtherSystem = false) : ReportSource<Sale>
{
    public const string ReportKey = "test-sales";
    public const string View = "test-reports.read";
    public const string Export = "test-reports.export";
    public static readonly DateTime ReadAtUtc = new(2026, 12, 23, 11, 40, 0, DateTimeKind.Utc);

    public override string Key => ReportKey;
    public override string ViewPermission => View;
    public override string ExportPermission => Export;

    protected override ReportArea Area(string culture) => new(culture == "en" ? "Sales team" : "Comercial", "🛒");

    protected override ReportDefinition<Sale> Define(string culture)
    {
        string T(string spanish, string english) => culture == "en" ? english : spanish;
        string StateName(SaleState state) => state switch
        {
            SaleState.Paid => T("Cobrada", "Paid"),
            SaleState.Pending => T("A cobrar", "Outstanding"),
            _ => T("Vencida", "Overdue"),
        };
        ReportOption Option(SaleState state) => new(state.ToString(), StateName(state));
        return new()
        {
            Title = T("Ventas", "Sales"),
            One = T("venta", "sale"),
            Many = T("ventas", "sales"),
            Key = sale => sale.Number,
            Sort = "-date",
            Columns =
            [
                Code("number", T("Número", "Number"), sale => sale.Number),
                Date("date", T("Fecha", "Date"), sale => sale.Date),
                Text("customer", T("Cliente", "Customer"), sale => sale.Customer),
                Text("branch", T("Sucursal", "Branch"), sale => sale.Branch),
                Text("seller", T("Vendedor", "Salesperson"), sale => sale.Seller),
                Text("payment", T("Forma de pago", "Payment method"), sale => sale.Payment) with { Hidden = true },
                Number("amount", T("Importe ($)", "Amount ($)"), sale => sale.Amount, decimals: 2) with { Strong = true },
                Number("pending", T("A cobrar ($)", "Outstanding ($)"), sale => sale.Pending, decimals: 2),
                Date("dueOn", T("Vence", "Due"), sale => sale.DueOn),
                State("state", T("Estado", "Status"), sale => StateName(sale.State),
                    sale => sale.State switch { SaleState.Paid => ReportTone.Success, SaleState.Overdue => ReportTone.Danger, _ => ReportTone.Neutral }, sale => (int)sale.State),
                Moment("loadedAt", T("Cargada", "Entered"), sale => sale.LoadedAtUtc) with { Hidden = true },
            ],
            Search = new(T("Buscar número o cliente", "Search number or customer"), sale => sale.Number + " " + sale.Customer),
            Filters =
            [
                Choice("seller", T("Vendedor", "Salesperson"), T("Todos los vendedores", "Any salesperson"), sale => new(sale.Seller, sale.Seller))
                    with { Pinned = true, By = T("por vendedor", "by salesperson") },
                Choice("branch", T("Sucursal", "Branch"), T("Todas las sucursales", "Any branch"), sale => new(sale.Branch.ToLowerInvariant(), sale.Branch)) with { Pinned = true },
                Choice("state", T("Estado", "Status"), T("Cualquier estado", "Any status"), sale => Option(sale.State))
                    with { Pinned = true, By = T("por estado", "by status"), Options = [.. Enum.GetValues<SaleState>().Select(Option)] },
                Choice("customer", T("Cliente", "Customer"), T("Todos los clientes", "Any customer"), sale => new(sale.Customer, sale.Customer)) with { By = T("por cliente", "by customer") },
                Month("month", T("Mes", "Month"), T("Todos los meses", "Any month"), sale => sale.Date) with { By = T("por mes", "by month"), Several = false },
            ],
            Measures =
            [
                Sum("amount", T("Ventas", "Sales"), sale => sale.Amount, new(0, "$ ")),
                Count("count", T("Cantidad", "Quantity")),
                new("average", T("Promedio", "Average"), rows => rows.Count == 0 ? 0 : rows.Average(sale => sale.Amount)) { Unit = new(2, "$ "), Adds = false },
            ],
            Totals =
            [
                new(T("Vendido", "Sold"), "amount"),
                new(T("Cobrado", "Paid"), "amount", sale => sale.State == SaleState.Paid),
                new(T("A cobrar", "Outstanding"), "amount", sale => sale.State == SaleState.Pending),
                new(T("Vencido", "Overdue"), "amount", sale => sale.State == SaleState.Overdue),
            ],
            Charts = [new("month", "amount"), new("customer", "amount")],
            Detail = ReportDetail.Of(T("artículo", "item"), T("artículos", "items"), (Sale sale) => sale.Items,
                ReportColumn.Text<SaleItem>("article", T("Artículo", "Item"), item => item.Article),
                ReportColumn.Number<SaleItem>("quantity", T("Cantidad", "Quantity"), item => item.Quantity),
                ReportColumn.Number<SaleItem>("price", T("Precio ($)", "Price ($)"), item => item.Price, decimals: 2)),
        };
    }

    protected override Task<Result<ReportRows<Sale>>> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Result<ReportRows<Sale>>>(new ReportRows<Sale>(sales ?? Sample, ReadAtUtc) { FromOtherSystem = fromOtherSystem });
    }

    public static IReadOnlyList<Sale> Sample { get; } = Sales(120);

    /// <summary>As many invented sales as asked, always the same ones.</summary>
    public static IReadOnlyList<Sale> Sales(int count)
    {
        string[] customers = ["Comercial Demo S.A.", "Constructora Demo S.A.", "Distribuidora Demo S.A.", "Servicios Demo S.R.L.", "Librería Demo",
            "Taller Demo", "Estudio Demo", "Mutual Demo", "Ferretería Demo", "Óptica Demo", "Imprenta Demo"];
        string[] branches = ["Centro", "Norte", "Oeste", "Sur"];
        string[] sellers = ["Bruno Díaz", "Carla Paz", "Diego Luna", "Elena Ríos", "Fabio Sosa"];
        string[] payments = ["Cuenta corriente", "Transferencia", "Efectivo"];
        string[] articles = ["Escritorio", "Silla", "Monitor", "Teclado", "Impresora"];
        return [.. Enumerable.Range(0, count).Select(index =>
        {
            var date = new DateOnly(2026, 12, 22).AddDays(-index % 170);
            var state = index % 9 == 4 ? SaleState.Overdue : index % 3 == 0 ? SaleState.Pending : SaleState.Paid;
            var items = Enumerable.Range(0, 1 + index % 3).Select(item =>
                new SaleItem(articles[(index + item) % articles.Length], 1 + (index + item) % 4, 12_500.50m + (index * 7 + item * 3) % 40 * 1_750)).ToArray();
            return new Sale("V-" + (1000 + count - index), date, customers[index * 5 % customers.Length], branches[index % branches.Length], sellers[index * 3 % sellers.Length],
                payments[index % payments.Length], date.AddDays(30), state, date.ToDateTime(new TimeOnly(15, 30), DateTimeKind.Utc), items);
        })];
    }
}
