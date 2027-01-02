# Reportes: ver y exportar

Un reporte es una pantalla con filtros, totales, gráficos y una tabla, que se baja en Excel y en PDF. Cualquier área, módulo o empresa
suma los suyos escribiendo una sola clase ([receta](../guides/agregar-un-reporte.md), [ADR 0055](../decisions/0055-reportes-declarados-con-una-ficha.md)).
La base trae el motor y ningún reporte.

## Qué ve cada persona

- Cada reporte tiene **dos permisos: ver y exportar**. Exportar sin ver no abre nada. A quien sólo puede ver no le aparece «Exportar», y
  el servidor responde 403 si lo pide igual.
- La pantalla es `/reportes/<clave>`, con lo que dice su ficha y nada más. Un reporte que no está instalado da 404.
- «Actualizar» vuelve a leer los datos. Un reporte que sale de otra base puede usar hasta cinco minutos lo que ya leyó, así que cambiar
  de solapa, filtro o página no espera otra vez. La pantalla no dice de cuándo son (02/01/2027); el Excel y el PDF, sí.
- Los filtros funcionan como en los [listados](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#filtros-con-varias-opciones): adentro
  de uno alcanza con una opción y entre filtros se cumplen todos. La búsqueda no mira acentos ni mayúsculas.
- **Los totales y los gráficos son de todo lo que cumple los filtros**, no de la página.
- **Una tabla puede terminar con un renglón de totales**, «Total (23)», con la suma de las columnas que lo declaran. Suma todo lo que se lista, no la página, y sale igual en el PDF. El Excel lleva sólo filas.
- Un gráfico de reparto tiene hasta ocho barras: las siete más grandes y «Otras 4 opciones» con el resto. Uno por mes muestra los
  últimos 36, también los que están en cero. Uno por mes de vencimiento muestra lo vencido, los doce meses que siguen hasta el último con
  algo, lo que vence después y lo que no tiene fecha.
- **Lo que hay que mirar primero,** como lo vencido, va en rojo **y rayado**: el rojo solo no lo distingue quien no ve bien los colores, ni
  nadie en un papel sin color.
- Fechas y números van en el idioma de la persona, y las horas, en la zona de su perfil o la del negocio.

## Solapas

Un reporte que contesta varias preguntas sobre los mismos datos tiene una solapa para cada una
([elegido](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#un-reporte-con-solapas--2026-12-24) el 24/12/2026, AB-456). Es una
sola pantalla, un solo lugar en el menú y un solo permiso.

- **Cada solapa tiene lo suyo:** columnas, filtros, búsqueda, orden, totales, gráficos y archivos. Los datos se leen una sola vez.
- **Un filtro que comparten queda puesto** al cambiar de solapa. La búsqueda, el orden y la página no.
- **La que tiene algo pendiente dice cuántos,** «Recibos sin cargar (3)», también desde las demás, con sus propios filtros.
- La dirección guarda la solapa, así se puede mandar por mensaje o volver atrás.

## Tocar para filtrar y abrir una fila

- **Un total o una barra filtra** al tocarlo: deja sólo esa opción. Tocarlo de nuevo la saca. Lo elegido queda marcado y las demás barras
  siguen a la vista, para pasar de una a otra. En un archivo va sólo lo filtrado, porque puede salir de la empresa.
- **Una fila se abre** y muestra todos sus datos, también los que la tabla no lleva, con todos los decimales y lo que tiene adentro, como los
  recibos de una factura.
- **Lo que no se lista se dice.** Si la tabla deja afuera saldos chicos, siguen dentro de los totales y un renglón debajo cuenta cuántos son
  y cuánto suman. También sale en el PDF y en la vista previa del Excel.
- **Un dato que falta dice «Sin dato»,** nunca cero, y el total que no lo incluye lo aclara en su nombre.

## En el menú

Cada reporte está en el menú de su área, como «🛒 Comercial», y lo ve quien puede abrirlo ([elegido](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#reportes-en-el-menú--2026-12-23) el 23/12/2026, AB-455).

- **El área la dice el reporte,** con su nombre en cada idioma y un emoji. Es obligatoria: no hay un menú «Reportes», porque la gente busca
  por su trabajo y no por el tipo de pantalla.
- **Un solo menú por nombre.** Si ya hay una carpeta de formularios que se llama igual, aunque cambien mayúsculas o acentos, el área es esa
  carpeta, con su emoji: primero sus formularios y después los reportes.
- **Aparece solo.** Uno nuevo no toca el front, y al apagar su módulo se va. A quien no puede ver ninguno de un área, esa área no le aparece.
- **Una instalación sin reportes no pregunta nada:** `installedFeatures` trae `reports` sólo si hay alguno.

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
| `GET api/reports` | Los que puede ver la cuenta, por nombre y con su área |
| `GET api/reports/{clave}` | La ficha: sus solapas, con columnas, filtros y archivos de cada una, y si la cuenta puede exportar |
| `POST api/reports/{clave}/search` | Una página ya escrita de una solapa, con los totales, los gráficos y las opciones de los filtros |
| `POST api/reports/{clave}/record` | Un registro de esa lista, con todos sus datos y lo que tiene adentro |
| `POST api/reports/{clave}/preview` | Una hoja del PDF como imagen o las primeras filas del Excel |
| `POST api/reports/{clave}/export` | El archivo |

Van por POST porque llevan varios filtros con varias opciones, y así tampoco quedan en los registros de direcciones. Piden sesión; el
permiso lo comprueba el servicio, porque es el de cada reporte.

## Lo que falta

Mandar un reporte por correo, repetirlo y consultarlo desde el asistente o el MCP son las
[etapas que siguen](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#etapas).
