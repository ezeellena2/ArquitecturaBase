# Reportes: ver y exportar

Un reporte es una pantalla con filtros, totales, gráficos y una tabla, que se baja en Excel y en PDF. Cualquier área, módulo o empresa
suma los suyos escribiendo una sola clase ([receta](../guides/agregar-un-reporte.md), [ADR 0055](../decisions/0055-reportes-declarados-con-una-ficha.md)).
La base trae el motor y ningún reporte.

## Qué ve cada persona

- Cada reporte tiene **dos permisos: ver y exportar**. Exportar sin ver no abre nada. A quien sólo puede ver no le aparece «Exportar», y
  el servidor responde 403 si lo pide igual.
- La pantalla es `/reportes/<clave>`, con lo que dice su ficha y nada más. Un reporte que no está instalado da 404.
- Los filtros funcionan como en los [listados](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#filtros-con-varias-opciones): adentro
  de uno alcanza con una opción y entre filtros se cumplen todos. La búsqueda no mira acentos ni mayúsculas.
- **Los totales y los gráficos son de todo lo que cumple los filtros**, no de la página.
- Un gráfico de reparto tiene hasta ocho barras: las siete más grandes y «Otras 4 opciones» con el resto. Uno por mes muestra los
  últimos 36, también los que están en cero.
- Fechas y números van en el idioma de la persona, y las horas, en la zona de su perfil o la del negocio.

## Los archivos

Todo sale de la misma lectura que la pantalla, con sus filtros y su orden. Por eso los totales no pueden diferir.

| | PDF | Excel |
| --- | --- | --- |
| Para qué | Leer, imprimir o mandar | Trabajar los datos |
| Lleva | Logo, fecha de los datos, filtros, totales, gráficos y tabla. Se elige qué partes | Una hoja con números y fechas de verdad. Se eligen las columnas y, si el reporte tiene renglones adentro, una fila por cada uno |
| Se acomoda | Hoja parada si las columnas entran. Si no, acostada, y si no alcanza se achica entera | El ancho de cada columna sale de sus datos |

- **Los filtros van completos**, con todos sus valores: quien lee el archivo no puede abrir el combo.
- **Con una fila por renglón de adentro** se repiten los textos y las fechas, para filtrar y armar una tabla dinámica. Los números del
  registro no van, porque al sumarlos darían de más.
- **Si los datos son de otro sistema**, cada fila del Excel dice cuándo se leyeron.
- **El nombre** dice qué es, de qué día y qué se filtró: «Ventas 23-12-2026, Norte.pdf».
- **La vista previa** es la hoja real del PDF o las primeras 20 filas del Excel, dibujadas por el servidor.
- **No se guardan.** El archivo se arma, se entrega y se borra. Tampoco van a los registros de la aplicación los filtros ni los datos.

## Topes

| Qué | Hasta | Al pasarse |
| --- | --- | --- |
| Registros en la pantalla | 100.000 | Pide acotar los filtros |
| Registros en un archivo | 10.000 | La pantalla sigue andando y el diálogo pide acotar |
| Filas del Excel | 100.000 | Pide acotar o elegir una fila por registro |
| Tiempo de un archivo | 30 segundos | Pide acotar |
| Archivos a la vez | Uno por persona y tres por copia de la aplicación | Espera su turno. Si no hay lugar, 429 con los segundos |

Nunca se corta un archivo en silencio.

## Rutas

| Ruta | Qué da |
| --- | --- |
| `GET api/reports/{clave}` | La ficha: columnas, filtros, qué archivos ofrece y si la cuenta puede exportar |
| `POST api/reports/{clave}/search` | Una página ya escrita, con los totales, los gráficos y las opciones de los filtros |
| `POST api/reports/{clave}/preview` | Una hoja del PDF como imagen o las primeras filas del Excel |
| `POST api/reports/{clave}/export` | El archivo |

Van por POST porque llevan varios filtros con varias opciones, y así tampoco quedan en los registros de direcciones. Piden sesión; el
permiso lo comprueba el servicio, porque es el de cada reporte.

## Lo que falta

Que estén en el menú: hoy se llega escribiendo la dirección ([AB-455](https://ezequielellena0003.atlassian.net/browse/AB-455)).

Mandar un reporte por correo, repetirlo y consultarlo desde el asistente o el MCP son las
[etapas que siguen](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#etapas).
