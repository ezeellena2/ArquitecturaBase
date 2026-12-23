# Documents: los motores de Excel y de PDF

Arma archivos para cualquier área, del núcleo o de un módulo ([ADR 0055](../../../docs/decisions/0055-reportes-declarados-con-una-ficha.md)). No conoce ningún reporte ni ninguna pantalla: recibe datos ya resueltos y devuelve bytes. Quien lo usa autoriza, lee, traduce y pone el nombre del archivo.

- `Workbooks/`: el Excel, detrás de `IWorkbookWriter`. `StreamingOpenXmlWorkbookWriter` escribe una hoja renglón por renglón en un temporal que se borra al cerrar la descarga, para lo que crece con sus resultados. `ClosedXmlWorkbookWriter` arma en memoria los libros chicos de varias hojas.
- `Pdf/`: las piezas para dibujar con SkiaSharp. `PdfFonts` carga las fuentes incrustadas y `PdfTextLayout` mide, parte y dibuja un texto. Cada documento tiene su propio dibujo, que las usa.

## Al modificar

- Un texto es siempre texto: nunca se convierte en fórmula, aunque empiece con `=`. Las celdas llevan su tipo y su formato, y el ancho se mide con un tope.
- Medir, partir y dibujar comparten la misma composición, para no partir modificadores, secuencias ZWJ ni banderas. El ancho de cada letra es el de su fuente (`LinearMetrics`): redondeado a puntos enteros, un texto chico salía hasta un 7 % más ancho.
- Public Sans es la fuente principal; lo que no cubre usa Noto Emoji monocromo, que Skia emite como Type3. Las dos son OFL y van incrustadas: no se usan las del sistema. Cambiar una actualiza `Pdf/Fonts/SOURCE.md` y su licencia.
- No nombra módulos ni accede a EF, HTTP o la petición. Nada de Skia, ClosedXML ni OpenXml sale de esta capa.
- Los modelos tapan su contenido en `ToString()`: llevan datos de personas.
- El que cambia una pieza corre las pruebas de sus dos usos: acá y en Formularios.

## Referencias

- [Pruebas del Excel](../../../tests/ArquitecturaBase.Api.IntegrationTests/Documents/WorkbookWriterTests.cs) y [del texto](../../../tests/ArquitecturaBase.Api.IntegrationTests/Documents/PdfTextLayoutTests.cs), sin Docker.
- [Procedencia de las fuentes](Pdf/Fonts/SOURCE.md).
- [El PDF de una respuesta](../Modules/BusinessForms/Pdf/AGENTS.md), que las usa.
