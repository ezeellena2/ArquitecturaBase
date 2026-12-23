# Agregar un reporte

Un reporte es **una clase**: dice qué columnas, filtros, totales y gráficos tiene y de dónde salen sus filas. Con eso ya hay una pantalla
en `/reportes/<clave>`, un Excel y un PDF, en español y en inglés, con sus permisos y sus topes. El motivo está en el
[ADR 0055](../decisions/0055-reportes-declarados-con-una-ficha.md).

Sirve para el núcleo, para un módulo y para el código propio de una empresa ([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md)).
Ninguno toca al otro: cada uno registra lo suyo.

## Pasos

1. **Dos permisos**, ver y exportar, con la [receta de permisos](permiso-nuevo.md). Exportar va aparte porque un archivo sale de la
   aplicación.
2. **Los textos** en los `.resx` del dueño, en los dos idiomas.
3. **La clase**, en `Channels/` del área o del módulo:

   ```csharp
   internal sealed class SalesReport(ISaleReader sales, TimeProvider clock) : ReportSource<Sale>
   {
       public override string Key => "ventas";
       public override string ViewPermission => SalesPermissions.Read;
       public override string ExportPermission => SalesPermissions.Export;

       protected override ReportDefinition<Sale> Define(string culture) => new()
       {
           Title = SaleTexts.Title(culture), One = SaleTexts.One(culture), Many = SaleTexts.Many(culture),
           Key = sale => sale.Number,
           Sort = "-date",
           Columns =
           [
               Code("number", SaleTexts.Number(culture), sale => sale.Number),
               Date("date", SaleTexts.Date(culture), sale => sale.Date),
               Text("customer", SaleTexts.Customer(culture), sale => sale.Customer),
               Number("amount", SaleTexts.Amount(culture), sale => sale.Amount, decimals: 2) with { Strong = true },
           ],
           Search = new(SaleTexts.Search(culture), sale => sale.Number + " " + sale.Customer),
           Filters =
           [
               Choice("customer", SaleTexts.Customer(culture), SaleTexts.AnyCustomer(culture), sale => new(sale.CustomerId, sale.Customer))
                   with { Pinned = true, By = SaleTexts.ByCustomer(culture) },
               Month("month", SaleTexts.Month(culture), SaleTexts.AnyMonth(culture), sale => sale.Date) with { By = SaleTexts.ByMonth(culture), Several = false },
           ],
           Measures = [Sum("amount", SaleTexts.Title(culture), sale => sale.Amount, new(0, "$ "))],
           Totals = [new(SaleTexts.Sold(culture), "amount")],
           Charts = [new("month", "amount"), new("customer", "amount")],
       };

       protected override async Task<Result<ReportRows<Sale>>> ListAsync(ReportQuery query, CancellationToken cancellationToken) =>
           new ReportRows<Sale>(await sales.ListAsync(cancellationToken), clock.GetUtcNow().UtcDateTime);
   }
   ```

4. **Registrarla** en el `*Registration.cs` del dueño:
   `services.TryAddEnumerable(ServiceDescriptor.Scoped<IReportSource, SalesReport>())`.
5. **Probarla**: que las filas y los totales sean los que tienen que ser. Filtrar, ordenar, exportar y los permisos ya están probados en el
   núcleo. El ejemplo completo es [`SalesReport`](../../tests/Shared/Reports/SalesReport.cs), el reporte de las pruebas.
6. **El menú**, si va: un ítem en `navigation.ts` del front, con su permiso de ver.

**En una pantalla que ya existe** no hace falta la pantalla genérica. Se agrega `<ReportExport report="…" query={…} count={…} many="…"/>`
a las acciones de su `Page` y exporta lo que se ve, con sus filtros y su orden
([front](../../../ArquitecturaBaseFront/src/shared/reports/AGENTS.md)).

## Qué pone cada parte

| La ficha dice | Aparece |
| --- | --- |
| `Columns` | La tabla, el orden, el PDF y el Excel. Con `Hidden`, sólo en «Todas las columnas» del Excel |
| `Search` | La caja de búsqueda, sin importar acentos ni mayúsculas |
| `Filters` | La barra. Con `Pinned` va a la vista (hasta tres) y con `Several = false` acepta una sola opción |
| `Measures` y `Totals` | Los números de arriba, en la pantalla y en el PDF |
| `Charts`, por un filtro con `By` | Barras por mes si el filtro es `Month`; si no, el reparto de mayor a menor |
| `Detail` | «Una por artículo» en el Excel |
| `Files` | Qué archivos ofrece. Sin decir nada, los dos |

Lo que no se declara no aparece.

## Reglas

- **Un solo cálculo.** Los totales y los gráficos salen de las mismas filas para la pantalla, el PDF y el Excel. Nadie más suma un reporte.
- **Con una fila por renglón de adentro no van los números del registro**, porque se repetirían y al sumarlos darían de más. Van los del
  renglón.
- **Un número que no se suma**, como un código, es `Code`. Un promedio es una medida con `Adds = false`, así no muestra porcentajes.
- **Un dato de otro sistema** lleva `FromOtherSystem = true` y la hora en que se leyó. El Excel lo dice en cada fila y el PDF, arriba.
- **Topes:** la pantalla muestra hasta 100.000 registros. Un archivo lleva hasta 10.000 y el Excel, hasta 100.000 filas, en 30 segundos.
  Al pasarse avisa y pide filtrar: nunca corta un archivo.
- **Si la fuente puede traer más que eso, filtra en su propia consulta.** El filtro se declara con `new(…)`, sin `Of`; la búsqueda, sin
  texto; el orden, con `SourceSorts`; y la fuente devuelve en `Names` los nombres de lo elegido. Corta en `query.Limit` más uno.
- **La fuente sólo lee.** No guarda ni abre transacciones. Con `query.UserId` limita las filas a lo que esa persona puede ver.
