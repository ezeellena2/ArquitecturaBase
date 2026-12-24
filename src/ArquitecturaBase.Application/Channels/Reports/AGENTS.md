# Reports: la ficha de un reporte y su cálculo

`ReportSource<TRow>` es la clase de la que hereda quien escribe un reporte: su ficha (`Define`) y sus filas (`ListAsync`). `TabbedReportSource<TData>` es la de uno con varias preguntas: lee una vez (`LoadAsync`) y cada `ReportTab<TData, TRow>` tiene su ficha y saca sus filas de ahí. Las piezas para escribir una ficha están en `ReportSheet<TRow>`, de la que heredan las dos. `ReportCalculation` hace lo demás, una sola vez y para todos: qué filas cumplen, en qué orden, los totales, los gráficos y las opciones de cada filtro. `ReportMonths` arma los meses de un filtro por período o por vencimiento. `ReportClientCapabilitySource` avisa que hay reportes (`reports` en `installedFeatures`) si hay alguno registrado, sin construirlo.

Cómo escribir uno está en la [receta](../../../../docs/guides/agregar-un-reporte.md). Las reglas, en [reportes](../../../../docs/features/reportes.md).

## Al modificar

- **Nadie más suma un reporte.** La pantalla y los archivos leen el mismo `ReportReading`.
- No nombra ningún reporte, módulo ni pantalla, y no traduce lo del dueño: los textos de la ficha llegan ya escritos en su idioma.
- Un registro se construye cuando alguien lo pide (`Records`): la pantalla sólo arma su página, aunque haya miles.
- Lo que no tiene valor va último en los dos sentidos. Dos iguales conservan el orden en que llegaron.
- Lo que no entra en un reparto se mide sobre sus filas, cada una una vez: una fila puede estar en varias opciones.
- Un porcentaje sale sólo si las partes suman el total y ninguna es negativa. Una medida sobre ninguna fila es cero (`Over`): un promedio de nada no es un número.
- En la pantalla (`ForScreen`), un total con `Choice` y cada gráfico no se achican con su propio filtro, así se pasa de una opción a otra, y lo elegido siempre tiene su barra. En un archivo va sólo lo que cumple: puede salir de la empresa.
- Un pedido puede traer filtros de cualquier solapa y cada una usa los suyos. Uno que no es de ninguna se rechaza. Una opción elegida en otra solapa conserva su nombre acá aunque no haya nada de ella.
- Lo que no se lista (`Listed`) sigue en los totales y en los gráficos.
- Una opción elegida que ya no existe no encuentra nada y se sigue nombrando: un mes, como mes; otra, por lo que sepa otra solapa o por su valor.
- Una fuente que ya filtra en su consulta declara el filtro sin `Of`, la búsqueda sin texto y su orden en `SourceSorts`. Acá no se vuelve a filtrar ni a ordenar. Una solapa aplica así, en `Rows`, el filtro que cambia lo que suma cada fila.

## Referencias

- [Pruebas](../../../../tests/ArquitecturaBase.Application.UnitTests/Channels/Reports), con los dos [reportes de prueba](../../../../tests/Shared/Reports): ventas, y cobranzas con solapas.
- [Servicios que lo usan](../../Services/Reports/AGENTS.md) y [ADR 0055](../../../../docs/decisions/0055-reportes-declarados-con-una-ficha.md).
