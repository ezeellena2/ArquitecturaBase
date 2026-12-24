# Reports: la pantalla y los archivos de cualquier reporte

`ReportService` da la lista de los que puede ver cada cuenta, la ficha con sus solapas, una página de la pantalla y un registro abierto. `ReportExportService` da el Excel, el PDF y su vista previa. Los dos parten de la misma lectura de [`ReportSource`](../../Channels/Reports/AGENTS.md) y no conocen ningún reporte.

- `ReportAccessGuard` busca el reporte por su clave y comprueba sus permisos: la ruta es la misma para todos, así que el controller sólo pide sesión.
- `ReportQueryPolicy` arma el pedido con el idioma y la zona de la persona.
- `ReportTextPolicy` escribe cada número, fecha y nombre de archivo. Es la única: la pantalla, el PDF y la vista previa dicen lo mismo.
- `ReportWorkbookPolicy` y `ReportPdfPolicy` acomodan lo leído para los [motores](../../../ArquitecturaBase.Infrastructure/Documents/AGENTS.md).

## Al modificar

- Los topes son dos y a propósito: la pantalla muestra más de lo que lleva un archivo, así quien se pasa ve las opciones para acotar.
- Un archivo nunca se corta: pasarse de registros, de filas o de tiempo es un error que pide acotar.
- Con una fila por renglón de adentro no van los números del registro.
- Un registro se abre leyendo la misma lista, con sus filtros y su búsqueda: si ya no está, 404 `Reports.Record.NotFound`.
- Los decimales exactos (`ExactDecimals`) van donde hay lugar: el registro abierto, el Excel y su vista previa.
- Los modelos tapan su contenido en `ToString()` y nada de lo leído va a los logs.
- El límite de archivos a la vez está en `RateLimitingExtensions` (`report-files`): uno por persona, y gana el último que pidió, porque quien pasa hojas sólo quiere la que está mirando.

## Referencias

- [Reglas de los reportes](../../../../docs/features/reportes.md) y [cómo agregar uno](../../../../docs/guides/agregar-un-reporte.md).
- [Pruebas de los servicios](../../../../tests/ArquitecturaBase.Application.UnitTests/Services/Reports) y [de las rutas](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Reports/ReportsEndpointsTests.cs), que comparan los totales de la pantalla, el PDF y el Excel.
