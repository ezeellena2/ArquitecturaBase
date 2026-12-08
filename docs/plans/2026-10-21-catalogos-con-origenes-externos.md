# Catálogos: hoja de ruta

**Estado al 2026-11-18:** implementación parcial. Están programadas las fases 1, 2 y 4: [E1 y E2](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23) y el asistente que arma catálogos e importa la planilla ([etapa 1](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04) y [etapa 2](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-2-planillas-2026-11-09-a-2026-11-11) de la IA). También existe la copia local de un origen, por ahora sólo para las listas que trae un módulo ([`External`](../features/formularios.md#catálogos-que-mantiene-un-módulo--external-2026-11-11), 2026-11-11). Las fases 3, 5 y 6 siguen como propuesta: no se programan hasta que el usuario las defina. La prueba física de E1 y E2 sigue en el [piloto único real](verificacion-y-produccion.md#formularios-piloto-único-con-meta-después-de-e2). El 2026-11-19 se sumó lo que mostraron [dos bases reales del mismo ERP](#dos-bases-reales-del-mismo-erp-2026-11-19), y el 2026-12-08 [borrar un catálogo que nunca se usó](#borrar-un-catálogo-que-nunca-se-usó-bc1-a-2026-12-08).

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
- **Búsqueda en vivo:** la persona escribe y WhatsApp consulta nuestras opciones. Necesita el [intercambio cifrado con Meta](formularios/README.md#después-de-la-etapa-5), que está pendiente. **Con listas reales de miles de filas, sube de prioridad.**

## Los orígenes

| Origen | Cómo funciona | Riesgo |
| --- | --- | --- |
| **1. Excel o CSV** | Implementado en [E1-A](../features/formularios.md#carga-de-catálogos-desde-una-planilla--e1-a-2026-10-22). | Ninguno: no tocamos su sistema. |
| **2. Recepción por API** | El sistema del cliente nos manda la lista con una clave que solo sirve para ese catálogo. | Bajo: no guardamos credenciales ajenas. |
| **3. Conector en su red** | Un programa chico, junto a su base, lee la consulta configurada y nos manda la lista por el origen 2. **Solo hace conexiones de salida:** no hace falta VPN ni abrir puertos. | Medio: hay que distribuirlo y mantenerlo. |
| **4. Lectura de su API** | Configuramos dirección, autenticación, paginación y mapeo, y el sistema la lee cada cierto tiempo. | Medio: guardamos una credencial suya. |
| **5. Conexión directa a su base** | Solo si la app corre en su misma red. Consulta de solo lectura validada. | Alto. Necesita un ADR que amplíe el 0019. |

**Plantillas de origen.** Para un sistema conocido se guarda la consulta de proveedores y su mapeo, lista para reusar en otra instalación con el mismo sistema. Son datos que se cargan, no código.

## Conectividad: el servidor del cliente o Azure

**Instalar en el servidor del cliente (IIS)** sirve para salir rápido, pero tiene dos condiciones sin resolver:
- **WhatsApp necesita llegar al sistema desde internet.** Meta llama a una dirección pública con HTTPS (el webhook). Un servidor al que solo se entra por VPN no recibe esos avisos sin exponer esa dirección o sin un túnel.
- **Todo lo demás tiene que correr ahí:** PostgreSQL, Redis, el almacenamiento de archivos y la salida a OpenAI. La [guía de despliegue](../guides/despliegue.md) es para Azure; no hay guía para IIS.

**Azure con el conector** escala a cualquier cliente:
- la app recibe a WhatsApp sin problemas;
- el conector, desde la red del cliente, lee su base y manda los datos hacia afuera por HTTPS;
- no hace falta VPN, túnel ni abrir puertos del lado del cliente.

**Si un cliente no acepta el conector:** una VPN de sitio a sitio con Azure (cara y con trabajo de red de los dos lados) o un relay de Azure.

**Las notas no coinciden (2026-11-18):** el [índice de planes](README.md) registra el 2026-10-22, en «Conexión a bases de datos de clientes», que se descartaron un conector propio y Azure Data Factory por complejos, y propone una VPN de sitio a sitio con un usuario de sólo lectura y un catálogo «Desde una base externa». Esta hoja recomienda el conector y deja la VPN como alternativa. La elección sigue pendiente del usuario.

**MCP** sirve para que un asistente consulte datos en vivo, como el stock o el saldo; encaja en la etapa de agentes del [plan del asistente](2026-10-21-casos-del-asistente.md). Para sincronizar catálogos no conviene: hace falta una carga controlada, validada y repetible, y eso lo da el conector.

## Sincronización y seguridad (orígenes externos)

- **Sincronización:** leer → validar → diferencias → aplicar → reporte, con las mismas protecciones que la importación de Excel.
- **Robustez:** cada lectura externa es una operación durable con lease, fence y reintentos con espera creciente ([ADR 0018][0018]). El estado se ve: «Actualizado hace 2 h · 1.240 opciones» o «Falló la última actualización: …».
- **Credenciales:** cifradas, nunca vuelven al front ni a los logs, y se pueden rotar.
- **Claves de recepción y del conector:** se ven una sola vez, se guardan como hash, se revocan y tienen alcance mínimo.
- **Permiso propio** para configurar orígenes externos.
- **Lectura de APIs:** solo HTTPS, sin redirecciones, con lista de hosts permitidos y topes de tiempo, tamaño y filas.
- **Lo que llega son datos:** se valida y nada se ejecuta.
- **Multitenant:** todo va por organización.

## Esquema de base propuesto para orígenes externos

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
| **3** | Búsqueda en vivo con Meta | Por diseñar (intercambio cifrado) |
| **4** | El asistente arma catálogos y mapea el Excel | Implementada en las etapas 1 y 2 de la IA ([reglas](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-2-planillas-2026-11-09-a-2026-11-11)) |
| **5** | Recepción por API, conector para un ERP conocido y plantillas de origen | Por diseñar |
| **6** | Lectura de APIs; conexión directa solo si hace falta | Por diseñar |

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

## Borrar un catálogo que nunca se usó (BC1-A, 2026-12-08)

**Estado:** decidido y sin programar; lo programa Antigravity con el pedido de [AB-302](https://ezequielellena0003.atlassian.net/browse/AB-302). Hoy un catálogo sólo se da
de baja. El titular lo pidió al tener que dar de baja, en una instalación, un catálogo que «Agregar» de la biblioteca había
creado y que nadie usó: «tenemos que revisar realmente que no haya sido utilizado en ningún lado y si no fue utilizado poder
borrarlo tranquilamente».

### Lo que definió el titular

No se vuelve a preguntar.

- **Se borra sólo lo que nunca se usó en ningún lado.** El servidor lo comprueba entero; la columna «Lo usan»
  (`UsageCount`, borradores vigentes) no alcanza para decidirlo.
- **Dos entradas, la misma regla:** «Borrar» en el menú ⋮ del catálogo, debajo de «Dar de baja» y separado por una línea,
  y el tacho en las acciones de cada fila de la lista, después de carpetas. Con uso, los dos quedan apagados con el motivo.
- **Es definitivo:** se van el catálogo, sus opciones, sus campos y su lugar en las carpetas. La confirmación lo dice.
- **Tablero:** BC1-A en el [Sistema visual](https://claude.ai/artifact/HPbmDPLnr8JZ9TxevtTqJJ#artboard-FWA-BC1-Borrar),
  página «Formularios por WhatsApp», con seis pantallas: el menú, la confirmación, lo apagado, el 409 en el diálogo, y la
  lista con el tacho libre y apagado.

### Qué cuenta como uso

Todo lo que lo nombra o nombró, también lo dado de baja, eliminado, anterior o de una cuenta borrada. Es más estricto que
[eliminar una opción](../features/formularios.md#eliminar-una-opción--2026-10-29), que deja pasar formularios
eliminados y versiones viejas: acá se borra la fuente entera y una referencia vieja quedaría sin nada que mostrar.

1. Una pregunta de un borrador o de cualquier versión (`source.catalog`), de cualquier formulario, eliminado o no.
2. Una respuesta que guardó una de sus opciones o sus campos (`BusinessFormRecordCatalogField`, `BusinessFormRecordReference`
   y los valores JSON).
3. Una revisión de reglas o de sugerencias que nombra una de sus opciones, también las que ya no están activas.
4. Un campo de otro catálogo que lo tiene de fuente, activo o no, y un valor guardado que apunta a una de sus opciones.
5. Un dato de las personas (`BusinessFormPersonAttribute`) que sale de él y un valor guardado de ese dato.
6. Un filtro fijo o por persona y el `groupBy` de una pregunta que lo nombran.
7. Una sesión de envío o una captura por WhatsApp o la app que preparó sus opciones (toda sesión, recibo de captura
   `BusinessFormCaptureReceipt` o documento recibido `FormReceivedDocument` apunta a una `BusinessFormVersion` inmutable
   que ya lo sella en `SchemaJson`).
8. **Sumado en el relevamiento (BC1-A):**
   - En cualquier formulario o versión (`FormDefinitions` y `BusinessFormVersions`, eliminados o no): la opción inicial
     de una pregunta atada (`source.default`), la presentación propia (`source.presentation`), las condiciones entre
     preguntas (`showWhen.values`), los cruces de «Lectura de documentos» (`DocumentReadingJson`, `lookups[*].field` con
     la identidad de un campo del catálogo, incluso con la lectura apagada) y la evidencia de una propuesta del asistente
     (`FormDefinitions.ProposalEvidenceJson`, `originalProposal.questions[*].catalog.id`).
   - En revisiones de reglas (`BusinessFormRuleSets`, activas o no): también el esquema sellado en `QuestionSchemaJson`
     aunque ninguna condición de `RulesJson` nombre una opción en particular.
   - En respuestas: `BusinessFormRecordValues` (`ChoiceId` o `TextValue`), los campos extra sellados en referencias de
     otro catálogo (`BusinessFormRecordReferences.FieldValuesJson`) y los valores propuestos en el origen de captura
     (`BusinessFormRecords.CaptureOriginJson`).
   - No frenan el borrado: las propuestas del asistente aún no convertidas en formulario ni la biblioteca (revalidan si
     el catálogo existe o lo vuelven a crear por su `Key`), y las carpetas (`BusinessFormFolderMemberships`), que se
     limpian en la misma transacción.

Sólo se borran los catálogos `Manual` y `Filters`. Un `External` lo vuelve a crear su origen; una propuesta del asistente se
descarta con lo de siempre.

### Tareas

- **BC1 · El back (hecho, 2026-12-08).** Un lector `ListUsesAsync` (según [ADR 0008](../decisions/0008-nombres-de-repositorios-y-lectores.md)),
  hermano de `ListItemUsesAsync`, devuelve los usos por tipo (`forms`, `records`, `rules`, `suggestions`, `catalogs` y
  `people`) con el primero que nombrar; el detalle y el listado suman `deletion` (si se puede borrar y, si no, el motivo
  con el formulario y las cantidades, filtrando nombres según permisos) y `DELETE api/forms/catalogs/{id}` con
  `expectedRevision`, permiso `formcatalogs.manage`, locks en orden de captura (`forms:definitions` →
  `forms:catalog:{id}` → `forms:folders`), la misma revisión de usos adentro y 409 `Forms.Catalog.InUse` con `uses` si
  algo apareció. Error nuevo en `FormCatalogErrors` con su texto en `Errors.resx` y `.en.resx`, ruta en
  `ExplicitRouteInventoryTests`, OpenAPI y ocho capturas HTTP exportadas a `catalogs-http/deletion`.
- **BC2 · El front (hecho, 2026-12-08).** «Borrar» en `⋮` de `CatalogActionsMenu` y el tacho en `RowActions` de la lista, los dos
  apagados con `disabledReason` cuando tienen usos; `CatalogDeletionDialog` con el nombre, la cantidad de opciones (o los
  filtros) y «No se puede deshacer»; el 409 `Forms.Catalog.InUse` en rojo dentro del diálogo abierto apagando «Borrar
  catálogo»; después de borrar, la lista con el aviso «Borramos el catálogo «X».», limpieza de caché e invalidación de
  carpetas. Escenas de los seis paneles en `catalogDeletion.spec.ts`.
- **BC3 · Cierre (regla escrita; pendiente verificación y retiro del plan).** La regla en [formularios](../features/formularios.md), la decisión en las premisas si corresponde, la
  prueba a mano en dev y este plan retirado.

## Preguntas abiertas

1. **El ERP:** ¿qué motor y versión de base usa (SQL Server)? ¿Qué listas hacen falta primero (proveedores, artículos, sucursales, clientes) y cuántas filas tiene cada una? Respondida el 2026-11-19 en [dos bases reales](#dos-bases-reales-del-mismo-erp-2026-11-19).
2. **La primera instalación:** ¿servidor del cliente o Azure? Si es su servidor, ¿cómo llega WhatsApp y quién mantiene PostgreSQL y Redis?
3. **Opciones que vienen de afuera:** ¿se pueden ocultar o renombrar localmente? Recomendado: solo ocultar.
4. **Formularios:** al elegir una opción, ¿se completan otras preguntas con sus campos extra?

## Relación con otros planes

- El [ADR 0019](../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md) sigue vigente para «Consulta» sobre nuestra base. Conectarse a la base del cliente necesita su propio ADR.
- El [intercambio cifrado con Meta](formularios/README.md#después-de-la-etapa-5) sube de prioridad por los catálogos grandes.
- Los [casos del asistente](2026-10-21-casos-del-asistente.md) comparten la idea de que la IA propone y el sistema ejecuta. MCP encaja en su etapa de agentes.
- [Procesos cargados a mano](2026-11-19-procesos-cargados-a-mano.md) usa estos catálogos y las integraciones de C15.
- En el multitenant, todo va por organización.

[0018]: ../decisions/0018-robustez-proporcional-al-efecto.md
