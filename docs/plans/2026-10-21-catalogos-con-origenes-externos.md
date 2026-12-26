# Catálogos: hoja de ruta

**Estado al 2026-11-18:** implementación parcial. Están programadas las fases 1, 2 y 4: [E1 y E2](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23) y el asistente que arma catálogos e importa la planilla ([etapa 1](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04) y [etapa 2](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-2-planillas-2026-11-09-a-2026-11-11) de la IA). También existe la copia local de un origen, por ahora sólo para las listas que trae un módulo ([`External`](../features/formularios.md#catálogos-que-mantiene-un-módulo--external-2026-11-11), 2026-11-11). Las fases 3, 5 y 6 siguen como propuesta: no se programan hasta que el usuario las defina. La prueba física de E1 y E2 sigue en el [piloto único real](verificacion-y-produccion.md#formularios-piloto-único-con-meta-después-de-e2). El 2026-11-19 se sumó lo que mostraron [dos bases reales del mismo ERP](#dos-bases-reales-del-mismo-erp-2026-11-19). [Borrar un catálogo que nunca se usó](../features/formularios.md#borrar-un-catálogo-que-nunca-se-usó--bc1-a-2026-12-08) (BC1-A) se programó y se retiró de acá el 2026-12-08. El 2026-12-13 se resolvió la conectividad (túnel del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md)) y se propuso el [origen base externa](#origen-base-externa-bx-2026-12-13) (BX), con el [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md) en propuesta.

## Lo que definió el usuario

No se vuelve a preguntar.

- **Un caso real: listas que ya viven en el ERP de la empresa.** Hace falta traerlas (por ejemplo, proveedores) y, más adelante, un conector a esa base. El mismo ERP lo usan varias empresas.
- **Primer paso: Excel, con una plantilla definida por el catálogo.** Implementado en [E1-A](../features/formularios.md#carga-de-catálogos-desde-una-planilla--e1-a-2026-10-22).
- **Tipos de datos validados al cargar.** El tipo de valor de las opciones está implementado en [E1-B](../features/formularios.md#catálogos-con-tipo-de-valor--e1-b-2026-10-22); los tipos de los campos extra están implementados en [E2](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23).
- **Nada fijo en el código:** el catálogo, sus campos y sus tipos son configuración. En el código vive solo el conjunto de tipos y el mecanismo de importación y validación.
- **Catálogos grandes:** hasta 10.000 opciones por catálogo.
- **Quién configura los orígenes:** las dos posibilidades, nosotros en la implementación y el cliente.
- **El asistente ayuda:**
  - arma un catálogo a pedido y devuelve su plantilla;
  - lee el Excel que sube la persona, propone a qué catálogo va y cómo se mapea, y lo importa cuando la persona confirma;
  - en la sección Catálogos hay una entrada o una guía para usarlo.
- **El sistema va a vivir en Azure.** Lo que se diseñe tiene que permitir que cualquier sistema se conecte, no solo un ERP en particular.

## La idea central: el origen alimenta una copia local

Cualquiera sea el origen (Excel, una API o una base), las opciones se guardan en una **copia local** dentro de nuestra base, y **los formularios siempre leen esa copia**. Nunca se consulta el sistema del cliente al mandar un formulario. Los catálogos `External` ya funcionan así con las listas de un módulo instalado (`IStructuredCatalogFeed`, ARCA): sólo lectura, una lectura por día con reserva y lock, lo que deja de venir queda inactivo y una falla guarda su motivo. Los orígenes 2 a 5 lo reusarían con su propia fuente. Así:
- si el sistema del cliente se cae, los formularios siguen andando;
- lo que deja de venir queda inactivo, no se borra;
- cambiar de origen no toca formularios, WhatsApp ni el asistente.

## Campos extra del catálogo

E2 implementó campos tipados, fuente única en otro catálogo Manual, datos de las personas, filtros por destinatario y la presentación elegida para WhatsApp. Los valores se sellan al responder y se conservan en planilla, detalle, Excel y PDF. Las reglas están en [formularios](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23); CE1, CE2, CE3-B, CE4-A, CE5 y CE6 conservan la elección visual en el [front](../../../ArquitecturaBaseFront/docs/design/catalogos-campos-extra.md).

Completar otras preguntas a partir de un dato de la opción, por ejemplo el CUIT, sigue siendo una propuesta posterior. El origen externo alimentaría estos mismos catálogos; no cambia el contrato del envío ni agrega campos empresariales al código.

## El asistente arma catálogos e importa

Sigue la regla de siempre: **la IA propone, una persona aprueba y el sistema ejecuta** ([ADR 0019](../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md), [ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md)).

- **Crear a pedido.** Por ejemplo: «Creame un catálogo de proveedores con CUIT, razón social, rubro y zona». El asistente propone los campos y sus tipos, la persona los aprueba, el catálogo se crea inactivo y el asistente ofrece la plantilla.
- **Importar un Excel que ya tiene la persona:**
  - el servidor le pasa al modelo **solo los encabezados y unas pocas filas de muestra**, nunca el archivo entero;
  - el modelo propone el catálogo y el mapeo;
  - la persona confirma;
  - la importación la hace el sistema, por el [recorrido de E1-A](../features/formularios.md#carga-de-catálogos-desde-una-planilla--e1-a-2026-10-22).
- **Desde la sección Catálogos:** una entrada del tipo «Pasale tu Excel al asistente».

**Implementado** en las etapas 1 y 2 de [la IA arma formularios y catálogos](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04): la
propuesta en una tarjeta en el chat de Inicio (IA1-A), por WhatsApp un resumen con «Crear catálogo» y «Cambiar algo» (IA3-A),
el catálogo creado inactivo con la importación pendiente desde la copia de la planilla y «Armar con la IA» en Catálogos. Las
reglas vigentes están en [formularios](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-2-planillas-2026-11-09-a-2026-11-11).

## Más de 200 opciones

WhatsApp muestra hasta 200 opciones por pregunta en el desplegable y hasta 20 en elegir varias. Para catálogos grandes:
- **Filtrar por persona,** con los campos extra de filtro (implementado en E2).
- **Elegir primero por un campo,** con hasta 200 opciones por valor ([LD1-A y LD2-A](../features/formularios.md#elegir-primero-por-un-campo--ld1-a-2026-11-07), implementado).
- **Búsqueda en vivo:** la persona escribe y WhatsApp consulta nuestras opciones. Necesita el [intercambio cifrado con Meta](formularios/README.md#otros-pendientes), que está pendiente. **Con listas reales de miles de filas, sube de prioridad.**

## Los orígenes

| Origen | Cómo funciona | Riesgo |
| --- | --- | --- |
| **1. Excel o CSV** | Implementado en [E1-A](../features/formularios.md#carga-de-catálogos-desde-una-planilla--e1-a-2026-10-22). | Ninguno: no tocamos su sistema. |
| **2. Recepción por API** | El sistema del cliente nos manda la lista con una clave que solo sirve para ese catálogo. | Bajo: no guardamos credenciales ajenas. |
| **3. Conector en su red** | Un programa chico, junto a su base, lee la consulta configurada y nos manda la lista por el origen 2. **Solo hace conexiones de salida:** no hace falta VPN ni abrir puertos. | Medio: hay que distribuirlo y mantenerlo. |
| **4. Lectura de su API** | Configuramos dirección, autenticación, paginación y mapeo, y el sistema la lee cada cierto tiempo. | Medio: guardamos una credencial suya. |
| **5. Conexión directa a su base** | Por el túnel del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md), con un usuario que sólo lee. La app compila una lectura definida, sin SQL escrito por nadie: [origen base externa](#origen-base-externa-bx-2026-12-13). | Medio: guardamos una credencial suya, cifrada, y el túnel corre en su red. [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md) en propuesta. |

**Plantillas de origen.** Para un sistema conocido se guarda la consulta de proveedores y su mapeo, lista para reusar en otra instalación con el mismo sistema. Son datos que se cargan, no código.

## Conectividad: resuelta con un túnel (2026-12-07)

Cada empresa tiene su instalación en Azure ([producción por cliente](2026-11-27-produccion-por-cliente.md)) y la base del
ERP queda en su red. El [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) eligió un túnel saliente:
- en un Windows de la red del cliente corre el servicio `cloudflared`, que sólo hace conexiones de salida, sin VPN ni
  puertos abiertos;
- en la Container App corre un sidecar por túnel, y la Api se conecta a `127.0.0.1:<puerto>`;
- el módulo `ExternalDatabases` da de alta la conexión y comprueba que el usuario sólo lea.

La receta está en [conectar una base externa por túnel](../guides/conectar-base-externa-por-tunel.md). La VPN de sitio a
sitio, Tailscale y el puerto abierto quedaron descartados en el ADR. El conector propio (origen 3) no hace falta para
SQL Server: el túnel lleva la conexión y la lectura la hace la app.

**Consultas en vivo** (el stock, el saldo): no son catálogos, porque no se copian. Van en las
[consultas a la base de la empresa](2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13) del
plan del asistente, con la misma lectura definida del [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md).
MCP queda para servidores de terceros en internet ([ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md)).

## Sincronización y seguridad (orígenes externos)

- **Sincronización:** leer → validar → diferencias → aplicar → reporte, con las mismas protecciones que la importación de Excel.
- **Robustez:** leer no tiene efecto afuera, así que alcanza la reserva corta y el lock de los catálogos `External`, sin operación durable ni reintentos ([ADR 0018][0018]). El estado se ve: «Actualizado hace 2 h · 1.240 opciones» o «Falló la última actualización: …».
- **Credenciales:** cifradas, nunca vuelven al front ni a los logs, y se pueden rotar.
- **Claves de recepción y del conector:** se ven una sola vez, se guardan como hash, se revocan y tienen alcance mínimo.
- **Permiso propio** para configurar orígenes externos.
- **Lectura de APIs:** solo HTTPS, sin redirecciones, con lista de hosts permitidos y topes de tiempo, tamaño y filas.
- **Lo que llega son datos:** se valida y nada se ejecuta.
- **Multitenant:** todo va por organización.

## Origen base externa (BX), 2026-12-13

**Qué resuelve.** Las listas que ya viven en el ERP de la empresa llegan solas a un catálogo, sin pasar por un Excel. La app
las lee de su base por el túnel y las copia como un catálogo `External`, igual que hoy copia las tablas de ARCA. La decisión
está en propuesta en el [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md). Ticket: AB-351. La
[revisión independiente del 2026-12-13](../reviews/2026-12-13-codex-lecturas-definidas-bx-cq.md) se verificó contra el
código y está incorporada.

**Recorrido:**
1. El administrador abre una conexión probada en Administración › Configuración › Bases externas y, en su pestaña
   «Lecturas», agrega una:
   - elige la tabla o vista y las columnas, de los tipos que pasan sin pérdida;
   - suma filtros fijos, por ejemplo «activo = sí»;
   - marca el uso «Catálogo» y dice qué columna es el código, cuál el texto, cuál el valor y cuáles van como campos;
   - ve las primeras 20 filas antes de guardar.
2. El catálogo aparece en Catálogos, en la carpeta «Bases externas», en la próxima pasada de la lectura programada (hasta
   5 minutos): nace con la primera lectura que funciona. No se edita a mano.
3. Se actualiza una vez por día y con «Actualizar ahora». Lo que deja de venir queda inactivo; una falla deja lo que había y
   muestra el motivo.
4. Se usa como cualquier catálogo: en una pregunta, como fuente de un campo, con filtros por persona y eligiendo primero por
   un campo.

**Reglas que fija el ADR 0047:**
- **Una lectura es completa o es una falla.** Se pide una fila más que el tope; si llega, o si se pasa el tope de bytes o una
  conversión no entra, la lectura falla y no se desactiva nada. Hoy `ApplyFeed` trata toda lista como entera
  ([punto 2](../decisions/0047-lecturas-definidas-sobre-bases-externas.md#decisión)).
- **El tope de 10.000 cuenta las opciones inactivas.** Al aplicar se borran las inactivas que nunca se usaron, con el
  índice de referencias del [ADR 0044](../decisions/0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md); si
  con las usadas no entra, falla con `TooManyItems` y la copia queda igual.
- **La clave** es `extdb.` más 16 caracteres hexadecimales (22 en total), única y fija desde que se crea la lectura.
- **El ciclo de vida:** una falla, una lectura desactivada o una conexión pausada conservan la copia y muestran el motivo;
  una lectura borrada o el módulo apagado dejan el catálogo «Sin origen», calculado al leer, con la última copia.
- **«Actualizar ahora»** es `POST /api/forms/catalogs/{id}/refresh`, con `formcatalogs.manage`, 409 si otra lectura tiene
  la reserva y la reserva como ficha: una lectura que perdió su reserva no aplica.

**Piezas:**

| Pieza | Dónde | Patrón | Trabajo |
| --- | --- | --- | --- |
| `ExternalDatabaseRead` | Domain del módulo | Query Object | la lectura y sus reglas: objeto, columnas y tipos, filtros fijos, uso, tope y clave |
| `IExternalDatabaseSchemaReader` | puerto en `Modules/ExternalDatabases/Interfaces`, SqlClient en Infrastructure | Adapter | las tablas, vistas y columnas que el login puede leer |
| `IExternalDatabaseReadRunner` y `SqlServerReadCommandBuilder` | puerto en `Modules/ExternalDatabases/Interfaces`, SqlClient en Infrastructure | Builder | compilar la lectura a un `SELECT` parametrizado y correrlo completo o fallar |
| `ExternalDatabaseReadService` | Application del módulo | caso de uso | guardar con revisión y 409, ver las primeras filas, borrar |
| `ExternalDatabaseCatalogFeed` | `Modules/ExternalDatabases/Channels` | Adapter de `IStructuredCatalogFeed` | ofrecer cada lectura de uso catálogo |
| `IStructuredCatalogFeed` ampliado | `Application/Interfaces/Channels` | puerto del núcleo | `ListCatalogsAsync`, campos opcionales y el contrato de lista completa |
| `FormCatalogFeedService` y `BusinessFormCatalog.ApplyFeed` | BusinessForms | caso de uso y dominio | campos en `External`, borrar inactivas sin uso, «Sin origen», la reserva como ficha y «Actualizar ahora» |

Formularios no conoce al módulo, que entra por el puerto de listas como ARCA. El `SELECT` lo arma el servidor con
identificadores tomados de los metadatos y valores como parámetros; nadie escribe SQL.

**Para decidir** (la recomendada primero). Van a un tablero de decisiones antes de dibujar las pantallas:

- **BX1. Dónde se arma la lista.**
  - **A (recomendada): en Bases externas, pestaña «Lecturas».** Usa el puerto que ya existe y el catálogo aparece solo, como
    los de ARCA. Catálogos muestra un acceso cuando el módulo está prendido. Pierde: la persona arma la lista en otra pantalla.
  - **B: en Catálogos, con un origen «Base externa».** Todo en una pantalla, pero Formularios necesita un puerto nuevo para
    listar conexiones, tablas y columnas de otro módulo.
- **BX2. Cuándo se actualiza.**
  - **A (recomendada): una vez por día y con «Actualizar ahora».** Reusa la lectura que ya corre y deja traer un cambio en
    el momento.
  - **B: sólo a pedido.** No hay tráfico en segundo plano, pero el catálogo queda viejo si nadie toca el botón.
  - **C: cada hora.** Más fresco, a cambio de 24 lecturas por día contra la base del cliente.
- **BX3. Un texto de más de 30 caracteres.**
  - **A (recomendada): se corta con «…»,** como hace ARCA, y el texto entero puede ir como campo.
  - **B: se rechaza la lectura entera,** como hoy (`Forms.Catalog.FeedTextTooLong`). No hay opciones a medias, pero una sola
    fila larga frena toda la lista.
- **BX4. Qué pasa al borrar una lectura que ya tiene catálogo.**
  - **A (recomendada): el catálogo queda «Sin origen»** con su última copia, que se sigue usando, y se puede dar de baja a
    mano. Es la misma regla que cuando se apaga el módulo.
  - **B: no se deja borrar la lectura mientras exista su catálogo.** Nada queda huérfano, pero el módulo tendría que
    preguntarle a Formularios, con un puerto nuevo en sentido contrario.

**Etapas.** Cada una lleva su ticket, encadenado con «Blocks», y se cierra con el build, sus pruebas y la comparación con su
tablero:

| Etapa | Qué incluye | Cómo se prueba |
| --- | --- | --- |
| BX-E0 | El tablero de decisiones BX1 a BX4 y, con lo elegido, el de la pestaña «Lecturas» (amplía el [tablero BE](../../../ArquitecturaBaseFront/docs/design/bases-externas.md)) y el detalle de un `External` con «Sin origen» y «Actualizar ahora» | se elige en el tablero |
| BX-E1 | Lecturas definidas: entidad, clave y migración, metadatos y tipos, constructor con escape y lectura completa o falla, guardar con revisión, primeras filas y «No se puede usar» | unitarias del constructor (nombres con `]`, inyección, comodines, tope) y del dominio; integración con SQL Server en un contenedor, como `ExternalDatabaseSqlServerTests`: una vista, permisos negados, un objeto que cambió, 10.001 filas |
| BX-E2 | Formularios: `ListCatalogsAsync`, campos y contrato de lista completa en el puerto; `External` con campos, filtros por persona y elegir primero; borrar inactivas sin uso; «Sin origen»; la reserva como ficha; «Actualizar ahora» para todo `External` | unitarias del dominio y del servicio; integración con un origen de prueba en `TestFeatures/` (10.000, 10.001 y recambio de códigos; permiso, límite, reserva ocupada y una lectura vencida que no aplica); ARCA sigue igual |
| BX-E3 | `ExternalDatabaseCatalogFeed`: el catálogo aparece, se actualiza, desactiva lo que deja de venir y queda «Sin origen» al borrar la lectura | integración de punta a punta con SQL Server en un contenedor; prueba a mano con una base real por túnel |
| BX-E4 | La IA propone la lectura y el mapeo a partir de las columnas, como con un Excel, y la persona confirma | después de BX-E3, si hace falta |

I4: BX-E2 lee los campos en `External` (lo guardado, las ofertas, los filtros y el front) un despliegue antes de que BX-E3
los escriba, y una vez escritos no se vuelve a una imagen anterior a BX-E2.

**Fuera de alcance:** joins y SQL (si hace falta, una vista en la base del cliente), escribir en esa base, otros motores y
editar opciones de un `External` (sólo se ocultan; [pregunta abierta 3](#preguntas-abiertas)).

## Esquema de base propuesto para orígenes externos

El origen base externa no usa estas tablas: la lectura vive en el módulo y la copia es la de `External`. Quedan para la
recepción por API y la lectura de APIs (orígenes 2 y 4).

| Tabla | Qué guarda |
| --- | --- |
| `FormCatalogSources` (nueva) | Origen: tipo, configuración no secreta, secreto cifrado, frecuencia, estado, lease y fence. |
| `FormCatalogSourceTemplates` (nueva) | Plantillas de origen, como «ERP · Proveedores». |
| `FormCatalogSyncRuns` (nueva) | Una fila por sincronización: disparador, estado, contadores, hash del lote y motivo seguro. |
| `FormCatalogSyncIssues` (nueva) | Filas con errores: fila, columna y motivo, con retención limitada. |
| `FormCatalogSourceKeys` (nueva) | Claves de recepción y del conector, guardadas como hash. |

## Fases

| Fase | Qué incluye | Estado |
| --- | --- | --- |
| **1** | Carga de una vez, tipo de valor y elegir varias | [Implementado: reglas y verificación local](../features/formularios.md#verificación-local-de-catálogos-e1--2026-10-22); review cerrado y piloto único pendiente |
| **2** | Campos extra, qué viaja a WhatsApp y filtrar por persona | [Implementada: reglas vigentes](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23) |
| **3** | Búsqueda en vivo con Meta | En espera: nadie la pidió (AB-113, cerrado el 2026-12-26). Necesita el intercambio cifrado |
| **4** | El asistente arma catálogos y mapea el Excel | Implementada en las etapas 1 y 2 de la IA ([reglas](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-2-planillas-2026-11-09-a-2026-11-11)) |
| **5** | Recepción por API, conector para un ERP conocido y plantillas de origen | Por diseñar |
| **6** | Lectura de APIs | Por diseñar |
| **BX** | [Origen base externa](#origen-base-externa-bx-2026-12-13): lecturas definidas, listas con campos y catálogos desde la base del cliente | Propuesta del 2026-12-13, [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md), revisada; faltan las decisiones BX1 a BX4 en el tablero |

## Dos bases reales del mismo ERP (2026-11-19)

Responde la primera pregunta abierta. Se midieron dos bases del mismo ERP, en SQL Server 2022 y 2012, sólo con consultas
de lectura y sin datos de personas. Las listas van de decenas a miles de filas; sus tamaños no se guardan en el repo porque
son datos de esas empresas. Los procesos que se relevaron con ellas están en
[procesos cargados a mano](2026-11-19-procesos-cargados-a-mano.md).

Lo que deja para el diseño:

- **Una lista que el ERP renueva por período reemplaza a la anterior:** el catálogo lleva sólo la vigente, y se reimporta, o
  se sincroniza, al cambiar de período.
- **Muchas filas se llaman igual dentro de su grupo:** el texto que ve la persona lleva el grupo, y una lista de más de 200 se
  elige primero por ese campo.
- **Los nombres largos se cortan a 30 caracteres** en WhatsApp, con el nombre completo en el detalle.
- **Algunos nombres no están en el ERP** (códigos sin su maestro): esas listas se cargan a mano.
- **Los catálogos `External` necesitan campos** para servir de origen a listas agrupadas, como ítems por grupo o clientes por
  vendedor. Sin campos, el conector tendría que escribir en catálogos Manual por la importación.
- **La búsqueda en vivo** sigue siendo la salida para una lista grande sin un filtro natural, como todos los clientes activos de
  un vendedor.
- **El ERP convive con aplicaciones que le escriben, aunque no tenga API:** tiene tablas de sincronización y recibe órdenes de
  otra aplicación.

## Preguntas abiertas

1. **El ERP:** ¿qué motor y versión de base usa (SQL Server)? ¿Qué listas hacen falta primero (proveedores, artículos, sucursales, clientes) y cuántas filas tiene cada una? Respondida el 2026-11-19 en [dos bases reales](#dos-bases-reales-del-mismo-erp-2026-11-19).
2. **La primera instalación:** ¿servidor del cliente o Azure? Respondida: Azure, una instalación por empresa, y la base del ERP por el [túnel](#conectividad-resuelta-con-un-túnel-2026-12-07).
3. **Opciones que vienen de afuera:** ¿se pueden ocultar o renombrar localmente? Recomendado: solo ocultar.
4. **Formularios:** al elegir una opción, ¿se completan otras preguntas con sus campos extra?

## Relación con otros planes

- El [ADR 0019](../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md) sigue vigente para «Consulta» sobre nuestra base. La base del cliente se conecta con el [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) y se lee con el [0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md), en propuesta.
- Las [consultas a la base de la empresa](2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13) usan la misma lectura definida en el asistente de Inicio.
- El [intercambio cifrado con Meta](formularios/README.md#otros-pendientes) sube de prioridad por los catálogos grandes.
- Los [casos del asistente](2026-10-21-casos-del-asistente.md) comparten la idea de que la IA propone y el sistema ejecuta. MCP encaja en su etapa de agentes.
- [Procesos cargados a mano](2026-11-19-procesos-cargados-a-mano.md) usa estos catálogos y las integraciones de C15.
- En el multitenant, todo va por organización.

[0018]: ../decisions/0018-robustez-proporcional-al-efecto.md
