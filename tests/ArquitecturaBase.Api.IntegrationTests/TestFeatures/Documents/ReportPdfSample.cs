using System.Globalization;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Documents;

/// <summary>An invented sales report, as the core hands it to the PDF: with everything calculated and written.</summary>
internal static class ReportPdfSample
{
    private static readonly string[] Customers = ["Comercial Demo S.A.", "Constructora Demo S.A.", "Distribuidora Demo S.A.",
        "Servicios Demo S.R.L.", "Librería Demo", "Taller Demo", "Estudio Demo", "Mutual Demo"];
    private static readonly string[] Branches = ["Centro", "Norte", "Oeste"];
    private static readonly string[] Sellers = ["Bruno Díaz", "Carla Paz", "Diego Luna", "Elena Ríos", "Fabio Sosa"];

    public static readonly ReportPdfColumn[] Columns =
    [
        new("Número", ReportPdfColumnKind.Whole), new("Fecha", ReportPdfColumnKind.Whole), new("Cliente"), new("Sucursal"), new("Vendedor"),
        new("Importe ($)", ReportPdfColumnKind.Number, Strong: true), new("A cobrar ($)", ReportPdfColumnKind.Number),
        new("Vence", ReportPdfColumnKind.Whole), new("Estado"),
    ];

    public static ReportPdf Of(int rows, string culture = "es") => new(new("Empresa Demo", null, "#285A3D", "#DFE8D9"), "Ventas",
        "Datos del 23/12/2026, 08:40", [new("Vendedor", string.Join(", ", Sellers)), new("Sucursal", string.Join(", ", Branches))],
        [
            new("Vendido", "$ 68.295.800", "83 ventas"), new("Cobrado", "$ 49.501.700", "61 ventas"),
            new("A cobrar", "$ 12.904.000", "14 ventas"), new("Vencido", "$ 5.890.100", "8 ventas"),
        ],
        [
            new("Ventas por mes ($)", true, [new("07/2026", .84, "13,2 M"), new("08/2026", .35, "5,5 M"), new("09/2026", .59, "9,3 M"),
                new("10/2026", 1, "15,7 M"), new("11/2026", .88, "13,9 M"), new("12/2026", 0, "0")]),
            new("Ventas por cliente ($)", false, [.. Customers.Select((name, index) =>
                new ReportPdfBar(name, 1 - index * .12, Number(15_725_000 - index * 1_900_000), DisplayNumbers.Percent(23 - index * 2, culture)))]),
        ],
        new(Columns, [.. Enumerable.Range(1, rows).Select(Row)]),
        (page, pages) => culture == "en" ? $"Page {page} of {pages}" : $"Página {page} de {pages}");

    /// <summary>The same report with columns to spare: as many as <paramref name="count"/>, each with its own title.</summary>
    public static ReportPdf WithColumns(int count, int rows)
    {
        var report = Of(rows);
        return report with
        {
            Table = new([.. Enumerable.Range(0, count).Select(index => Columns[index % Columns.Length] with { Title = $"{Columns[index % Columns.Length].Title} {index + 1}" })],
                [.. report.Table!.Rows.Select(row => (IReadOnlyList<ReportPdfCell>)[.. Enumerable.Range(0, count).Select(index => row[index % row.Count])])]),
        };
    }

    public static string NumberOf(int row) => "V-" + (1000 + row).ToString(CultureInfo.InvariantCulture);

    private static IReadOnlyList<ReportPdfCell> Row(int row)
    {
        var overdue = row % 7 == 0;
        return [new(NumberOf(row)), new(Day(new DateOnly(2026, 12, 22).AddDays(-row % 170))), new(Customers[row % Customers.Length]),
            new(Branches[row % Branches.Length]), new(Sellers[row % Sellers.Length]), new(Number(63_900 + row * 1_234)),
            new(row % 3 == 0 ? "0" : Number(63_900 + row * 1_234)), new(Day(new DateOnly(2027, 1, 21).AddDays(-row % 170))),
            new(overdue ? "Vencida" : row % 3 == 0 ? "Cobrada" : "A cobrar", overdue ? ReportTone.Danger : ReportTone.Neutral)];
    }

    private static string Number(decimal value) => DisplayNumbers.Number(value, "es");
    private static string Day(DateOnly value) => value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
