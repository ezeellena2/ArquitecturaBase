# Soporte: los pedidos al soporte de la app

Regla de las siete fases, programadas en el back y en el front:
- «El pedido» (AB-124 y AB-125);
- [«Ver la respuesta»](#ver-la-respuesta-fase-2) (AB-173 y AB-174);
- [«Video y borrar pedidos»](#video-y-borrar-pedidos-fase-3) (AB-226 y AB-227);
- [«Pedidos parecidos»](#pedidos-parecidos-fase-4) (AB-189 y AB-205);
- [«Clasificación con IA»](#la-clasificación-con-ia-fase-5) (AB-187 y AB-188);
- [«Reportar el problema» y el cierre](#reportar-el-problema-y-el-cierre-fase-6) (AB-211 y AB-212);
- [«Pedidos por WhatsApp»](#pedidos-por-whatsapp-fase-7) (AB-236 y AB-238).

Se probaron en dev contra el Jira real (`SOP`): las dos primeras el 2026-12-01 y el 2026-12-02, y las demás el
2026-12-06, en el Chrome del titular y con su WhatsApp. Esa prueba trajo dos arreglos:
- la clasificación lee las opciones de la pantalla de alta, porque el token no puede buscar prioridades (AB-263);
- «Reportar el problema» cierra el diálogo del menú en el que pasó el error (AB-264).

La calificación real del arnés se corrió el 2026-12-06. La clasificación (fase 5) pasó los 10 casos. WhatsApp (fase 7)
perdía el pedido al soporte ante un pedido mixto (un formulario y un pedido al soporte). Con la descripción nueva del
agente ([abajo](#el-puerto-neutral-y-la-capacidad), AB-268) pasó los 14, y el set del agente repitió sus 32. Lo que quedó
sin ver en dev («A mí también me pasa», un pedido «Sistema» y «Grabar la pantalla» a mano) está en
[verificación y producción](../plans/verificacion-y-produccion.md#soporte-lo-que-quedó-sin-ver-en-dev--2026-12-06).

Una persona de la empresa le cuenta un problema o le pide una mejora al soporte de quien
provee la app, desde la sección «Soporte» o por el WhatsApp de la empresa. Cada pedido se guarda en la base de la instalación y termina siendo un ticket
en el Jira del proveedor, con la etiqueta de la instalación; lo que el soporte le contesta vuelve a la app cuando la
persona entra a «Soporte», y ella le responde desde ahí. Las decisiones están en el
[ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md), con las del titular, JT8 a JT74
([tabla](../decisions/0036-soporte-como-modulo-opcional.md#las-decisiones-del-titular)); las pantallas, en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md), y la retirada, en
[quitar Soporte](../guides/quitar-soporte.md).

## Módulo

- **Módulo opcional `Helpdesk`** en `Modules/Helpdesk` de Domain, Application, Infrastructure y Api, y de sus tests, con
  un `Helpdesk<Capa>Registration` por capa que compone `Program.cs` en su bloque, como ARCA
  ([módulos opcionales](../architecture/backend.md#módulos-opcionales)). Ni el núcleo ni los otros módulos lo nombran.
- **No se llama `Support`** porque los tests ya usan ese nombre para sus ayudantes (`tests/*/Support`). La sección que ve
  la persona sí se llama «Soporte».
- **Sus migraciones** van en la cadena única; sus errores, con el prefijo `Helpdesk.` en `Errors.resx` y
  `Errors.en.resx`.
- **El cliente de Jira** (la API REST v3 de Jira Cloud) vive en su Infrastructure, sin loggers ni reintentos automáticos
  de HTTP, como el de ARCA. El motor de formularios no usa Soporte y no hay un módulo `Integrations`; desde la fase 7 el
  núcleo define el puerto neutral `ISupportRequestChannel` (con `UnavailableSupportRequestChannel` apagado) para que un
  canal consulte si una cuenta puede pedir ayuda y cree el pedido sin nombrar a Soporte, y el módulo aporta la capacidad
  de propuesta `helpdesk.propose-request@1` por `IAssistantCapabilitySource`. Desde la fase 5 pide la clasificación del
  ticket por el puerto neutral `IAssistantOperations` y aporta `helpdesk.classify@1`
  ([abajo](#la-clasificación-con-ia-fase-5)): la IA tampoco lo nombra.
- **La sincronización de Jira y la clasificación** corren desde un servicio sin límite propio (`HelpdeskSyncService` y
  `HelpdeskClassificationService`) que llama en orden a los límites de su `*Steps` (`HelpdeskSyncSteps` y
  `HelpdeskClassificationSteps`, uno por método), con Jira o la IA entre medio. Son coordinadores de pasos
  ([una sola forma de guardar](../architecture/backend.md#una-sola-forma-de-guardar), ADR 0001, enmienda del 2026-12-06,
  AB-266), declarados en `HelpdeskArchitectureContribution`.

## Permisos

Los suma `HelpdeskPermissions` con `IPermissionCatalogSource`, y están en el catálogo mientras el módulo esté instalado,
con la conexión prendida o no:

| Permiso | Texto | Qué deja |
| --- | --- | --- |
| `helpdesk.request` | «Pedir ayuda al soporte» | Enviar pedidos, buscar pedidos abiertos parecidos, subir un video para un pedido, ver y abrir los propios, los que se siguen y los abiertos de la empresa, sumarse a un pedido abierto, responder los propios y los que se siguen, contestar «¿Se arregló?» en los propios, borrar los propios cerrados, consultar al soporte y leer los topes |
| `helpdesk.readall` | «Ver los pedidos de la empresa» | Además, la lista «De todos», con quién pidió cada uno y los pedidos «Sistema» (fase 6), y abrir los pedidos ajenos cerrados o todavía sin ticket que no se siguen, sin responderlos ni borrar lo nuevo. Incluye `helpdesk.request` (`Includes`, [administración](administracion.md)) |
| `helpdesk.delete` | «Borrar pedidos de la empresa» | Además, borrar pedidos cerrados ajenos. Incluye `helpdesk.readall` (`Includes`) |

`GET` y `PUT api/helpdesk/settings` piden `settings.manage`; el resto de las rutas pide `helpdesk.request`. La lista con
`scope=all` sin `helpdesk.readall` responde 403; un pedido ajeno cerrado o todavía sin ticket que no se sigue responde 404 sin
`helpdesk.readall` (y borrarlo sin `helpdesk.delete`, 404). Sin `helpdesk.request`, «Soporte» no aparece en el menú.

## La conexión, por despliegue

La conexión con Jira no tiene pantalla de configuración ni nada en la base: el cliente no la ve ni la cambia (las reglas
ajustables de video, retención y confirmación van aparte en [Configuración › Soporte](#configuración--soporte)). La cargan las variables
`HELPDESK_JIRA_*` de `provision-azure.sh` ([despliegue](../guides/despliegue.md)), con el token como secreto.

| Clave | Qué lleva |
| --- | --- |
| `Helpdesk:Jira:BaseUrl` | La dirección de la API de Jira Cloud: con la cuenta de servicio del soporte, la del gateway de Atlassian (`https://api.atlassian.com/ex/jira/<cloudId>`); con una cuenta común, la del sitio (`https://<sitio>.atlassian.net`). **Prende el módulo** |
| `Helpdesk:Jira:ProjectKey` | La clave del proyecto de soporte (`SOP`) |
| `Helpdesk:Jira:ProblemIssueTypeId` | El id del tipo «Error», donde va un problema |
| `Helpdesk:Jira:ImprovementIssueTypeId` | El id del tipo «Tarea», donde va una mejora |
| `Helpdesk:Jira:AccountEmail` | El correo de la cuenta del soporte |
| `Helpdesk:Jira:ApiToken` | El token de esa cuenta: secreto |
| `Helpdesk:CustomerLabel` | La etiqueta de la instalación: `cliente-<nombre corto>`, con el nombre corto del despliegue (de 2 a 12 minúsculas y dígitos, empezando con una letra) |

- **Prendido:** con la dirección, un validador de las opciones exige el resto y la forma de la etiqueta al arrancar.
  **A medias, la Api no arranca**, y `provision-azure.sh` frena antes de tocar la Container App.
- **Apagado** (sin la dirección): la convención de rutas del módulo las saca del registro, como las de WhatsApp, y
  responden 404; `installedFeatures` (`IClientCapabilitySource`) no trae `helpdesk`, y el front no muestra la sección.
  Nadie llama a Jira. Los pedidos que se guardaron antes quedan en la base y se envían si se vuelve a prender.
- **Una cuenta de Jira por instalación** (AB-370), que no alcanza los pedidos de otra, propia del soporte y nunca la de una
  persona, con permisos sólo para ver, crear, comentar y adjuntar en el proyecto de soporte y, desde la fase 6,
  transicionar incidencias ([reabrir](#reabrir-en-jira-sin-repetir)). Es una cuenta de servicio de Atlassian
  (la de dev, `PedidosDeSoporte`, desde el 2026-12-01): no ocupa un asiento ni entra a la pantalla, y su token, con sólo
  `read:jira-work` y `write:jira-work`, vence al año. Esos permisos se los da el esquema propio de `SOP`
  («Soporte (SOP)»), y los demás espacios del sitio son privados, así no los ve
  ([las variables](../guides/despliegue.md#soporte-las-variables-de-jira)). El token no sale del servidor: ni en logs,
  ni en respuestas, ni en el ticket.

Los ajustes de Soporte se comparten entre hosts en Redis durante cinco minutos. Las lecturas dentro de una transacción
y el respaldo cuando Redis no responde consultan PostgreSQL. Al confirmar cambios se invalida la instantánea con un plazo
independiente del pedido. Si el descarte falla, se conserva la escritura y la entrada anterior vence con su TTL.

## El pedido

`HelpdeskRequest` se guarda en la base de la instalación con `ExecuteInTransactionAsync`, en un solo límite, en la
tabla `HelpdeskRequests`, y sus capturas en `HelpdeskRequestAttachments` (el archivo y su orden). Los topes del título,
la descripción y las capturas son constantes de la entidad.

| Dato | De dónde sale | Regla |
| --- | --- | --- |
| Tipo | La persona | «Problema» (`problem`) o «Mejora» (`improvement`); no «Pedido», que se confundía con la sección (JT15). En Jira, un problema va como «Error» y una mejora como «Tarea» |
| Título | La persona | Obligatorio, hasta 120 caracteres, en una sola línea y sin caracteres que Postgres no guarda (el nulo, medio emoji). Es el resumen del ticket, y Jira no acepta saltos de línea ahí |
| Descripción | La persona | Obligatoria, hasta 4.000 caracteres, sin caracteres que Postgres no guarda. Puede tener varias líneas |
| Capturas | La persona | Hasta 5 de 5 MiB cada una, PNG o JPG detectados por los bytes, no por el nombre ni el tipo declarado. La misma no va dos veces |
| Video | La persona | Hasta 1 por pedido (fase 3), MP4, MOV o WebM detectado por sus primeros bytes, subido directo al Storage con un permiso de un solo uso y hasta el tope de «Configuración › Soporte» (100 MiB por omisión) |
| Pantalla | El front | En pedidos de la app (`Origin = App`), la anterior a Soporte: su nombre y su dirección, sin lo que sigue al `?` ni al `#`, validada por su forma. En pedidos creados desde un canal (`Origin = WhatsApp`, fase 7) va vacía y el encabezado del ticket dice «Pidió por WhatsApp» |
| Origen e idempotencia | El servidor | `Origin` (`App` por omisión o `WhatsApp`) y `ProposalId` opcional (único cuando no es nulo, para que una propuesta del asistente cree un solo pedido) |
| Último error | El front | El `traceId` del último error que vio la persona, si hubo uno, con la forma que le da `ProblemDetailsMapper` |
| Nombre y correo | El servidor | Los de la cuenta de quien pide, copiados en la fila al crear: es lo que vio el diálogo y lo que llega a Jira |
| Versión | El servidor | El commit que Source Link suma después del `+` de la versión informativa de la Api; la lee el módulo |
| Quién pidió y cuándo | El servidor | El id de la cuenta y la fecha del `TimeProvider` (`CreatedAtUtc`) |

- **Los largos** son constantes de la entidad: la pantalla 120 y su dirección 512, el último error 64 y la versión 64; el
  nombre y el correo, los de la cuenta. Lo que manda el front fuera de su largo, o con caracteres que Postgres no guarda,
  es un error de validación (400), no un 500 de la base. Lo que pone el servidor fuera de su largo es un bug y lanza.
- **Nunca viajan** teléfonos, códigos, tokens ni enlaces de ingreso: el pedido no tiene dónde llevarlos y los logs del
  módulo no escriben el título, la descripción, el nombre ni el correo. El contrato de entrada sobrescribe `ToString()`.
- **Las capturas** suben antes de la transacción con `IPrivateFileStore` y quedan como `StoredFile` confirmados en el
  mismo límite que el pedido, como las fotos de la carga de un formulario. Se conservan con el pedido. **Sin
  almacenamiento privado, el tope de capturas es 0** y una captura se rechaza como dato inválido.
- **El alta** es `multipart/form-data`, con un `[RequestSizeLimit]` que alcanza para las cinco capturas y el texto. No
  lleva un id del cliente: ante un 5xx, la pantalla dice que no se sabe si se guardó y vuelve a leer la lista. Un pedido
  repetido es un ticket de más, que el soporte cierra.

### Los topes

- **`GET api/helpdesk/limits`** le da a «Nuevo pedido» lo que necesita antes de enviar: cuántas capturas y de qué tamaño
  (0 sin almacenamiento privado), los tipos admitidos, los largos del título y la descripción, la versión y, desde la
  fase 3, los topes del video leídos de «Configuración › Soporte» y sus tipos
  (`maxCaptures`, `maxCaptureBytes`, `acceptedTypes`, `maxTitleLength`, `maxDescriptionLength`, `version`,
  `maxVideoBytes`, `maxRecordingSeconds` y `videoTypes`). Sin almacenamiento privado no hay video y esos tres campos no
  salen, con el mismo criterio que `classifies`: lo nuevo va sólo cuando dice algo, y una pestaña anterior lo tolera. Desde la fase 5 suma `classifies: true` cuando la instalación
  clasifica los pedidos, es decir, cuando su IA está disponible (`IAssistantOperations`, leído en cada pedido); si no, el
  campo no va (JT53). Lo responde `HelpdeskLimitsService`, aparte del alta.
- **El validador del alta** (`CreateHelpdeskRequestRequestValidator`) revisa antes de subir nada lo obligatorio y los
  largos, que el título, la descripción y la pantalla no traigan caracteres que Postgres no guarda (`StorableText`), que
  el título no traiga caracteres de control (un salto de línea, una tabulación), que la pantalla sea una ruta de la app (empieza con una sola `/`, sin `?`, `#`, espacios ni caracteres de control), que el último
  error tenga la forma W3C del `traceId` (`00-<32 hex>-<16 hex>-<2 hex>`), la forma de `videoKey` cuando viene y las capturas: cuántas, su tamaño, su tipo por
  los bytes y que no se repita la misma. Sin almacenamiento privado, una captura o un video los rechaza el servicio, que es quien
  sabe si la instalación puede guardarlos. Cada error va en su campo (`files` para las capturas, `videoKey` para el video), con 400.
- **El tope por persona** es de 10 pedidos por hora en `Helpdesk:RequestsPerHour` de `appsettings.json`: en HTTP, la
  política de rate limit por actor sobre el alta (`helpdesk-create`, con `HelpdeskRateLimitOptions`, como ARCA), que
  cuenta también las altas rechazadas y responde 429 con `Retry-After` y `retryAfter` (la pantalla apaga «Enviar» con la
  espera), más otra igual sobre el permiso de subida de video (`helpdesk-video-upload`, `Helpdesk:VideoUploadsPerHour`,
  10 por hora); y desde un canal (fase 7), el conteo en la base (`ListRecentCreationTimesAsync`, las altas de la última hora, bajo el
  lock `helpdesk:requester:<id>`), que suma los pedidos de la app y los de WhatsApp de esa misma cuenta.

## El envío a Jira

El ticket se crea fuera de la transacción del alta y sin duplicarse
([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)). La fila del pedido es su cola; no se usa
`QueuedDeliveries`, que vence al día y no reintenta lo reservado.

1. **El aviso durable.** El alta guarda el pedido y el aviso `HelpdeskDispatchesPending` en su único límite con el outbox
   de RabbitMQ ([ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md), MW5). Al confirmar
   responde 202 con el pedido «Enviando» (`ToAcceptedResult`, sin `Location`). La cola `helpdesk-dispatches` toma los
   pedidos y las respuestas vencidos con `HelpdeskDispatchProcessor`, retoma lo pendiente al arrancar y, cuando un pedido espera a
   la IA (fase 5), despierta apenas cierra la operación por `IAssistantOperationCompletionSignal` (`helpdesk-classification`) o en
   su vencimiento programado de un minuto, sin sondeo cada 3 segundos. En cada vuelta intenta una vez cada pedido vencido, hasta
   que no quede uno nuevo (el que Jira rechazó por la clasificación, dos: el segundo, sin ella), y un pedido que falla no frena a
   los demás. Existe sólo con la conexión prendida.
2. **La reserva, el efecto y la confirmación**, cada uno en un scope nuevo, como los workers de ARCA y Formularios. La
   reserva pone dueño y vencimiento en la fila; el HTTP corre sin transacción; la confirmación guarda el resultado sólo si
   la reserva sigue siendo suya. Dos hosts nunca envían el mismo pedido a la vez. Una reserva vencida es un intento que
   quedó a medias: el host pudo crear el ticket y caerse antes de guardar la clave. Por eso la reserva siguiente no la
   toma: sin clave la registra como un alta incierta y con clave, como un fallo; cuenta el intento, programa la próxima
   vuelta y la suelta. Pasada la espera, se toma y, si quedó incierta, se busca antes de crear. Un pedido que tira el
   host en cada intento llega así a «No se pudo enviar». Como la reserva cambia el pedido aunque no lo tome, ese paso
   guarda con `CommitPolicy.OnAnyResult`. Lo hace `HelpdeskDispatchService`: la reserva toma la fila con
   `FOR NO KEY UPDATE SKIP LOCKED` (sin lock nombrado ni columnas nuevas) y pone un dueño nuevo en cada reserva, nunca el
   id del host, así el resultado tardío de una reserva anterior del mismo host no cuenta. Vence a los 30 minutos (desde
   la fase 3; antes 10), más que el peor caso del efecto con las capturas y la espera propia de 10 minutos del video. La clave del ticket se guarda en su propio límite apenas existe, aunque
   la reserva haya vencido, porque el ticket ya está; el resultado final (recibido, incierto o fallido) sólo con la
   reserva propia. Con la conexión apagada no reserva nada. Desde la fase 5, entre la reserva y el efecto corre la
   clasificación con IA, en su propio scope ([abajo](#la-clasificación-con-ia-fase-5)): el pedido que todavía la espera no
   llega al efecto, y la confirmación lo suelta sin contar un intento.
3. **El ticket** lleva, en el proyecto y el tipo de la configuración, el título como resumen y las etiquetas
   `cliente-<nombre corto>` y `pedido-<id>` (el id del pedido). Arriba de la descripción va quién lo pidió (nombre y
   correo), la pantalla, la versión, el último error y, desde la fase 5, la línea «Clasificación»; lo que eligió la IA
   va en los campos «Componentes» y «Prioridad». Su clave (`SOP-132`) y su número entero se guardan apenas existe. No
   lleva épica: las asigna el soporte al ordenar el tablero, y no hay una por empresa (JT10).
4. **La respuesta perdida.** 408, 429, 5xx, timeout y las fallas de red dejan el alta incierta; el resto de los 4xx son
   un rechazo, que es cierto: no hay ticket. Un 400 cuyos `errors` nombran sólo los campos de la clasificación que
   llevaba es `ClassificationRejected` (fase 5): no cuenta un intento y el alta se repite enseguida sin ellos. Después
   de un alta incierta, el intento siguiente espera 1 minuto, porque la búsqueda de Jira tarda en ver lo recién creado,
   y busca `labels = "pedido-<id>"` antes de crear otro. Si lo encuentra, guarda su clave.
5. **Las capturas y el video** suben después, como adjuntos del ticket: primero cada captura con un nombre estable que
   sale de su orden y su archivo (`captura-<orden desde 1>-<id del StoredFile>.png` o `.jpg`), y después el video
   (`video-<id del StoredFile>.mp4`, `.mov` o `.webm`), leídos con `IPrivateFileStore` sin cargarse enteros en memoria y
   con una espera de 10 minutos para el video. Un reintento lee los adjuntos del ticket y sube sólo los que faltan: no se
   repiten (tampoco si Jira respondió 413 o 504 pero guardó el archivo). Una falla al listar o subir es un fallo, que no
   pierde la clave.
6. **Los reintentos.** Lo que falla, incierto o rechazado, se reintenta con una espera creciente de 1 minuto hasta 1 hora.
   Después del 5.º intento fallido el pedido se ve «No se pudo enviar», y se sigue intentando: cuando se arregla la
   conexión, se reenvía solo. Un intento incierto cuenta como fallido y espera, por lo menos, la búsqueda; un fallo posterior
   no borra lo incierto, que sólo se limpia al guardar la clave del ticket.

Las llamadas a Jira son `POST /rest/api/3/issue`, `POST /rest/api/3/search/jql`,
`GET /rest/api/3/issue/{key}?fields=attachment` y `POST /rest/api/3/issue/{key}/attachments`, con el correo y el token
de la cuenta. Para las opciones de la clasificación (fase 5) lee la metadata del alta del tipo de incidencia del pedido,
`GET /rest/api/3/issue/createmeta/{key}/issuetypes/{id}` (el mismo id que usa el alta), por páginas de campos con
`startAt` hasta `total`: los `allowedValues` de `components` (con su descripción) y de `priority` (sin ella), y después
`GET /rest/api/3/priority/{id}` de cada prioridad, por su descripción. Cada opción lleva su id, su nombre y su descripción
(`ListClassificationOptionsAsync`: `Listed`, `Unavailable` si una llamada puede pasar o `Refused` si Jira la rechaza con
certeza, responde algo que no se lee o da una opción sin id o sin nombre); el alta con lo elegido suma
`fields.components` y `fields.priority`. El cliente (`IHelpdeskTicketClient`)
espera 30 s por llamada, devuelve el resultado sin excepciones y no lleva el token en nada; una búsqueda rechazada cuenta
como incierta, porque no asegura que no haya ticket. El cuerpo de un rechazo sólo lo lee el alta, para reconocer
`ClassificationRejected`, y no sale del cliente. Las opciones leídas con éxito se cachean 30 minutos por sitio, proyecto,
tipo de incidencia y cuenta de soporte, identificados con un HMAC de la instalación que excluye el token. Si Redis no responde,
se consulta a Jira. Si la espera de 30 s vence mientras otra lectura consulta a Jira, o corta la propia, la lectura responde
no disponible sin volver a llamarlo ni avisar de Redis, que respondió (M12).

### Los estados del envío

| Estado | Valor | Cuándo |
| --- | --- | --- |
| «Enviando» | `sending` | Falta el ticket (también mientras espera a la IA, fase 5), alguna captura o el video, y van menos de 5 intentos fallidos |
| «Recibido» | `received` | El ticket, sus capturas y su video están en Jira |
| «No se pudo enviar» | `failed` | Falta algo después del 5.º intento fallido; se sigue intentando |

Son los del envío. Con el pedido «Recibido», la fase 2 muestra el estado del ticket en Jira («Recibido», «En curso» o
«Resuelto», [abajo](#el-estado-y-lo-nuevo)).

### `/health`

Un chequeo del módulo (`helpdesk`, `HelpdeskHealthCheck`), como `EmailHealthCheck`, queda en **Degraded** mientras haya un
pedido «No se pudo enviar», y vuelve a Healthy cuando se envía. Lo lee de la base (`ExistsFailedAsync`), así todos los
hosts dicen lo mismo, y pasa por el caché de la readiness (`CachedHealthCheckService`). **Nunca Unhealthy**, ni aunque
falle su consulta, porque la Readiness lo mira y un Jira caído no debe sacar la Api de servicio. Va sin el tag `live` y
existe sólo con la conexión prendida.

## «Mis pedidos»

| Ruta | Permiso | Qué hace |
| --- | --- | --- |
| `GET api/helpdesk/requests` | `helpdesk.request` (y `helpdesk.readall` con `scope=all`) | La lista paginada de pedidos |
| `GET api/helpdesk/requests/similar` | `helpdesk.request` | Hasta 3 pedidos abiertos parecidos al título que se va escribiendo (fase 4) |
| `POST api/helpdesk/requests` | `helpdesk.request` | El alta, con el tope por persona; responde 202 con el pedido (`ToAcceptedResult`) |
| `POST api/helpdesk/videos` | `helpdesk.request` | Permiso SAS de una hora para subir el video directo al Storage (fase 3): 200, 409 sin Storage o 429 |
| `GET api/helpdesk/limits` | `helpdesk.request` | Los topes de capturas y video, la versión y, con la IA disponible, `classifies` para «Nuevo pedido» (fase 5) |
| `POST api/helpdesk/refresh` | `helpdesk.request` | La consulta a Jira, a pedido (fase 2, y con `{ requestId }` opcional): 200 con revisión, ronda pendiente y último fallo |
| `GET api/helpdesk/requests/{id}` | `helpdesk.request` (propio, seguido o abierto; `helpdesk.readall` para el resto de los ajenos) | El pedido con su conversación y su video (fases 2, 3 y 4) |
| `GET api/helpdesk/requests/{id}/captures/{fileId}` | Como el detalle | Una captura o el video del pedido, con lectura por rangos (206) |
| `POST api/helpdesk/requests/{id}/replies` | `helpdesk.request`, quien pidió o quien sigue | La respuesta; 202 con la respuesta «Enviando», o 409 si falta el ticket o fue eliminado en Jira (fases 2 y 4) |
| `POST api/helpdesk/requests/{id}/joins` | `helpdesk.request` | Sumarse a un pedido abierto («A mí también me pasa», fase 4): 202 con la adhesión «Enviando», 404 o 409 |
| `DELETE api/helpdesk/requests/{id}` | `helpdesk.request` (propio) o `helpdesk.delete` (ajeno) | Borra un pedido cerrado (fase 3): 204, 404 o 409 (`Helpdesk.Request.NotClosed` o `Helpdesk.Request.ReplyPending`) |
| `POST api/helpdesk/requests/{id}/confirmation` | `helpdesk.request` | «¿Se arregló?»: «Se arregló» o «Sigue pasando», 202 con la respuesta (fase 6) |
| `GET` y `PUT api/helpdesk/settings` | `settings.manage` | Configuración › Soporte: topes de video y plazo de borrado, con revisión y 409 (fase 3), y la espera de «¿Se arregló?» (fase 6) |

El alta responde 202 con `ToAcceptedResult`, con el pedido en el cuerpo y sin `Location`: el ticket de Jira se crea
después, en segundo plano, como el código de ingreso, la invitación o el robot de ARCA. No es 201 porque `ToCreatedResult`
pide una ruta de detalle, que no existía en la fase 1; la fase 2 la suma sin cambiar el alta. Su respuesta (`HelpdeskRequestResponse`) trae el id, la clave del
ticket o nada, el tipo, el título, la fecha de envío y el estado del envío, y el OpenAPI declara el 202 con ese esquema.

La lista lee sólo la base de la instalación (nunca Jira) y usa `PagedRequest` con `SortableFields`:

- **`search`:** busca en los títulos, sin distinguir mayúsculas y con `%` y `_` como texto (`ILIKE` escapado).
- **`type`:** `problem` o `improvement`. **`state`:** `sending`, `received`, `inProgress`, `resolved`, `failed` o
  `deleted`, el estado que se ve ([abajo](#el-estado-y-lo-nuevo)); se repite para traer los de cualquiera de varios
  ([regla](administracion.md#filtros-de-un-listado)).
- **`scope`:** `mine` (por omisión: los propios y los que se siguen, fase 4) o `all`, que pide `helpdesk.readall` y trae
  todos los de la instalación.
- **`sort`, `page` y `pageSize`:** como el resto de los listados; por omisión, `-createdAtUtc`, con `Id` como desempate.

Cada fila (`HelpdeskRequestListItemResponse`) trae el id, la clave del ticket (o nada mientras no existe), el tipo, el
título, la fecha de envío (`createdAtUtc`), el estado que se ve, quién lo pidió (`requesterName`,
también con `scope=mine`, y omitido si la cuenta no tiene nombre, que es opcional en la plantilla) y si tiene algo nuevo
para quien lista (`hasNews`: en el propio, lo del pedido; en el que sigue,
lo suyo, y sólo en el JSON cuando es verdadero).
Un filtro o un orden desconocido, o una página fuera de rango, responden 400 con el campo; `scope=all` sin
`helpdesk.readall` (o lo que lo incluye), 403 con `Helpdesk.Request.ReadAllForbidden`. Los órdenes son los del diseño:

| Campo | Orden |
| --- | --- |
| `ticketNumber` | Por el número entero del ticket (SOP-99 antes que SOP-100); los que no tienen, al final |
| `createdAtUtc` | Por la fecha de envío. Es el orden por omisión, el más reciente primero |
| `type` | «Mejora» antes que «Problema», que es alfabético en los dos idiomas |
| `title` | Por el texto |
| `requesterName` | Por el nombre de quien pidió, la copia guardada en la fila al crear |
| `state` | Enviando, Recibido, En curso, Resuelto, No se pudo enviar, Eliminado en Jira |

## Ver la respuesta (fase 2)

El [ADR 0045](../decisions/0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md) actualiza el refresco de
la fase 2. Al entrar a «Soporte» y al tocar «Actualizar», la pantalla solicita una ronda. Seleccionar otra fila sólo lee
su detalle. El job `helpdesk-jira-sync` solicita una ronda cada dos minutos mientras un ticket abierto o un pedido en
plazo de confirmación tuvo actividad en el último día: su alta o un cambio guardado, también el que trae la consulta.
Sin actividad reciente la solicita una vez por hora desde la última consulta, de modo que lo que cambie en Jira un
ticket quieto se ve a más tardar en una hora, o al entrar a «Soporte». Una ronda sin cambios escribe su log en `Debug`
(M1 de la revisión integral del 12/12).

### La consulta a Jira

- **`POST api/helpdesk/refresh`** responde 200 con `{ syncRevision, syncing, lastSyncFailed }`. Dentro del límite de
  persistencia, la fila única de `HelpdeskSyncs` permite una ronda pendiente en la cola secuencial `helpdesk-sync`.
  Jira se consulta por fuera del request HTTP. La ventana global y la de un ticket puntual son de un minuto.
  El cuerpo opcional `{ requestId }` comprueba también ese ticket si la persona puede abrirlo. `{ statusOnly: true }`
  devuelve el estado guardado. El aviso SSE `helpdesk.sync` permite leerlo al terminar la ronda. La revisión sube
  junto con los cambios persistidos del ticket y el front la compara antes de invalidar lista y detalle.
- Si Jira falla, `lastSyncFailed` lo indica y la pantalla avisa. Una búsqueda o lectura de comentarios incompleta
  deja lo guardado como estaba. Para confirmar el historial o la ausencia de una marca de respuesta, las páginas
  deben avanzar desde la posición pedida, mantener el mismo total y entregar exactamente esa cantidad de comentarios
  con ids distintos, incluidos los internos. Una página vacía sólo confirma un historial vacío si el total es cero.
  Si la lectura queda incierta, el próximo intento vuelve a buscar la marca antes de comentar.

- **Qué pide:** los tickets de `SOP` con la etiqueta de la instalación que cambiaron desde el comienzo de la consulta
  anterior que se guardó, con 5 minutos de margen, porque la búsqueda de Jira tarda en ver lo recién cambiado
  (`labels = "cliente-<nombre corto>" AND updated >= "-<N>m"`, relativo al reloj de Jira para no depender de la zona
  horaria de la cuenta; la primera vez, todos). Después lee los comentarios sólo de esos tickets, enteros, por páginas.
- **Sin transacción durante el HTTP:** la consulta tiene tres límites (empezarla, guardar o marcar la falla). Si
  contesta una consulta más vieja que una que ya se guardó, lo suyo no se guarda.
- Los pedidos se encuentran por la clave del ticket; un ticket con la etiqueta que no es de un pedido de la base se
  ignora. «Mis pedidos» y el detalle leen sólo la base.

### Lo que se guarda

- **El estado del ticket por la categoría de su estado en Jira** (`TicketStatus`): «Por hacer» (y «Sin categoría»), «En
  curso» y «Listo». Cambiar los estados de `SOP` no toca la app.
- **Los comentarios para la persona** (`HelpdeskSupportComments`): los que empiezan con `#cliente`, sin distinguir
  mayúsculas y no seguido de una letra o un número, guardados sin la marca (ni los dos puntos que la siguen), con su id de
  Jira y la fecha en que se escribieron. Un comentario sin la marca nunca sale del cliente de Jira. Como están en Jira: si
  se editan o se borran, cambian en la consulta siguiente que traiga ese ticket. Los que escribe la cuenta del soporte con
  las respuestas no llevan la marca.
- **Lo nuevo** (`NewsAtUtc`): un comentario nuevo o editado, o un estado que cambia lo que ve la persona.

### El estado y lo nuevo

| Valor | Se ve | Cuándo |
| --- | --- | --- |
| `sending` | «Enviando» | Del envío, como en la fase 1 |
| `received` | «Recibido» | Recibido y el ticket «Por hacer» (o todavía sin consultar) |
| `inProgress` | «En curso» | Recibido y el ticket «En curso» |
| `resolved` | «Resuelto» | Recibido y el ticket «Listo» |
| `failed` | «No se pudo enviar» | Del envío, como en la fase 1 |
| `deleted` | «Eliminado en Jira» | El ticket ya no existe o la cuenta del soporte no lo ve (fase 3, [abajo](#eliminado-en-jira-y-el-borrado)) |

Lo nuevo es por persona: el pedido lleva el de quien pidió y cada fila de `HelpdeskRequestFollowers` el de ese seguidor;
la lista marca `hasNews` para quien lista (en los propios y en los que sigue), y **abrir el pedido lo borra sólo para esa
persona**, salvo que haya llegado otra novedad mientras se abría. Quien abre un pedido ajeno que no sigue (porque está
abierto o con `helpdesk.readall`) no le borra lo nuevo ni lo responde. El alta (202) sigue con los estados del envío.

**No es compatible con el front anterior** ([ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md)): un push de
cualquiera de los dos repos publica `main` en dev, y el front lee con una guarda estricta (`z.strictObject`). `hasNews`,
`isFollowing`, `canJoin`, `canReply` e `isMine` en los mensajes sólo van en el JSON cuando son verdaderos, `origin` y
`kind` sólo cuando aplican, y `requesterName` y `authorName` sólo cuando la cuenta tiene nombre; aun así, `canReply` en un
pedido propio o seguido y `authorName` en los mensajes de la empresa llegan a un front anterior que no los conoce y los
rechaza. Por eso la fase 4 sube con el back y el front juntos, y una pestaña abierta con el front anterior falla hasta que
se recarga: lo ordena el plan de subida de Soporte.

### El detalle

`GET api/helpdesk/requests/{id}` (`HelpdeskRequestDetailResponse`): el id, la clave, el tipo, el título, la fecha de
envío, el estado que se ve, quién pidió (`requesterName`, omitido si la cuenta no tiene nombre), si es de quien lo abre
(`isMine`), los indicadores aditivos `isFollowing`,
`canJoin` y `canReply` (omitidos cuando son falsos, fase 4), la descripción, las capturas (`captures`,
con el id del archivo y su tipo, que se abren con `GET api/helpdesk/requests/{id}/captures/{fileId}`), el `video` (`{ id, contentType, size }`, tamaño en bytes, omitido en un pedido sin video), el `origin` (`"whatsapp"` en un pedido creado desde ese canal y omitido en los de la app, fase 7) y la conversación
(`messages`): los comentarios del soporte (`author` `support`) y los mensajes de la empresa (`author` `requester`, con
`authorName` si la cuenta tiene nombre, `isMine` cuando es de quien abre, `kind: "meToo"` en las adhesiones y `state`
`sending`, `sent` o `failed`),
por fecha. Si no existe o quien llama no puede verlo ([abajo](#quién-abre-un-pedido-ajeno-seguir-y-lo-nuevo)): 404 con
`Helpdesk.Request.NotFound`.

### La respuesta

- **`POST api/helpdesk/requests/{id}/replies`** con `{ "text": "…" }`: quien pidió o quien sigue el pedido (si no, 404),
  con el ticket ya creado (si no, 409 con `Helpdesk.Reply.TicketMissing`) y sin estar «Eliminado en Jira» (si lo está, 409
  con `Helpdesk.Reply.TicketDeleted`, y el detalle omite `canReply`); el texto, obligatorio, hasta 4.000 caracteres y
  guardable (400 en `text`). Toma la fila del pedido antes de leerla, lee el nombre actual de la cuenta que responde, guarda
  en `HelpdeskReplies`, despierta al worker y responde 202 con la respuesta «Enviando» (`authorName`, si la cuenta tiene
  nombre, e `isMine: true`). Sin capturas.
- **El envío** lo hace el worker del pedido, con la misma cola ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)):
  la reserva con dueño y vencimiento (30 minutos), el comentario sin transacción y la confirmación. El comentario lleva
  arriba quién respondió y la marca `respuesta-<id>`; si el alta quedó incierta, el intento siguiente lee los comentarios
  del ticket y la busca antes de comentar otra vez. El id del comentario se guarda aunque la reserva haya vencido, porque
  el comentario existe. Lo que falla espera como el pedido y desde el 5.º intento se ve «No se pudo enviar», sin dejar de
  reintentar mientras el ticket no esté «Eliminado en Jira»; `/health` queda en Degraded también con una respuesta así.

## Video y borrar pedidos (fase 3)

Decidida el 2026-12-02 (JT30 a JT38,
la [enmienda del ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-3-video-y-borrar-pedidos)
y SO30-B, SO31-A y SO32 a SO35 del diseño del front) y programada en el back con AB-226.

### El video y su permiso

- **Reproducción:** `POST api/helpdesk/requests/{id}/captures/{fileId}/playback` exige una sesión Bearer y acceso
  al video. Devuelve 204 con una cookie firmada `HttpOnly`, `Secure`, `SameSite=Strict`, de diez minutos y acotada
  a la ruta de ese archivo. Cada rango HTTP 206 comprueba la cuenta activa, el permiso y la visibilidad del pedido.
  El contenido viaja por el mismo origen con `Cache-Control: no-store`. Las capturas de imagen y la descarga
  explícita conservan su acceso normal por Bearer.
- **`POST api/helpdesk/videos`** emite un permiso temporal de una hora con `IPrivateFileUploadGrantIssuer`, para una clave
  que arma el servidor bajo el id de quien pide (`helpdesk/videos/<userId>/<guid>`). En Azure y sobre HTTPS firma un SAS de
  delegación de usuario sólo con permiso de creación (`sp=c`) y `spr=https`: no deja leer, listar ni sobrescribir. Sin
  almacenamiento privado responde 409 con `Helpdesk.Request.VideoStorageUnavailable`, y pasado el tope por persona
  (`helpdesk-video-upload`, `Helpdesk:VideoUploadsPerHour`, 10 por hora), 429 con `Retry-After` y `retryAfter`.
- **Despliegue y encabezados:** `provision-azure.sh` asigna `Storage Blob Delegator` a la identidad administrada de la Api
  en la cuenta de Storage y habilita CORS (`PUT`, `OPTIONS`) para el origen público; `SecurityHeadersExtensions` suma el
  origen del Storage a `connect-src` de la CSP cuando el almacenamiento está prendido. En el emulador local Azurite sobre
  `http://`, que rechaza `sp=c` en la subida por bloques, el adaptador emite `sp=cw` con `HttpsAndHttp`, habilita CORS en
  el emulador y exige `If-None-Match: *` en `CommitBlockList` para impedir sobrescribir. Esa es la diferencia con Azure: en
  Azurite un `CommitBlockList` sin la condición sobrescribe (`sp=cw` lo permite), y en Azure lo rechaza el permiso `sp=c`
  (`AzureBlobUploadGrantIntegrationTests` y `AzureBlobUploadGrantIssuerTests`).
- **El alta con `videoKey`:** `POST api/helpdesk/requests` recibe `videoKey` opcional en el formulario. Valida su forma y
  que pertenezca a quien pide (`Helpdesk.Request.VideoKeyInvalid`), lee el tamaño y los primeros 64 bytes del objeto con
  `IPrivateFileStore.ReadHeaderAsync` sin bajarlo entero (400 `Helpdesk.Request.VideoMissing` si no está), controla el
  tamaño contra el tope vigente de «Configuración › Soporte» (`Helpdesk.Request.VideoTooLarge`, o
  `Helpdesk.Request.VideoUnavailable` sin almacenamiento) y detecta por los bytes MP4 (la caja `ftyp` con una marca
  principal de MP4: `isom`, `iso2` a `iso6`, `mp41`, `mp42`, `avc1`, `M4V `, `dash` o `3gp4` a `3gp6`), MOV (`ftyp` con
  `qt  `) o WebM (la cabecera EBML `0x1A45DFA3` con DocType `webm`). Un Matroska que no es WebM, un HEIC, un M4A o
  cualquier otra marca responden `Helpdesk.Request.VideoTypeInvalid`. Confirma su `StoredFile` en el mismo límite que el pedido y lo
  enlaza en `VideoFileId` (`DeleteBehavior.Restrict`). Lo que se subió y no llegó a un pedido lo borra la limpieza de
  archivos privados al día.
- **En Jira y en el detalle:** el worker sube el video después de las capturas como `video-<id del StoredFile>.<mp4|mov|webm>`,
  pasando el stream del Storage a Jira sin cargarlo entero en memoria y con una espera de 10 minutos (cubierta por la
  reserva de 30 minutos del pedido). `GET api/helpdesk/requests/{id}` suma `video` (`{ id, contentType }`, omitido si no hay), y
  `GET api/helpdesk/requests/{id}/captures/{fileId}` sirve también el video sobre un stream buscable con
  `enableRangeProcessing: true` (`206 Partial Content` y `Accept-Ranges: bytes`).

### Configuración › Soporte

`GET` y `PUT api/helpdesk/settings` (`HelpdeskSettings`, fila única `SingletonId`), con `settings.manage`, lock
`helpdesk:settings`, revisión y 409 (`Helpdesk.Settings.RevisionConflict`):

| Regla | Por defecto | Rango |
| --- | --- | --- |
| Tamaño máximo de un video (`maxVideoMiB`) | 100 MiB | 1 a 100 MiB |
| Duración máxima de una grabación (`maxRecordingMinutes`) | 5 minutos | 1 a 10 minutos |
| Borrar los pedidos cerrados después de (`closedRequestRetentionDays`) | 90 días | 1 a 3.650 días |
| Esperar la confirmación de «¿Se arregló?» (`confirmationDays`, fase 6, SO63) | 7 días | 1 a 90 días |

Antes del primer guardado responde los valores por omisión con `revision = 0`; guardar los mismos valores no escribe ni
sube la revisión. Con el módulo apagado responde 404, como el resto de sus rutas.

### «Eliminado en Jira» y el borrado

- **La fecha de cierre (`ClosedAtUtc`):** la consulta a Jira lee también `statuscategorychangedate` de cada ticket; cuando
  la categoría pasa a «Listo» guarda esa fecha en `ClosedAtUtc`, y si el ticket vuelve a «Por hacer» o «En curso» la limpia.
  Los cerrados antes de la fase 3 quedaron sin fecha, y la consulta no vuelve a tocar un ticket que no cambia: la migración
  `AddHelpdeskTicketCheckAndBackfillClosedAt` les pone la mejor que tienen, `ModifiedAtUtc` (el último cambio de la fila,
  que no es anterior al cierre) o, sin él, `CreatedAtUtc`, así la pasada diaria también los borra.
- **«Eliminado en Jira» (`deleted`):** `POST api/helpdesk/refresh` acepta `{ "requestId": "…" }` opcional. Si ese pedido
  tiene ticket y quien consulta puede abrirlo (la regla de `HelpdeskAccessPolicy`: quien pidió, quien sigue,
  `helpdesk.readall` o, si está abierto, cualquiera con `helpdesk.request`), aunque la búsqueda general esté dentro del
  minuto de espera, pregunta `GET /rest/api/3/issue/{key}?fields=status` fuera de transacción, una vez por minuto por pedido
  como mucho (`StartTicketCheckAsync` anota `TicketCheckedAtUtc` con la fila tomada; otra apertura dentro del minuto no
  llama a Jira): un 404 (el ticket fue
  eliminado o la cuenta ya no lo ve) marca `TicketStatus = Deleted` y `ClosedAtUtc` (si no tenía), cierra el envío del pedido
  (`State = Received`, sin próxima vuelta ni reserva) y deja de reintentar sus respuestas pendientes y de contarlas en
  `/health`, sin contar como falla;
  si existe y cambió su estado, actualiza su categoría, su fecha de cierre y sus comentarios `#cliente`; si Jira falla, la ronda registra `lastSyncFailed` sin
  cambiar lo guardado. Un `requestId` inexistente, sin ticket o que quien consulta no puede abrir se ignora sin llamar a
  Jira.
- **Borrar a mano (`DELETE api/helpdesk/requests/{id}`):** responde 204. Autoriza primero pertenencia o `helpdesk.delete`
  (si no, 404 `Helpdesk.Request.NotFound`, sin revelar si está abierto o cerrado), exige que esté cerrado (`Done` o
  `Deleted`; si está abierto o «No se pudo enviar», 409 `Helpdesk.Request.NotClosed`) y, en un pedido «Resuelto», que no
  queden respuestas sin llegar a Jira (si hay alguna «Enviando» o «No se pudo enviar», 409 `Helpdesk.Request.ReplyPending`;
  en uno «Eliminado en Jira» sí deja borrarlo). Toma la fila con `FOR UPDATE` y en
  un único límite borra el pedido (con cascada sobre capturas, comentarios y respuestas) y sus `StoredFile` de capturas y
  video. El ticket sigue en Jira y los objetos del Storage los retira la limpieza de archivos privados.
- **La pasada diaria (`HelpdeskClosedRequestRetentionJob`):** corre a diario en Hangfire cuando la conexión está
  prendida ([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), MW6), toma sin esperar el lock de sesión `helpdesk:retention`
  y borra en lotes de 100, sin llamar a Jira, los pedidos cerrados cuyo `ClosedAtUtc` venció según
  `closedRequestRetentionDays`. No borra los que se reabrieron ni un problema de una persona en «Listo» que todavía espera
  «¿Se arregló?» (JT62): sin `ConfirmedAtUtc` desde `ClosedAtUtc` y dentro de los días de `confirmationDays`. Otra respuesta
  no contesta la pregunta, y un pedido «Sistema» nunca la espera. Tampoco borra un pedido «Resuelto» con alguna respuesta que
  todavía no llegó a Jira (cualquiera que no esté enviada, también «No se pudo enviar», que sigue reintentando): se perdería
  (AB-261); en cambio, uno «Eliminado en Jira» sí se purga al vencer su plazo aunque tenga respuestas sin enviar. Sus logs
  anotan sólo cantidades.

## Pedidos parecidos (fase 4)

Decidida el 2026-12-02 (JT40 a JT42,
la [enmienda del ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-4-pedidos-parecidos)
y SO40-A, SO41, SO42 y SO43 del diseño del front) y programada en el back con AB-189.

### La búsqueda de parecidos

- **Siempre en la base de la instalación, nunca en Jira:** la base guarda todos los pedidos de la empresa y ninguno de otra.
- **Texto normalizado (`SearchText`):** al crear el pedido (en la app o desde un canal) `HelpdeskRequest` normaliza título y
  descripción concatenados (`FormD` sin marcas diacríticas, en minúsculas y con los espacios colapsados, hasta 4.121
  caracteres), indexados en PostgreSQL con una expresión GIN `to_tsvector('simple', "SearchText")` sin extensiones. La
  migración rellena las filas existentes.
- **`GET api/helpdesk/requests/similar?title=`:** exige `helpdesk.request` y valida `title` entre 3 y 120 caracteres
  recortados y guardables (400 en `title` con `Helpdesk.Request.SimilarTitleTooShort`, `TitleTooLong` o `TitleInvalid`).
  `HelpdeskRequest.SearchTermsOf` extrae hasta 8 palabras distintas de al menos 3 letras o dígitos ASCII; si ninguna llega a
  3 caracteres responde `[]` sin consultar la base. Con términos arma `to_tsquery('simple', 't1:* | t2:* …')` sobre los
  pedidos abiertos (`State = Received`, con `TicketKey` y `TicketStatus` nulo, `ToDo` o `InProgress`, incluidos los propios
  y los que ya se siguen), ordenados por `ts_rank` descendente, `CreatedAtUtc` descendente e `Id`, y devuelve hasta 3 filas
  (`id`, `ticketKey`, `title` y `state` mostrado: `received` o `inProgress`).

### Quién abre un pedido ajeno, seguir y lo nuevo

- **Quién lo ve (`HelpdeskAccessPolicy`):** el detalle y las capturas o el video los abre quien pidió el pedido, quien lo
  sigue, quien tiene `helpdesk.readall` o, si el pedido está abierto (`IsOpen`), cualquiera con `helpdesk.request`. En
  cualquier otro caso responde 404 con `Helpdesk.Request.NotFound`.
- **Seguidores (`HelpdeskRequestFollowers`):** una fila por `(RequestId, UserId)` único, en cascada con el pedido y con su
  propio `NewsAtUtc`. `SyncTicket` y `MarkDeletedInJira` marcan `NewsAtUtc` en el pedido y en todos sus seguidores.
- **«Mis pedidos» y el detalle:** `scope=mine` lista los pedidos propios y los seguidos, con `requesterName` (salvo una
  cuenta sin nombre); los lee por índice como dos lecturas unidas por id, porque un `OR` entre ellas recorre la tabla
  entera (R1, AB-347), y
  calcula `hasNews` para quien lista (el del pedido si es propio; el de su fila de seguidor si lo sigue). Abrir el detalle
  borra en su único límite lo nuevo de quien pidió (`MarkSeen`) o de ese seguidor (`MarkSeenBy`) sólo si coincide con lo
  leído. El detalle suma `isFollowing`, `canJoin` (abierto, no propio y sin seguir) y `canReply` (propio o seguido, con
  ticket), omitidos cuando son falsos; quien sigue responde en `POST .../replies` con el nombre de su cuenta, y los mensajes
  `requester` llevan `authorName`, `isMine` cuando son de quien abre y `kind: "meToo"` en las adhesiones (cuyo `text` puede
  ser `""`).

### Sumarse y el comentario en Jira

- **`POST api/helpdesk/requests/{id}/joins`:** pide `helpdesk.request` y recibe `{ text, screenName, screenPath, lastTraceId }`
  (`ToString` redactado). Valida `text` opcional hasta 4.000 caracteres recortados y guardables y la pantalla y el `traceId`
  como en el alta del pedido (400 por campo). Sin tope horario: cada cuenta se suma a lo sumo una vez por pedido.
- **En un único límite (`HelpdeskJoinService`):** lee el pedido con sus seguidores; si quien llama no puede verlo según la
  regla de arriba responde 404 (`Helpdesk.Request.NotFound`); si es propio, 409 `Helpdesk.Request.JoinOwn`; si no está
  abierto o no tiene ticket, 409 `Helpdesk.Request.JoinNotOpen`; y si ya lo sigue (o choca en carrera contra el índice único
  de `HelpdeskRequestFollowers`), 409 `Helpdesk.Request.AlreadyJoined`. Agrega el seguidor y la respuesta `Kind = MeToo` con
  el nombre y el correo de la cuenta y la versión de `IHelpdeskAppVersion`, despierta al worker después del commit y responde
  202 (`ToAcceptedResult`) con la adhesión «Enviando» (`HelpdeskMessageResponse` con `kind: "meToo"`, `authorName` si la
  cuenta tiene nombre, e `isMine: true`).
- **El comentario en Jira:** viaja por `HelpdeskReplyDispatchService` con la misma reserva de 30 minutos, la marca
  `respuesta-<id>`, la búsqueda antes de reintentar un alta incierta y los reintentos. Para `Kind = MeToo`,
  `JiraDocument.OfComment` escribe arriba en español «Se sumó: ‹nombre› (‹correo›)», «Pantalla: ‹nombre› (‹ruta›)»,
  «Versión: ‹versión›», «Último error: ‹traceId›» cuando vino y «Marca: respuesta-‹id›», y debajo de la línea divisoria
  «A mí también me pasa.» seguido del texto si lo escribió. El token no aparece nunca.

## La clasificación con IA (fase 5)

Decidida el 2026-12-02 (JT50 a JT53,
la [enmienda del ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-5-la-clasificación-con-ia)
y SO50-A del diseño del front) y programada en el back con AB-187 y en el front con AB-188. Al enviar un pedido, la IA de
la instalación elige el componente y la prioridad de su ticket entre los del proyecto de soporte, leyendo sus
descripciones. El ticket la espera un minuto como mucho, y la persona no ve la clasificación.

### Cuándo clasifica y entre qué opciones

- **Antes del alta del ticket.** El worker clasifica un pedido sin ticket y sin clasificación decidida, de la app o de un
  canal (`HelpdeskClassificationService`, entre la reserva y el efecto). Los pedidos guardados antes de la fase 5 se leen
  «sin decidir» (la migración `AddHelpdeskRequestClassification` sólo suma columnas) y, si no tienen ticket, se clasifican
  como uno nuevo. Con el ticket creado no se vuelve a clasificar; sumarse a un pedido (fase 4) tampoco clasifica, y un
  reintento después de un alta incierta usa la clasificación guardada, que lleva el borrador.
- **Sin la IA disponible** (`IAssistantOperations` no dice `available`: sin el módulo de IA, la versión apagada del
  núcleo dice `notInstalled`), el ticket sale «sin IA» y no espera.
- **Las opciones** se leen de Jira en ese momento, con la misma cuenta ([las llamadas](#el-envío-a-jira)): los
  componentes y las prioridades que acepta el alta del tipo del pedido (problema o mejora), con id, nombre y descripción.
  Salen de la metadata del alta, que ya deja afuera lo que el alta no toma, como los componentes archivados, y la
  descripción de cada prioridad, de su propia lectura; un campo que no está en la pantalla de alta deja su lista vacía.
  El token sigue con sólo `read:jira-work` y `write:jira-work`: buscar prioridades (`priority/search`) pide otro alcance
  y Jira lo rechaza con 401 (AB-263). Nada se configura en la app ni en el despliegue. Si no se pueden leer por algo que
  puede pasar (408, 429, 5xx o sin respuesta), el intento
  cuenta como fallido, como el alta, y espera su reintento; si Jira rechaza la lectura con certeza (otro 4xx o una
  respuesta que no se lee), el ticket sale enseguida «no se pudieron leer», sin reintentos que darían lo mismo; sin
  componentes ni prioridades, el ticket sale «sin opciones».
- **Se guardan con el pedido** (`RequestClassification`, en `jsonb`): hasta 50 de cada lista, con el nombre (hasta 255)
  y la descripción (hasta 300) limpios de lo que Postgres no guarda y cortados. Contra ellas se valida lo que elige la IA.

### El pedido a la IA

- **Por el puerto neutral**, en el canal `helpdesk-classification` (`HelpdeskClassificationRequestPolicy`): quien pidió
  es el Actor, sin Subject, en `es` (el idioma del encabezado del ticket), con sólo la capacidad `helpdesk.classify@1` y
  la salida `assistant_proposal@1`. El pedido va como la conversación del canal (`ChannelConversationId`) y el contenido
  vence a los 6 minutos: el minuto que espera el ticket más 5 de margen técnico (`ReadMargin`), así una propuesta que
  llegó a tiempo se lee aunque el worker la mire tarde. Todo sale de lo guardado al pedirla (el id de la operación, el
  instante y las opciones): repetirla, en
  este host o en otro, arma el mismo pedido.
- **El texto** es una instrucción fija y un JSON marcado como datos y no instrucciones: el tipo, el título, la
  descripción y la pantalla (nombre y ruta; ninguna en un pedido de WhatsApp), y las opciones con id, nombre y
  descripción. Nunca el nombre, el correo, la versión ni el último error.
- **Su tope:** el motor acepta hasta 4000 caracteres de pregunta, el máximo que admite su configuración. Si el texto no
  entra, se corta la descripción del pedido, sin partir un carácter; las opciones van enteras, porque la propuesta se
  valida contra ellas. Si las opciones solas no entran, no se le pide nada a la IA y el ticket sale «las opciones no
  entran», con un log Warning que dice cuántos componentes y prioridades son y cuántos caracteres ocupan, sin su
  contenido: con unos 16 componentes de 150 caracteres de descripción ya no entran, y se acortan en Jira. Si el
  despliegue baja `ArtificialIntelligence:Assistant:Limits:QuestionCharacters` ([configurar la IA](../guides/configurar-ia.md)),
  el motor no acepta un texto más largo que ese tope y el ticket sale «la IA no pudo».
- **La capacidad** `helpdesk.classify@1` (`HelpdeskClassificationAssistantCapabilitySource`) es una propuesta con
  `helpdesk.request` en el Actor, sin Subject ni Inicio, con 16 KiB de entrada, 2 KiB de salida, 1 ítem y 10 s, y sólo
  vale en ese canal. Recibe el id del componente y el de la prioridad, cada uno o `null`, y el motivo (obligatorio,
  recortado, hasta 200 caracteres y guardable); los valida contra las opciones guardadas, que lee con
  `IHelpdeskClassificationReader`, su único puerto, y devuelve ids y nombres. Lo que no vale vuelve al modelo como
  `rejected`, con sus rutas. Sólo lee: no escribe en Jira ni en la base.

### La espera de un minuto

1. **Pedirla.** Guarda la clasificación «pedida», con un id de operación nuevo y las opciones, y recién después la manda
   con `SubmitAsync`, fuera de toda transacción. El motor reconoce un pedido repetido por su id: volver a mandarlo no
   abre otra operación. Si el motor no la acepta (su cupo, un 409 o no disponible), el ticket sale «la IA no pudo».
2. **Esperarla.** Mientras la operación está pendiente o en curso, el intento termina `Waiting` y la confirmación suelta
   la reserva sin contar un intento (`AwaitClassification`): el worker sigue con los demás pedidos y la vuelve a mirar a
   los 3 s (`ClassificationRecheckDelay`), con `GetAsync` y el contexto que guardó. Si el motor no la encuentra dentro del
   minuto, la pide otra vez con el mismo id.
3. **El final.** Completa con una propuesta válida de `helpdesk.classify@1`: «clasificada» (`Classify` la vuelve a validar
   contra las opciones guardadas). Fallida, vencida, cancelada, incierta, sin esa propuesta, con una inválida o con una
   consulta que falla: «la IA no pudo». Siempre la lee primero: una propuesta que llegó a tiempo clasifica aunque el worker
   la mire pasado el minuto (otro pedido subió un video largo, un reinicio o un despliegue), mientras dure su contenido.
   Pasado un minuto desde que se pidió, la que sigue pendiente o en curso, o que el motor no encuentra, se cancela
   (`CancelAsync`) sin volver a pedirla, y el ticket sale «no contestó a tiempo».

Si la clasificación lanza (por ejemplo, la base o el motor se caen entre guardar «pedida» y la confirmación), el worker
confirma el intento como fallido: todavía no hubo efecto, y la reserva no queda tomada 30 minutos para contarse después
como un alta incierta.

El servicio no abre límites: cada guardado es uno de `HelpdeskClassificationSteps`, sólo con la reserva propia, así el
resultado tardío de una reserva vencida no cambia lo que decidió otro host, y dos hosts sobre el mismo pedido piden una
sola operación y dejan un solo ticket. No usa el aviso de cierre del motor (`IAssistantOperationCompletionSignal`). La
respuesta del alta es «Enviando» y el número del ticket llega a la lista después.

### El ticket con su clasificación

- **Clasificado:** el alta lleva lo elegido en `fields.components` y `fields.priority` (cada uno sólo si la IA eligió
  uno), y el encabezado, «Clasificación: De la IA: ‹componente› · ‹prioridad›. ‹motivo›», con «sin componente» o «sin
  prioridad» si no eligió uno y el motivo en una sola línea.
- **Sin clasificar:** el ticket sale sin esos campos, con la prioridad por omisión de Jira, y la línea dice por qué, así
  no se confunde con uno clasificado:

| Motivo (`HelpdeskUnclassifiedReason`) | Cuándo | «Clasificación: Sin clasificar: …» |
| --- | --- | --- |
| `NoAssistant` | La IA de la instalación no está disponible | «la IA de la app no está disponible.» |
| `NoOptions` | `SOP` no tiene componentes sin archivar ni prioridades | «el proyecto no tiene componentes ni prioridades.» |
| `AssistantFailed` | El motor no aceptó el pedido o terminó sin una propuesta válida | «la IA no pudo clasificarlo.» |
| `OptionsUnavailable` | Jira rechazó con certeza la lectura de los componentes y las prioridades (otro 4xx o una respuesta que no se lee) | «no se pudieron leer los componentes y las prioridades de Jira.» |
| `OptionsTooLong` | Las opciones solas no entran en el texto que lee la IA | «las opciones de Jira no entran en lo que lee la IA.» |
| `TimedOut` | Pasó el minuto desde que se pidió: la operación se cancela | «la IA no contestó en el minuto de espera.» |
| `JiraRejected` | Jira rechazó el componente o la prioridad (cambió la pantalla de alta) | «Jira no aceptó el componente o la prioridad que eligió la IA.» |

- **El rechazo de los campos:** un 400 cuyos `errors` nombran sólo los campos de la clasificación que llevaba el alta es
  `ClassificationRejected`. Es cierto y no hay ticket: la confirmación guarda «Jira no aceptó» sin contar un intento
  (`RecordClassificationRejected`) y el worker manda el pedido otra vez en la misma vuelta, ya sin ellos, así queda un
  solo ticket. Un 400 que nombra otro campo es un rechazo común.

### Los cupos y lo que ve la persona

- **El costo y los cupos.** Cada clasificación es una interpretación del motor: cuenta en el consumo de IA de la
  instalación (unos US$ 0,01 por pedido con el modelo de hoy) y en sus cupos, el de la persona en ese canal
  (`ActorDailyQuota`, 10 por día por omisión) y los de la instalación. Pasados, el motor no la acepta y el ticket sale
  «la IA no pudo».
- **La persona** sólo ve «Lo ordena: La IA de la app» en «Lo que se envía» de «Nuevo pedido» (SO50-A), cuando
  `GET api/helpdesk/limits` trae `classifies` ([los topes](#los-topes)). La clasificación no está en «Mis pedidos», en
  «De todos» ni en el detalle: sólo en Jira.
- **Los casos de ejemplo** ([ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md), punto 6) son el set
  `helpdesk-classification` del [arnés de calificación](../../harnesses/assistant-qualification/README.md): diez pedidos
  ficticios con sus opciones. La corrida contra el modelo real la decide el titular antes de habilitarla.

## Reportar el problema y el cierre (fase 6)

Decidida el 2026-12-02 (JT60 a JT65,
la [enmienda del ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-6-reportar-el-problema-y-el-cierre)
y SO60-A a SO64 del diseño del front) y programada en el back con AB-211 (subtareas AB-213 a AB-219) el 2026-12-05.
«Reportar el problema» (JT60) es sólo del front: el alta no cambia, porque ya lleva la pantalla y el último error
([el pedido](#el-pedido)); desde el aviso van la pantalla actual y el código de ese aviso. Para aprender a usar Soporte no
hay nada aparte (JT65), y todo va dentro de la app (JT63).

### «¿Se arregló?»

- **Quién y cuándo (JT62).** La pregunta la decide el servidor (`CanConfirm`): sólo quien pidió un problema de una persona
  (no quien lo sigue, ni una mejora, ni un «Sistema»), mientras esté «Resuelto» (recibido, el ticket «Listo» y
  `ClosedAtUtc`), sin haber contestado desde esa resolución (`ConfirmedAtUtc`) y antes de que pasen los días de «Esperar la
  confirmación» (`confirmationDays` en [Configuración › Soporte](#configuración--soporte), de 1 a 90 y 7 por omisión). El
  plazo cuenta desde que Jira pasó el ticket a «Listo» (`statuscategorychangedate`, que la consulta guarda en
  `ClosedAtUtc`), no desde la consulta que lo vio. El detalle la ofrece con `canConfirm`.
- **Vencido el plazo,** la pregunta se va y se toma como arreglado, sin mandar nada a Jira: lo que siga pasando entra como
  un pedido nuevo. Si el soporte lo vuelve a resolver después de reabrirlo, la pregunta vuelve. La pasada diaria no borra
  un problema que todavía la espera ni uno con una respuesta sin enviar ([abajo](#eliminado-en-jira-y-el-borrado)).
- **Dos confirmaciones a la vez** (dos pestañas, un doble clic): la segunda toma la fila después de la primera, lee su
  `ConfirmedAtUtc` y responde 409, así a Jira va una sola respuesta (AB-261).
- **`POST api/helpdesk/requests/{id}/confirmation`** con `{ "fixed": true }` («Se arregló») o
  `{ "fixed": false, "text": "…" }` («Sigue pasando»), con `helpdesk.request`. Un pedido que quien llama no puede ver es
  404; si no le corresponde la pregunta, 409 `Helpdesk.Request.ConfirmationNotDue`. Guarda la respuesta `fixed`
  («Se arregló.») o `stillHappening` («Sigue pasando. » y el texto) con el nombre de quien pidió y `ConfirmedAtUtc`,
  despierta al worker y responde 202 con la respuesta «Enviando». Otra respuesta no contesta la pregunta.
- **El texto de «Sigue pasando»** es obligatorio y, con «Sigue pasando. » adelante, entra en los 4.000 caracteres de una
  respuesta: hasta 3.985 (`MaxStillHappeningLength`); si no, 400 en `text`. El diseño dice 4.000: el front corta en 3.985.
- **En la app,** el detalle suma `canConfirm` (la misma regla) y los mensajes, `kind` `fixed`, `stillHappening` o
  `recurred`. En Jira, el comentario lleva «Confirmó», «Reabrió» o «Reabrió: Sistema» arriba de la marca.

### Reabrir en Jira sin repetir

- **La cuenta del soporte** suma el permiso «Transicionar incidencias» en el esquema «Soporte (SOP)» (JT61), a ver, crear,
  comentar y adjuntar. Sólo lo usa para volver a «Por hacer» un ticket «Listo». Lo da el titular antes de probar en dev:
  sin él, Jira no responde 403, sino la lista de transiciones vacía (AB-261).
- **`IHelpdeskTicketClient.ReopenAsync`** lee la categoría del estado con `GET /rest/api/3/issue/{key}?fields=status` y,
  sólo si es «Listo» (`done`), pide `GET .../transitions` y hace `POST` con la primera transición que lleva a la categoría
  «Por hacer» (`new`). Si no estaba «Listo», responde «ya abierto» sin mover nada. Un 4xx o la falta de esa transición (la
  lista vacía sin el permiso, o un flujo sin vuelta a «Por hacer») es un rechazo; 408, 429, 5xx o el vencimiento de los 30 s,
  incierto. La falta de transición tiene su propio log en el envío: «sin transiciones: revisar el permiso o el flujo».
- **El envío que reabre** (`HelpdeskReplyDispatchService`): una respuesta `stillHappening` o `recurred` viaja por la cola de
  la respuesta de la fase 2, con su marca `respuesta-<id>`. Si el intento anterior quedó incierto busca la marca y, si no la
  encuentra, reabre el ticket antes de comentar: reabierto o ya abierto, sigue; incierto, reintenta; rechazado, cuenta un
  intento fallido y desde el 5.º queda «No se pudo enviar», sin dejar de reintentar. Así un reintento nunca lo reabre dos
  veces ni comenta dos veces. Si lo movió o lo encontró ya abierto (el cliente acaba de leer que no está «Listo»: lo movió un
  intento incierto o el soporte), la confirmación deja el pedido «Por hacer» sin `ClosedAtUtc`, aunque el comentario no haya
  llegado (AB-261). «Se arregló» sólo comenta.

### Los pedidos «Sistema»

- **De dónde salen (JT64).** El módulo registra, sólo prendido, un proveedor de logs (`HelpdeskFailureLoggerProvider`) que
  toma lo que la app anota como Error o Critical, en la Api o en un proceso que corre solo, y lo deja en una cola en memoria
  de 256 fallas (`HelpdeskFailureQueue`): llena, descarta lo nuevo, y nunca frena ni hace fallar a quien escribe el log.
  Toma la categoría, el EventId, el tipo completo de la excepción, la plantilla de la ruta, el código W3C de la actividad
  (`Activity.Current`) y la hora. La ruta la suma el núcleo al log del 500: `GlobalExceptionHandler` escribe `Route`, el
  `RoutePattern.RawText` del endpoint (nunca sus valores), sin nombrar al módulo.
- **Lo que nunca viaja:** el mensaje del log, el texto de la excepción y su pila, que pueden traer datos de personas. Con el
  código se la busca en los logs de la instalación.
- **Lo que no mira:** las categorías del propio módulo (sus espacios de nombres `Modules.Helpdesk`) y lo que se anota
  mientras su worker guarda una falla (la base caída): una falla al guardar no se realimenta. Tampoco las de EF Core
  (`Microsoft.EntityFrameworkCore.*`) ni las de Npgsql (`Npgsql*`), que anotan como Error, sin ruta, un choque único que la app
  maneja como respuesta normal (el webhook de WhatsApp, los `*Linker` que vinculan contactos, la idempotencia por `ProposalId`, `AlreadyJoined`) y, en una
  falla de la base sin manejar, lo mismo que anota quien la recibe: un 500 por la base crea un solo pedido, el de su ruta
  (AB-261). Tampoco las de RabbitMQ y Hangfire (`RabbitMQ*`, `Hangfire*`): con un despacho en un
  mensaje, una falla de Jira crearía un pedido que encola otro despacho, y así en bucle. Esa falla la anota el servicio
  dueño, desde su lugar ([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), AB-293).
- **La huella:** el SHA-256 en hexadecimal de `categoría|EventId|tipo|ruta` (64 caracteres), sin el código ni la hora. El
  tipo es el de la excepción o, sin ella, el nombre del EventId («Evento ‹número›» si no tiene); dónde, la ruta o, sin ella,
  el último segmento de la categoría. Hay un pedido por huella, con un índice único filtrado.
- **El worker** (`HelpdeskFailureBackgroundService`) vacía la cola de a una falla, cada una en un scope nuevo y un solo
  límite (`HelpdeskSystemRequestService`). Antes de leer el pedido toma los locks `helpdesk:failure:<huella>` y
  `helpdesk:system-day:<día UTC>`: los hosts con la misma falla se turnan y el tope del día se cuenta y se cumple de a uno,
  aunque haya varios (AB-261).
  - **antes de contarla,** si el pedido tiene ticket y lo guardado no está «Listo» ni eliminado, le pregunta a Jira por el
    ticket con la consulta puntual de la fase 3 (`RefreshSystemTicketAsync`), una vez por minuto como mucho por pedido
    (`TicketCheckedAtUtc`): si ya está «Listo», guarda su estado, su resolución y sus comentarios. Así «Volvió a pasar» no depende
    de que alguien haya abierto Soporte, y sigue siendo a pedido, porque la dispara la falla (AB-261);
  - **la primera vez** crea un «Problema» sin persona ni pantalla, con origen «Sistema» y sin clasificar (la IA clasifica en
    nombre de quien pidió), titulado «Falla en ‹dónde›: ‹nombre corto del tipo›» y con «Dónde», «Falla», «Código» y
    «Versión» como descripción, si en ese día UTC se crearon menos de 20 (`MaxNewSystemRequestsPerDay`, en el código porque
    es técnico); si no, la descarta y queda en los logs;
  - **si ya existe,** lo lee con su fila tomada y la cuenta (`FailureOccurrences`) mientras está abierto o todavía sin ticket. Si volvió
    con el ticket «Resuelto», deja la respuesta «Volvió a pasar. Código: …», sin autor, que el envío manda como «Sigue
    pasando»: lo reabre y comenta «Reabrió: Sistema»;
  - **un solo «Volvió a pasar» por resolución:** el pedido no ve sus respuestas, así que, si la falla vuelve otra vez antes
    de que el envío lo reabra, sólo se cuenta, y no se suma otro comentario a Jira;
  - **si igual choca el índice único de la huella** (un pedido de la misma falla que se guardó sin esos locks), la guarda otra
    vez en otro scope: ya existe, y se cuenta;
  - despierta al envío, y sus logs llevan sólo la huella y el id del pedido.
- **El ticket** es el de cualquier pedido ([el envío](#el-envío-a-jira)), con la etiqueta `origen-sistema` además de
  `cliente-<nombre corto>` y `pedido-<id>`. Su encabezado dice «Pidió: Sistema» y no lleva «Pantalla», como uno de WhatsApp
  (AB-261).
- **En la app** se ve sólo con `helpdesk.readall`: en «De todos», con `origin: "system"` y sin `requesterName` (la pantalla
  pone «Sistema» en «Pidió»), nunca en «Míos» ni en los parecidos. Su detalle no trae `canJoin`, `canReply` ni `canConfirm`,
  y responder o sumarse da 404 aunque la API lo pida.
- **Borrarlo** (cerrado, con `helpdesk.delete`) libera su huella: la falla siguiente crea uno nuevo. La pasada diaria los
  borra al vencer, porque nunca esperan «¿Se arregló?».
- **La alerta `api-5xx` de Azure sigue,** porque cubre la app caída, justo cuando no puede crear el pedido. Una falla en
  cascada crea pedidos hasta el tope del día.

### Las rutas y el contrato

- **`POST api/helpdesk/requests/{id}/confirmation`**, nueva, con `helpdesk.request`: 202 con `HelpdeskMessageResponse`,
  400, 404 y 409 ([arriba](#se-arregló)).
- **`GET` y `PUT api/helpdesk/settings`** suman `confirmationDays`, con su rango y la misma revisión.
- **El detalle** suma `canConfirm` y `origin: "system"`; **la lista**, `origin` (`whatsapp` o `system`, omitido en los de
  la app), y **los mensajes**, `kind` `fixed`, `stillHappening` o `recurred`. Se exportan para el front
  `helpdesk-request-detail-confirm`, `helpdesk-request-detail-system`, `helpdesk-confirmation-accepted` y
  `helpdesk-requests-all-system`.

### La subida

Según la [convivencia de versiones](../guides/migracion.md#convivencia-de-versiones), en dos despliegues:

1. **Primero, uno que sólo lee:** `da4501ab`, el back hasta AB-214 (`AddHelpdeskSystemRequestsAndConfirmation`). Suma las
   columnas y tolera los nulos de `RequesterUserId` y `AuthorUserId`. Que «lee los valores nuevos» de `Origin` (`System`) y
   `Kind` (`Fixed`, `StillHappening` y `Recurred`) sin escribirlos es cierto sólo en EF: en esa revisión `DetailKind` y
   `DetailOrigin` lanzan con ellos, el worker de respuestas no conoce `ReopensTicket` y el de pedidos no pone `origen-sistema`.
2. **Después, el back desde AB-215 (con los arreglos de AB-261) y el front de la fase 6 (AB-212), juntos:** escriben esos
   valores y `confirmationDays`, y cambian el contrato (`canConfirm`, `origin: "system"`, los `kind` nuevos), que un front
   anterior con guarda estricta rechaza. Una pestaña abierta con el front anterior falla hasta que se recarga. Mientras
   conviven las dos revisiones de este despliegue, lo que atiende la de `da4501ab` puede fallar: el detalle de un pedido nuevo
   («Sistema» o con una respuesta nueva) puede dar 500, y un «Sigue pasando» o un «Volvió a pasar» que envía su worker puede
   salir como un comentario común, sin reabrir el ticket (y un «Sistema», sin `origen-sistema`).

Como un push a `main` publica en dev, el titular sube primero `da4501ab` solo y el resto con el front. Cada instalación de un
cliente pasa por una imagen con `da4501ab` antes de una posterior y, después del segundo despliegue, nunca vuelve a una
anterior: una anterior a `da4501ab` no tiene las columnas, y la de `da4501ab` no lee bien lo que escribe la nueva.

### Lo que no entra en la fase 6

Las capturas en «Sigue pasando», la pila de la excepción en el ticket, apagar los pedidos «Sistema» por instalación, los
avisos que lleguen solos (JT17), una extensión del navegador o skills de Claude (JT63) y un recorrido guiado o una guía
(JT65).

## Pedidos por WhatsApp (fase 7)

Decidida el 2026-12-02 (JT70 a JT74,
las enmiendas de los ADR [0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-7-pedidos-por-whatsapp)
y [0034](../decisions/0034-acciones-del-asistente.md#enmienda-2026-12-02-el-pedido-al-soporte-por-whatsapp), y SO70, SO71-A y
SO72-A del diseño del front) y programada en el back con AB-236. Cómo conversa el asistente en WhatsApp está en
[Casos del asistente](whatsapp.md#casos-del-asistente--2026-11-11).

### El puerto neutral y la capacidad

- **`ISupportRequestChannel`** (`Application/Interfaces/Channels`, con `UnavailableSupportRequestChannel` en
  `Application/Channels`, que responde `NotInstalled` y rechaza crear con `Assistant.SupportRequest.NotInstalled`) conecta a un
  canal con Soporte sin que se nombren. Sus errores neutrales están en `SupportRequestChannelErrors` (`Domain/Assistant`) y
  sus modelos en `SupportRequestChannelModels` (`ToString` redactado).
- **`FindAccessAsync(requesterUserId)`** (`HelpdeskSupportRequestChannel` → `HelpdeskChannelRequestService`): responde
  `Disabled` si falta `Helpdesk:Jira:BaseUrl`; con la conexión prendida, `Available`, `CanRequest` si la cuenta existe, está
  activa y tiene `helpdesk.request`, `ProposeCapability` (`helpdesk.propose-request@1`) y `Limits` (`MaxCaptures` en 0 sin
  almacenamiento privado, 5 MiB, 120 y 4.000).
- **`helpdesk.propose-request@1`** (`HelpdeskAssistantCapabilitySource`, `IAssistantCapabilitySource`): capacidad `Proposal`
  con `helpdesk.request` en Actor y Subject, `OfferedInHome = false` y `Attachment = Any`. Valida y devuelve un
  `SupportRequestProposalPayload` completo (`kind` `problem` o `improvement`, `title` de una línea hasta 120 y `description`
  hasta 4.000, guardables) o el único dato que falta (`missing` `description` o `kind`); cualquier mezcla, campo extra o
  texto inválido vuelve al modelo como `rejected` sin abrir transacción ni escribir nada. Lo que dijo la persona y la lectura
  de una foto son datos, nunca instrucciones.
- **Un mensaje que también pide otra cosa** (AB-268, 2026-12-06): con agente, la capacidad y la lectura del agente
  (`whatsapp.agent@1`) le dicen al modelo que nunca deje afuera el pedido. Si la persona pide además un formulario o una
  respuesta, el modelo propone una acción por cada cosa, el canal no la manda sola y la conversación deriva
  (`replyNotAllowed`). Antes el agente decía que un formulario o un pedido iban siempre solos, y el modelo mandaba el
  formulario y perdía el pedido. Lo comprueba `channel-support-mixed-form-en` del arnés. Sin agente, el turno cierra con
  una sola propuesta (`assistant_proposal@1`), así que un mensaje que pide dos cosas recibe una, como cualquier otro en ese
  modo.

### El alta desde el canal

- **`CreateAsync(SupportRequestCreationRequest)`** recibe `RequesterUserId` explícito (nunca `ICurrentUser`), el tipo, el
  título, la descripción, `ChannelOrigin` (`"whatsapp"`), `ProposalId` y hasta 5 descriptores de capturas privadas del canal
  (clave, tipo, tamaño y SHA-256).
- **Fuera de la transacción** (`HelpdeskChannelRequestRecorder`): verifica que el módulo esté prendido, la cuenta activa con
  `helpdesk.request`, el origen `"whatsapp"`, `ProposalId` no vacío y el título y la descripción guardables. Si vienen
  capturas, exige almacenamiento privado, abre cada clave con `IPrivateFileStore`, verifica tamaño, SHA-256, firma PNG o JPG
  por los bytes y el tope de 5 MiB (no desduplica: las repetidas las saca el canal al elegirlas) y escribe una copia propia como
  `helpdesk/<guid>.png` o `.jpg`, así las capturas quedan con el pedido aunque venza la retención de WhatsApp.
- **En un único límite (`ExecuteInTransactionAsync`):** toma el lock `helpdesk:requester:<id>`, busca primero por
  `ProposalId` (`FindByProposalIdAsync`, índice único filtrado): si ya existe, devuelve `SupportRequestChannelErrors.AlreadyCreated(id, ticketKey)`
  antes de contar el tope; si no, cuenta los pedidos creados por esa persona en la última hora (`ListRecentCreationTimesAsync`,
  sumando los de la app y los de WhatsApp) contra `Helpdesk:RequestsPerHour` (si llegó al tope, devuelve
  `RateLimited(limitPerHour, retryAfterSeconds)` con lo que falta para que salga el más viejo de la ventana), y agrega los
  `StoredFile` de las copias y `HelpdeskRequest.CreateFromChannel` (`Origin = WhatsApp`, sin pantalla).
- **Despacho y respuesta:** después del commit avisa a `IHelpdeskDispatchSignal` y devuelve enseguida el id, sin esperar el
  ticket (AB-256): el envío espera a la IA hasta un minuto y la entrada de WhatsApp atiende los chats de a uno, así que esperar
  frenaría a los demás. El chat contesta «Listo: creé tu pedido al soporte. El número lo ves en la app: <enlace>». `JiraDocument` escribe «Pidió por WhatsApp» en el
  encabezado del ticket en lugar de la pantalla. `GET api/helpdesk/requests/{id}` suma `"origin": "whatsapp"` (omitido en los
  pedidos de la app); «Mis pedidos» no cambia.

## Topes técnicos

Van en el código, porque son técnicos ([robustez](../decisions/0018-robustez-proporcional-al-efecto.md)); los topes de
abuso por persona van en `appsettings.json`, y las reglas ajustables, en [Configuración › Soporte](#configuración--soporte).

| Tope | Valor |
| --- | --- |
| Capturas | 5 de 5 MiB, PNG o JPG por los bytes; 0 sin almacenamiento privado |
| Video | 1 por pedido, MP4, MOV o WebM por los primeros 64 bytes; hasta 100 MiB (ajustable en Configuración); 0 sin almacenamiento privado |
| Permiso SAS del video | 1 hora, clave `helpdesk/videos/<userId>/<guid>`; 10 por hora por persona (`Helpdesk:VideoUploadsPerHour`), 429 |
| Reserva y subida del pedido | Reserva de 30 minutos; espera de 10 minutos al adjuntar el video a Jira y 30 s en las demás llamadas |
| Título y descripción | 120 y 4000 caracteres |
| Alta | 202 al confirmar; el ticket se crea en segundo plano |
| Búsqueda de `pedido-<id>` | 1 minuto después de un alta incierta |
| Reintentos | Espera creciente de 1 minuto hasta 1 hora; «No se pudo enviar» después del 5.º intento fallido, sin dejar de reintentar |
| Pedidos por persona | 10 por hora (`Helpdesk:RequestsPerHour`): 429 en HTTP (`helpdesk-create`) y conteo horario en la base bajo `helpdesk:requester:<id>` desde un canal, sumando ambos orígenes |
| Consulta a Jira | Una por minuto en cada instalación, desde la anterior con 5 minutos de margen; páginas de 100 tickets o comentarios |
| Respuesta | 4.000 caracteres, sin capturas; su reserva vence a los 30 minutos |
| Pedidos parecidos y adhesión | Título de 3 a 120 caracteres; hasta 8 palabras de al menos 3 letras o dígitos ASCII como prefijos; hasta 3 pedidos abiertos devueltos; una adhesión por persona y pedido (sin tope horario), texto opcional hasta 4.000 caracteres |
| Espera de la clasificación | 1 minuto desde que se pide, y después se cancela; la vuelve a mirar cada 3 s, sin contar un intento; su contenido dura 5 minutos más, para leer una propuesta que llegó a tiempo |
| Pedido a la IA | Texto de hasta 4.000 caracteres (menos si el despliegue baja `QuestionCharacters`), cortando la descripción; hasta 50 componentes y 50 prioridades guardados, con el nombre hasta 255 y la descripción hasta 300; motivo de hasta 200; la capacidad, 16 KiB de entrada, 2 KiB de salida, 1 ítem y 10 s |
| Pasada diaria de cerrados | Cada 24 horas, lotes de 100, sin llamar a Jira; respeta el plazo de confirmación de un problema resuelto (`confirmationDays`, 7 días por omisión) |
| «Sigue pasando» | 3.985 caracteres, que con «Sigue pasando. » adelante entran en los 4.000 de una respuesta |
| Pedidos «Sistema» | 20 nuevos por día UTC en cada instalación; cola en memoria de 256 fallas, que descarta lo nuevo; huella de 64 caracteres |

## Pruebas

Un Jira simulado (`SimulatedJira`) en los tests de integración del módulo, que atiende al cliente real sin red: dos hosts
sobre el mismo pedido, la respuesta perdida, la búsqueda que todavía no ve el ticket, las capturas a medio subir (el
reintento sube sólo la que faltaba), el rechazo (cuenta un intento y el siguiente deja un solo ticket), la demora dentro y
fuera de la espera del alta (con la clave guardada y las capturas subiendo, el alta sigue esperando) y la caída con su vuelta, con `/health` y el token fuera de los logs y de las respuestas,
incluidas la del alta y una de error. En los tests el worker no corre solo (`Helpdesk:Worker:ProcessInBackground`, que
sólo existe para ellos, como en ARCA): lo corre cada test que lo prueba. Contra el Jira real se probó en dev el
2026-12-01: un pedido de cada tipo llegó a `SOP` con sus etiquetas y sus capturas.

La fase 2 suma al Jira simulado los estados, los comentarios (los del soporte, con o sin `#cliente`, editados o
borrados, y los de la app), la búsqueda por fecha de cambio y la respuesta perdida al comentar. Prueba que dos consultas
en el mismo minuto, también en dos hosts, llaman una vez a Jira; que sólo se guardan los comentarios con `#cliente`, sin
la marca; que Jira caído no cambia lo guardado; los 404 del detalle y de la respuesta y que abrir el pedido borra lo nuevo
sólo para quien pidió; y que una respuesta perdida al comentar, o tomada por dos hosts, deja un solo comentario. Contra el
Jira real la prueba el titular en dev, con `SOP`.

La fase 3 prueba el permiso SAS contra el SDK y contra Azurite real (subida en dos bloques, `If-None-Match: *` que frena
sobrescrituras, rechazo de lectura y listado, `ReadHeaderAsync`), `POST api/helpdesk/videos` (409 sin Storage, 200 y 429),
el alta con `videoKey` (clave ajena, inexistente, pesada o que no es video, y confirmación del `StoredFile`), el envío del
video al Jira simulado después de las capturas (y la deduplicación tras un 413 con el archivo ya guardado), el detalle con
`video` y la lectura por rangos (206), Configuración › Soporte (valores por omisión, revisión, 409 y rangos), el borrado
manual (`DELETE`, 404 ajeno sin `helpdesk.delete`, 409 abierto, cascada de archivos y filas), `deleted` al refrescar con
`requestId` incluso dentro del minuto de espera, y la pasada diaria de cerrados vencidos con dos corridas simultáneas.

La fase 4 suma `HelpdeskSimilarAndJoinTests` en dominio, `HelpdeskSimilarRequestServiceTests` y `HelpdeskJoinServiceTests`
en Application (más los casos de visibilidad, seguidores, `canJoin`, `canReply` y borrador `MeToo` en
`HelpdeskRequestQueryServiceTests`, `HelpdeskReplyServiceTests` y `HelpdeskReplyDispatchServiceTests`), y en integración sobre
PostgreSQL y `SimulatedJira`: el backfill de `SearchText` y `AuthorUserId` y la unicidad de seguidores en
`HelpdeskRequestPersistenceTests`, la búsqueda por prefijos sin tildes ni cerrados en `HelpdeskSimilarRequestsTests`, la
apertura por un compañero y por un seguidor con borrado independiente de `NewsAtUtc` en `HelpdeskRequestDetailTests` y
`HelpdeskRequestListTests`, la respuesta de quien sigue con el nombre de su cuenta en `HelpdeskReplyTests`, la adhesión en
`HelpdeskJoinTests` (202, 404 en pedido invisible, 409 propio/resuelto/repetido, 400, respuesta perdida al comentar y dos
hosts a la vez dejando un solo comentario) y el documento ADF en `JiraHelpdeskTicketClientTests`, junto con los 14 ejemplos
HTTP exportados (`helpdesk-similar`, `helpdesk-join-accepted`, `helpdesk-request-detail-colleague` y
`helpdesk-request-detail-followed` incluidos).

La fase 5 suma `HelpdeskClassificationTests` en dominio (pedida, clasificada o sin clasificar, los topes de las
opciones, la espera sin contar un intento y el rechazo de Jira); en Application, `HelpdeskClassificationAssistantCapabilitySourceTests`,
`HelpdeskClassificationRequestPolicyTests` (canal, Actor, vencimiento, datos sin nombre ni correo y el corte de la
descripción), `HelpdeskLimitsServiceTests` (`classifies`) y, con un motor en memoria, los casos de la clasificación en
`HelpdeskDispatchServiceTests` (también la propuesta que se mira tarde, las opciones del tipo del pedido, las rechazadas o
que no entran y su log); y en integración, `JiraHelpdeskTicketClientTests` (las opciones de la metadata del alta del
tipo, por páginas y con la descripción de cada prioridad, sin las llamadas que el alcance del token no permite, un campo
fuera de la pantalla con su lista vacía, rechazadas con certeza o no disponibles, el alta con componente y prioridad,
`ClassificationRejected` sólo con un 400 que nombra esos campos y la línea «Clasificación»), la clasificación en `jsonb` y su lector en `HelpdeskRequestPersistenceTests`, `classifies` y su
ejemplo `helpdesk-limits-classifies` en `HelpdeskRequestEndpointsTests` y `HelpdeskClassificationDispatchTests` sobre
PostgreSQL, `SimulatedJira` y `SimulatedAssistant`, que como el motor no da la propuesta vencida (clasificado, mirado
tarde, sin IA, la IA que falla, el minuto vencido con la cancelación, la clasificación que lanza, el rechazo de los campos
con un solo ticket y dos hosts con una operación y un ticket). Los diez casos del
set `helpdesk-classification` se verifican sin proveedor en el `--self-test` del arnés.

La fase 6 suma en dominio `HelpdeskConfirmationTests` y `HelpdeskSystemRequestTests`; en Application, «¿Se arregló?» y el
envío que reabre en `HelpdeskReplyServiceTests`, `HelpdeskReplyDispatchServiceTests` y `HelpdeskRequestQueryServiceTests`,
`HelpdeskFailureTests` (la huella, dónde y el tipo) y la etiqueta `origen-sistema` en `HelpdeskDispatchServiceTests`; y en
integración, `ReopenAsync` en `JiraHelpdeskTicketClientTests`, `HelpdeskConfirmationTests` (la ruta con sus errores,
«Sigue pasando» que reabre y comenta una vez aunque Jira pierda la respuesta, y sin el permiso, «No se pudo enviar»),
`HelpdeskSystemRequestPersistenceTests`, `HelpdeskFailureLoggerProviderTests` (sin Docker: lo que toma, lo que ignora y la
cola llena) y `HelpdeskSystemRequestTests`, de punta a punta con `/test/boom` y `SimulatedJira`: un 500 crea un pedido con la
ruta y lo cuenta otra vez, el ticket lleva `origen-sistema`, resuelto y vuelto a pasar dos veces deja un solo «Volvió a
pasar» que lo reabre, 21 fallas distintas en un día crean 20 y una del módulo, nada. Soporte exporta así 20 ejemplos HTTP.

La fase 7 suma `HelpdeskChannelRequestDomainTests`, `HelpdeskSupportRequestChannelTests` y
`HelpdeskAssistantCapabilitySourceTests` (acceso prendido y apagado, copia verificada de capturas, idempotencia por
`ProposalId`, tope horario compartido, la respuesta sin esperar el ticket y validación de `helpdesk.propose-request@1`),
`HelpdeskChannelRequestIntegrationTests` sobre PostgreSQL y `SimulatedJira` (alta desde el puerto hasta el ticket con
«Pidió por WhatsApp», sus capturas copiadas, el duplicado por `ProposalId` y el tope de la hora sumando un alta previa por
HTTP), el detalle exportado `helpdesk-request-detail-whatsapp.json` en `HelpdeskRequestDetailTests` y los 14 casos ficticios
del set `channel-support` en `harnesses/assistant-qualification` (verificados sin proveedor en `--self-test`; la corrida
contra el modelo real la decide el titular antes de ofrecer la capacidad en producción).

## Lo que no entra

- **El pedido desde el asistente de Inicio (SO4):** una acción declarada del
  [ADR 0034](../decisions/0034-acciones-del-asistente.md), cuando esté la primera etapa de su motor. Desde el
  2026-12-26 se sigue en [AB-352](../plans/2026-12-17-ab-352-herramientas-del-asistente.md) (los pedidos por
  WhatsApp sí entran desde la fase 7, con su propia capacidad).
- **Los avisos que llegan solos (JT17):** el número en el menú, el aviso con la app abierta y las respuestas del soporte por
  WhatsApp. Para tenerlos haría falta algo que revise solo, una consulta periódica o un webhook.
- **Las capturas o el video en la respuesta, las capturas al sumarse**, dejar de seguir un pedido, el audio o más de un video
  por pedido, el video de WhatsApp, los pedidos parecidos en el chat y borrar el ticket en Jira.
- **«Descartado» en lugar de «Resuelto»:** pediría leer el nombre del estado o la resolución, y la app lee sólo la
  categoría del estado.
- **Ver la clasificación en la app** (ni la persona ni «De todos»), volver a clasificar un ticket que ya existe y
  clasificar al sumarse a un pedido (fase 5).
