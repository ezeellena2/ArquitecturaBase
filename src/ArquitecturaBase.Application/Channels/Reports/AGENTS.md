# Reports: la ficha de un reporte y su cálculo

`ReportSource<TRow>` es la clase de la que hereda quien escribe un reporte: su ficha (`Define`) y sus filas (`ListAsync`). `ReportCalculation` hace lo demás, una sola vez y para todos: qué filas cumplen, en qué orden, los totales, los gráficos y las opciones de cada filtro. `ReportMonths` arma los meses de un filtro por período. `ReportClientCapabilitySource` avisa que hay reportes (`reports` en `installedFeatures`) si hay alguno registrado, sin construirlo.

Cómo escribir uno está en la [receta](../../../../docs/guides/agregar-un-reporte.md). Las reglas, en [reportes](../../../../docs/features/reportes.md).

## Al modificar

- **Nadie más suma un reporte.** La pantalla y los archivos leen el mismo `ReportReading`.
- No nombra ningún reporte, módulo ni pantalla, y no traduce lo del dueño: los textos de la ficha llegan ya escritos en su idioma.
- Un registro se construye cuando alguien lo pide (`Records`): la pantalla sólo arma su página, aunque haya miles.
- Lo que no tiene valor va último en los dos sentidos. Dos iguales conservan el orden en que llegaron.
- Lo que no entra en un reparto se mide sobre sus filas, cada una una vez: una fila puede estar en varias opciones.
- Un porcentaje sale sólo si las partes suman el total y ninguna es negativa.
- Una opción elegida que ya no existe no encuentra nada y se sigue nombrando.
- Una fuente que ya filtra en su consulta declara el filtro sin `Of`, la búsqueda sin texto y su orden en `SourceSorts`. Acá no se vuelve a filtrar ni a ordenar.

## Referencias

- [Pruebas](../../../../tests/ArquitecturaBase.Application.UnitTests/Channels/Reports/ReportSourceTests.cs), con el [reporte de prueba](../../../../tests/Shared/Reports/SalesReport.cs).
- [Servicios que lo usan](../../Services/Reports/AGENTS.md) y [ADR 0055](../../../../docs/decisions/0055-reportes-declarados-con-una-ficha.md).
