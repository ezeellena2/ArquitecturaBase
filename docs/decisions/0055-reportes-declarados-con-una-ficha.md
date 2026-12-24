# ADR 0055: Un reporte se declara con una ficha y el núcleo lo exporta y lo manda

## Estado

**Aceptada**, 2026-12-22, por el titular, con el punto 7 que pidió al aprobarla. La parte de ver y exportar está programada desde el
2026-12-23 ([reglas](../features/reportes.md)), con el área que ubica al reporte en el menú (AB-455). Desde el 2026-12-24 un reporte
puede tener [solapas](../features/reportes.md#solapas), se toca para filtrar y sus filas se abren (AB-456). El correo, los envíos programados
y el asistente, sin programar. Sale del diseño de
[filtrar, exportar y enviar](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#la-ficha-de-un-reporte).

## Contexto

Exportar a Excel existe en Formularios, con su permiso, sus topes y su diálogo. El PDF existe en Formularios y en ARCA. Una pantalla
nueva que quiera exportar tiene que repetir todo eso, y un módulo no puede usar las piezas de otro. Mandar un reporte por correo o
repetirlo cada semana no existe.

Los reportes que vienen son de módulos distintos, también privados ([ADR 0048](0048-codigo-propio-de-cada-empresa.md)).

## Decisión

1. **El núcleo publica un puerto, `IReportSource`.** Cada módulo registra los suyos con `TryAddEnumerable`. El núcleo no nombra a ninguno.
2. **La ficha es código con tipos:** columnas, filtros, medidas, detalle, resumen, permisos de ver y de exportar, y qué salidas ofrece.
   Lo que no se prende no existe para esa pantalla.
3. **Un solo cálculo.** La pantalla, el Excel, el PDF, el correo y el asistente leen de la misma fuente con los mismos filtros.
4. **El núcleo pone lo común:** topes, plazo, nombre del archivo, control de permisos, registro, cola y envíos programados.
5. **Los escritores de Excel y de PDF pasan al núcleo.** Formularios los sigue usando desde ahí, con su propio diálogo.
6. **Un envío programado sale a su hora por `IMessageOutbox.Schedule`** ([ADR 0050](0050-rabbitmq-y-calendario-por-eventos.md)), sin
   consultas en reposo ([ADR 0049](0049-cero-consultas-de-descubrimiento-en-reposo.md)). Antes de salir vuelve a comprobar el permiso de
   quien lo programó.

7. **La misma ficha alimenta al asistente y al [MCP de ArquitecturaBase](../features/mcp.md).** Es una sola lectura para todos los
   reportes, con el permiso de ver de cada uno. La ficha dice en cuál se ofrece, y las dos empiezan apagadas.

## Consecuencias

- Un reporte nuevo es una clase en su módulo. Exportar y enviar no se programan de nuevo.
- La ficha viaja del servidor y el front no la repite: con dos copias, un cambio en una rompería la otra. Por eso alcanza con una pantalla
  genérica, `/reportes/<clave>`. El formato se comprueba con el contrato exportado, como el resto de los DTO.
- Una solapa es una ficha más sobre los mismos datos, no otro reporte: comparten la lectura, el permiso y el lugar en el menú. Dos preguntas
  con permisos distintos son dos reportes.
- Mover los escritores toca Formularios. Va primero y solo, sin cambiar lo que exporta.
- Quien puede exportar un reporte puede mandarlo afuera. Por eso exportar es un permiso aparte de ver.

## Alternativas descartadas

- **Un botón de exportar en cada pantalla.** Es lo de hoy. Cada una repite el diálogo, los topes y el nombre.
- **Armar el archivo en el navegador.** No sirve para un envío programado, y exporta sólo la página que se ve.
- **Que la empresa arme sus reportes sin programar.** Es el [ADR 0033](0033-motores-configurables-para-procesos.md), en propuesta. Esta
  ficha puede ser su base, pero no lo necesita.
