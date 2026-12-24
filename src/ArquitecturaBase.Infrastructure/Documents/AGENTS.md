# Documents: los motores de Excel y de PDF

Arma archivos para cualquier área, del núcleo o de un módulo ([ADR 0055](../../../docs/decisions/0055-reportes-declarados-con-una-ficha.md)). No conoce ningún reporte ni ninguna pantalla: recibe datos ya resueltos y devuelve bytes. Quien lo usa autoriza, lee, traduce y pone el nombre del archivo.

- `Workbooks/`: el Excel, detrás de `IWorkbookWriter`. `StreamingOpenXmlWorkbookWriter` escribe una hoja renglón por renglón en un temporal que se borra al cerrar la descarga, para lo que crece con sus resultados. `ClosedXmlWorkbookWriter` arma en memoria los libros chicos de varias hojas.
- `Pdf/`: las piezas para dibujar con SkiaSharp. `PdfFonts` carga las fuentes incrustadas y `PdfTextLayout` mide, parte y dibuja un texto. Cada documento tiene su propio dibujo, que las usa.
- `Pdf/Reports/`: el PDF de un reporte, detrás de `IReportPdfRenderer` (XP1-A). `ReportPdfSheet` elige la hoja y los anchos, `ReportPdfLayout` decide una sola vez dónde va cada cosa, y pintar una hoja es lo mismo en el documento que en la imagen de la vista previa.

## Al modificar

- Un texto es siempre texto: nunca se convierte en fórmula, aunque empiece con `=`. Las celdas llevan su tipo y su formato, y el ancho se mide con un tope.
- Medir, partir y dibujar comparten la misma composición, para no partir modificadores, secuencias ZWJ ni banderas. El ancho de cada letra es el de su fuente (`LinearMetrics`): redondeado a puntos enteros, un texto chico salía hasta un 7 % más ancho.
- Public Sans es la fuente principal; lo que no cubre usa Noto Emoji monocromo, que Skia emite como Type3. Las dos son OFL y van incrustadas: no se usan las del sistema. Cambiar una actualiza `Pdf/Fonts/SOURCE.md` y su licencia.
- No nombra módulos ni accede a EF, HTTP o la petición. Nada de Skia, ClosedXML ni OpenXml sale de esta capa.
- El PDF de un reporte no suma nada: recibe los números calculados y escritos en `ReportPdf`. No lee la marca ni la configuración.
- La hoja va parada si las columnas entran sin apretar, con cada texto en unos dos renglones. Si no, acostada, y si no alcanza crece en la misma proporción, así se imprime entera en A4. Un número, una fecha y un código no se parten: cede el texto. Nunca se corta una columna.
- Lo que resalta de una barra va en rojo y siempre rayado: el rojo y el verde solos no se distinguen sin ver bien los colores ni en un papel sin color. La referencia va al lado del título, o debajo si no entra. El renglón de la tabla va después de su última fila y nunca solo en una hoja.
- Los colores salen de dos, el de las barras y el del encabezado de una tabla. El logo va solo si es ancho y con el nombre al lado si no (LG3-C); sin logo, el nombre.
- Los modelos tapan su contenido en `ToString()`: llevan datos de personas.
- El que cambia una pieza corre las pruebas de sus dos usos: acá y en Formularios.

## Referencias

- [Pruebas del PDF de un reporte](../../../tests/ArquitecturaBase.Api.IntegrationTests/Documents/ReportPdfRendererTests.cs), que leen el archivo de vuelta: totales, filas, hojas y márgenes.
- [Pruebas del Excel](../../../tests/ArquitecturaBase.Api.IntegrationTests/Documents/WorkbookWriterTests.cs) y [del texto](../../../tests/ArquitecturaBase.Api.IntegrationTests/Documents/PdfTextLayoutTests.cs), sin Docker.
- [Procedencia de las fuentes](Pdf/Fonts/SOURCE.md).
- [El PDF de una respuesta](../Modules/BusinessForms/Pdf/AGENTS.md), que las usa.
