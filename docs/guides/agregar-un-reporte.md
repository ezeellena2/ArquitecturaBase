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

       protected override ReportArea Area(string culture) => new(SaleTexts.Area(culture), "🛒");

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
   núcleo. Los ejemplos completos son los de las pruebas: [`SalesReport`](../../tests/Shared/Reports/SalesReport.cs) y, con solapas,
   [`CollectionsReport`](../../tests/Shared/Reports/CollectionsReport.cs).
6. **El menú** sale solo: el reporte aparece en el menú de su `Area` a quien lo puede ver ([reglas](../features/reportes.md#en-el-menú)). El
   área es de la empresa, no del módulo, y es obligatoria: usá el mismo nombre y el mismo emoji en todos los reportes de esa área.

**En una pantalla que ya existe** no hace falta la pantalla genérica. Se agrega `<ReportExport report="…" query={…} count={…} many="…"/>`
a las acciones de su `Page` y exporta lo que se ve, con sus filtros y su orden
([front](../../../ArquitecturaBaseFront/src/shared/reports/AGENTS.md)).

## Con solapas

Cuando el reporte contesta varias preguntas sobre los mismos datos, hereda de `TabbedReportSource<TDatos>` y tiene una `ReportTab` por
pregunta. Los datos se leen una vez y cada solapa saca sus filas de ahí:

```csharp
internal sealed class CollectionsReport(IInvoiceReader invoices, TimeProvider clock) : TabbedReportSource<Ledger>
{
    protected override string Title(string culture) => CollectionTexts.Title(culture);
    protected override ReportArea Area(string culture) => new(CollectionTexts.Area(culture), "💵");
    protected override IReadOnlyList<IReportTab<Ledger>> Tabs { get; } = [new PendingTab(), new MissingTab()];

    protected override async Task<Result<ReportData<Ledger>>> LoadAsync(ReportQuery query, CancellationToken cancellationToken) =>
        new ReportData<Ledger>(await invoices.ReadAsync(cancellationToken), clock.GetUtcNow().UtcDateTime);
}

internal sealed class MissingTab : ReportTab<Ledger, Invoice>
{
    public override string Id => "missing";
    public override bool Counted => true;
    protected override string Name(string culture) => CollectionTexts.Missing(culture);
    protected override IReadOnlyList<Invoice> Rows(Ledger content, ReportQuery query) => [.. content.Invoices.Where(invoice => invoice.Missing.Count > 0)];
    protected override ReportDefinition<Invoice> Define(string culture) => new() { /* como la de arriba, sin el área */ };
}
```

- **La primera es la que se abre.** `Name` es lo que dice la solapa («Sin cargar») y `Title`, lo que se lista («Facturas con recibos sin
  cargar»), que es también el nombre del archivo.
- **El mismo `Id` de filtro en dos solapas es el mismo filtro:** lo elegido queda al pasar de una a otra. Escribilo una vez y usalo en las dos.
  Va en la dirección de la pantalla, así que no puede ser `tab`, `record`, `page`, `pageSize`, `search` ni `sort`.
- **`Counted`** muestra cuántos registros tiene al lado del nombre. Dejalo para lo que espera a alguien.
- **Un filtro que cambia lo que suma cada fila,** y no qué filas hay, lo aplica `Rows` con `query.ValuesOf("year")`: se declara sin `Of` y sus
  opciones van en `Options`.

## Los datos están en otra base

Si salen de un sistema de la empresa, el módulo los lee por la conexión que se administra en
[Bases externas](../features/bases-externas.md#lecturas-de-un-módulo). El lector va en `Infrastructure`, con la consulta en su código, y su
contrato en `Interfaces/Integrations`. No va en `Interfaces/Persistence`: ésa es la base de la aplicación, y sus listas no devuelven errores.

```csharp
internal sealed class SaleReader(IExternalDataReader external, IOptions<SalesOptions> options) : ISaleReader
{
    private static readonly ExternalDataQuery Sales = new("sales.list",
        "SELECT v.Number, v.SoldOn, v.Amount FROM dbo.Sales v WHERE v.SoldOn >= @from", MaximumRows: 100_000);

    public Task<Result<IReadOnlyList<SaleRow>>> ListAsync(DateTime from, CancellationToken cancellationToken) =>
        external.ListAsync(options.Value.Connection, Sales with { Parameters = new Dictionary<string, object> { ["@from"] = from } },
            record => new SaleRow(record.GetString(0), record.GetDateTime(1), record.GetDecimal(2)), cancellationToken);
}
```

Para que cambiar de solapa o de filtro no vuelva a leer, la fuente pide por `IExternalDataCache`, que guarda lo leído cinco minutos:

```csharp
var sales = await cache.ReadAsync<ISaleReader, DateTime, IReadOnlyList<SaleRow>>(options.Value.Connection, $"sales:{from:yyyyMMdd}:v1", from,
    static (reader, from, ct) => reader.ListAsync(from, ct), query.Refresh, cancellationToken);
```

- El nombre lleva todo lo que cambia el resultado y termina en la versión de su forma: si cambia el tipo, sube. Si el lector depende de quién
  mira, no se guarda así.
- `query.Refresh` es «Actualizar». La hora del reporte es `sales.Value.ReadAtUtc`, la de la lectura.
- Guardá lo que usan todas las solapas en una sola lectura. Lo que sólo se ve adentro de un registro se lee aparte, cuando `query.WithDetail`.
- El código de la conexión es configuración de la instalación. Los valores van siempre como parámetros, nunca pegados al texto.
- Un texto viaja como `nvarchar`. Si la columna es `varchar`, como en muchos sistemas viejos, convertilo en la consulta
  (`CAST(@code AS varchar(10))`): si no, SQL Server puede recorrer la tabla entera en lugar de usar su índice.
- **Muchos valores se unen como una tabla**, `FROM (VALUES (@c0), (@c1)) v (code) JOIN dbo.Sales s ON s.Code = v.code`, y no con `IN`. Si la
  columna no usa un índice, un `IN` compara cada fila con cada valor: con 500 valores y 250.000 filas tardó 4 segundos, y unida, 0,2. Entran
  hasta 2.100 parámetros por consulta.
- **Una suma por fila va agrupada y unida** (`LEFT JOIN (SELECT Code, SUM(Amount) … GROUP BY Code)`), no como subconsulta. Si la tabla no tiene
  índice por ese dato, sumale `OPTION (HASH JOIN)`: sin eso, una lectura de 188 filas demoraba 1,9 segundos en vez de menos de 0,1.
- Medí la consulta con una base inventada del tamaño de la real antes de usarla con la de la empresa, y con los valores como parámetros: con
  los valores escritos, SQL Server puede elegir otro camino y no mostrar la demora.
- El lector trae los datos como están allá. Las cuentas y las reglas van aparte, en funciones que se prueban sin base.
- El error vuelve tal cual y la pantalla lo muestra. La fila se arma en el momento: el registro no sirve después.

## Qué pone cada parte

| La ficha dice | Aparece |
| --- | --- |
| `Columns` | La tabla, el orden, el PDF y el Excel. Con `Hidden`, sólo en «Todas las columnas» del Excel |
| `Search` | La caja de búsqueda, sin importar acentos ni mayúsculas |
| `Filters` | La barra. Con `Pinned` va a la vista (hasta tres) y con `Several = false` acepta una sola opción |
| `Measures` y `Totals` | Los números de arriba, en la pantalla y en el PDF. Con `Choice`, tocarlo filtra por esa opción; con `Detail`, dice otra cosa que cuántos suma |
| `Charts`, por un filtro con `By` | Barras por mes si el filtro es `Month` o `DueMonth`; si no, el reparto de mayor a menor. Tocar una barra filtra |
| `Highlight` de un gráfico | La parte de cada barra que se marca, como lo vencido. Su filtro lleva la lista en `Options`. Con `Rest`, una referencia dice qué es cada color |
| `Detail` | Lo que se ve adentro al abrir un registro y «Una por artículo» en el Excel |
| `Name` | Cómo se llama un registro abierto. Sin decir nada, qué es y su primer dato: «Venta V-1120» |
| `Listed` y `Note` | Los que van en la tabla cuando no son todos, y el renglón que lo cuenta debajo |
| `Empty` | Lo que dice la tabla sin nada: «No hay facturas a cobrar.» |
| En una columna, `Without` | Lo que dice cuando falta el dato: «Sin dato» |
| `ExactDecimals` | Los decimales en el registro abierto y en el Excel, cuando la tabla lleva menos |
| `Added` | La columna se suma en el renglón del final, en la pantalla y en el PDF. Sólo para números, y no en la primera columna a la vista, que dice «Total» |
| `OrderTexts` | Cómo se dicen sus dos órdenes: «lo más urgente primero» |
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
  texto; el orden, con `SourceSorts`; y la fuente devuelve las opciones en `Options` o, al menos, en `Names` los nombres de lo elegido.
  Corta en `query.Limit` más uno.
- **La opción que nombran `Choice` y `Highlight` tiene que estar en `Options` de su filtro,** si lleva lista propia. Mal escrita, el reporte
  falla al armarse y no recién cuando alguien lo mira: ese total diría siempre cero.
- **Lo que no se lista se cuenta.** Con `Listed` siempre va `Note`: esos registros siguen en los totales, y sin el renglón la suma de la
  tabla no daría.
- **La fuente sólo lee.** No guarda ni abre transacciones. Con `query.UserId` limita las filas a lo que esa persona puede ver.
