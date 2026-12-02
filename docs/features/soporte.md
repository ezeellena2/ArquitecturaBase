# Soporte: los pedidos al soporte de la app

Regla de la fase 1, «El pedido», programada en el back (AB-124, probado en dev el 2026-12-01) y en el front (AB-125,
2026-12-02); falta sólo la prueba a mano del titular en dev. Y de la fase 2, «Ver la respuesta»
([abajo](#ver-la-respuesta-fase-2)), programada en el back (AB-173) y en el front (AB-174) el 2026-12-02; falta sólo la
prueba a mano del titular en dev. Una persona de la empresa le cuenta un problema o le pide una mejora al soporte de quien
provee la app, desde la sección «Soporte». Cada pedido se guarda en la base de la instalación y termina siendo un ticket
en el Jira del proveedor, con la etiqueta de la instalación; lo que el soporte le contesta vuelve a la app cuando la
persona entra a «Soporte», y ella le responde desde ahí. Las decisiones están en el
[ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md); el alcance y las fases, en
[G.0](../plans/integraciones/estudio-2026-10-22.md#g0-el-soporte-de-la-app-2026-11-29); las pantallas, en el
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
  de HTTP, como el de ARCA. No hay un puerto neutral de tickets ni un módulo `Integrations`: el motor de formularios no
  usa Soporte.

## Permisos

Los suma `HelpdeskPermissions` con `IPermissionCatalogSource`, y están en el catálogo mientras el módulo esté instalado,
con la conexión prendida o no:

| Permiso | Texto | Qué deja |
| --- | --- | --- |
| `helpdesk.request` | «Pedir ayuda al soporte» | Enviar pedidos, ver y abrir los propios, responderlos, consultar al soporte y leer los topes |
| `helpdesk.readall` | «Ver los pedidos de la empresa» | Además, la lista «De todos», con quién pidió cada uno, y abrir los pedidos ajenos, sin responderlos ni borrar lo nuevo. Incluye `helpdesk.request` (`Includes`, [administración](administracion.md)) |

Todas las rutas piden `helpdesk.request`. La lista con `scope=all` sin `helpdesk.readall` responde 403, y un pedido ajeno
sin `helpdesk.readall`, 404. Sin `helpdesk.request`, «Soporte» no aparece en el menú.

## La conexión, por despliegue

No hay pantalla de configuración ni nada en la base: el cliente no la ve ni la cambia. La cargan las variables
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
- **Una sola cuenta de Jira** para todas las instalaciones, propia del soporte y nunca la de una persona, con permisos
  sólo para ver, crear, comentar y adjuntar en el proyecto de soporte. Es una cuenta de servicio de Atlassian
  (`PedidosDeSoporte`, desde el 2026-12-01): no ocupa un asiento ni entra a la pantalla, y su token, con sólo
  `read:jira-work` y `write:jira-work`, vence al año. Esos cuatro permisos se los da el esquema propio de `SOP`
  («Soporte (SOP)»), y los demás espacios del sitio son privados, así no los ve
  ([las variables](../guides/despliegue.md#soporte-las-variables-de-jira)). El token no sale del servidor: ni en logs,
  ni en respuestas, ni en el ticket.

## El pedido

`HelpdeskRequest` se guarda en la base de la instalación con `ExecuteInTransactionAsync`, en un solo límite, en la
tabla `HelpdeskRequests`, y sus capturas en `HelpdeskRequestAttachments` (el archivo y su orden). Los topes del título,
la descripción y las capturas son constantes de la entidad.

| Dato | De dónde sale | Regla |
| --- | --- | --- |
| Tipo | La persona | «Problema» (`problem`) o «Mejora» (`improvement`). En Jira, un problema va como «Error» y una mejora como «Tarea» |
| Título | La persona | Obligatorio, hasta 120 caracteres, en una sola línea y sin caracteres que Postgres no guarda (el nulo, medio emoji). Es el resumen del ticket, y Jira no acepta saltos de línea ahí |
| Descripción | La persona | Obligatoria, hasta 4.000 caracteres, sin caracteres que Postgres no guarda. Puede tener varias líneas |
| Capturas | La persona | Hasta 5 de 5 MiB cada una, PNG o JPG detectados por los bytes, no por el nombre ni el tipo declarado. La misma no va dos veces |
| Pantalla | El front | La anterior a Soporte: su nombre y su dirección, sin lo que sigue al `?` ni al `#`. Validada por su forma |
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

- **`GET api/helpdesk/limits`** le da al diálogo lo que necesita antes de enviar: cuántas capturas y de qué tamaño (0 sin
  almacenamiento privado), los tipos admitidos, los largos del título y la descripción, y la versión
  (`maxCaptures`, `maxCaptureBytes`, `acceptedTypes`, `maxTitleLength`, `maxDescriptionLength` y `version`).
- **El validador del alta** (`CreateHelpdeskRequestRequestValidator`) revisa antes de subir nada lo obligatorio y los
  largos, que el título, la descripción y la pantalla no traigan caracteres que Postgres no guarda (`StorableText`), que
  el título no traiga caracteres de control (un salto de línea, una tabulación), que la pantalla sea una ruta de la app (empieza con una sola `/`, sin `?`, `#`, espacios ni caracteres de control), que el último
  error tenga la forma W3C del `traceId` (`00-<32 hex>-<16 hex>-<2 hex>`) y las capturas: cuántas, su tamaño, su tipo por
  los bytes y que no se repita la misma. Sin almacenamiento privado, una captura la rechaza el servicio, que es quien
  sabe si la instalación puede guardarla. Cada error va en su campo (`files` para las capturas), con 400.
- **El tope por persona** es una política de rate limit por actor sobre el alta (`helpdesk-create`, con
  `HelpdeskRateLimitOptions`, como ARCA): 10 pedidos por hora, en `Helpdesk:RequestsPerHour` de `appsettings.json`,
  porque es un límite de abuso. Cuenta también las altas rechazadas. Pasado, responde 429 con `Retry-After`
  y `retryAfter`, y el diálogo apaga «Enviar» con la espera.

## El envío a Jira

El ticket se crea fuera de la transacción del alta y sin duplicarse
([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)). La fila del pedido es su cola; no se usa
`QueuedDeliveries`, que vence al día y no reintenta lo reservado.

1. **El aviso y la espera.** El alta guarda en su único límite, despierta al worker del módulo con un aviso en memoria,
   como `IWhatsAppInboundSignal`, y espera hasta 5 segundos leyendo la fila. Responde 202 con el pedido
   (`ToAcceptedResult`, sin `Location`): «Recibido» con su número si el ticket y sus capturas ya llegaron, o «Enviando»
   (con el número si el ticket ya existe y faltan capturas). La clave sola no corta la espera. El worker
   (`HelpdeskDispatchBackgroundService`) despierta con el aviso o con su revisión periódica, cada 30 segundos (en el
   código), que encuentra lo que el aviso no despertó (otro host, un reinicio). En cada vuelta intenta una vez cada pedido vencido, hasta que no quede uno nuevo, y
   un pedido que falla no frena a los demás. Corta con el host y existe sólo con la conexión prendida.
2. **La reserva, el efecto y la confirmación**, cada uno en un scope nuevo, como los workers de ARCA y Formularios. La
   reserva pone dueño y vencimiento en la fila; el HTTP corre sin transacción; la confirmación guarda el resultado sólo si
   la reserva sigue siendo suya. Dos hosts nunca envían el mismo pedido a la vez. Una reserva vencida es un intento que
   quedó a medias: el host pudo crear el ticket y caerse antes de guardar la clave. Por eso la reserva siguiente no la
   toma: sin clave la registra como un alta incierta y con clave, como un fallo; cuenta el intento, programa la próxima
   vuelta y la suelta. Pasada la espera, se toma y, si quedó incierta, se busca antes de crear. Un pedido que tira el
   host en cada intento llega así a «No se pudo enviar». Como la reserva cambia el pedido aunque no lo tome, ese paso
   guarda con `CommitPolicy.OnAnyResult`. Lo hace `HelpdeskDispatchService`: la reserva toma la fila con
   `FOR NO KEY UPDATE SKIP LOCKED` (sin lock nombrado ni columnas nuevas) y pone un dueño nuevo en cada reserva, nunca el
   id del host, así el resultado tardío de una reserva anterior del mismo host no cuenta. Vence a los 10 minutos, más que
   el peor caso del efecto (8 llamadas de 30 s). La clave del ticket se guarda en su propio límite apenas existe, aunque
   la reserva haya vencido, porque el ticket ya está; el resultado final (recibido, incierto o fallido) sólo con la
   reserva propia. Con la conexión apagada no reserva nada.
3. **El ticket** lleva, en el proyecto y el tipo de la configuración, el título como resumen y las etiquetas
   `cliente-<nombre corto>` y `pedido-<id>` (el id del pedido). Arriba de la descripción va quién lo pidió (nombre y
   correo), la pantalla, la versión y el último error. Su clave (`SOP-132`) y su número entero se guardan apenas existe.
4. **La respuesta perdida.** 408, 429, 5xx, timeout y las fallas de red dejan el alta incierta; el resto de los 4xx son
   un rechazo, que es cierto: no hay ticket. Después de un alta incierta, el intento siguiente espera 1 minuto, porque la
   búsqueda de Jira tarda en ver lo recién creado, y busca `labels = "pedido-<id>"` antes de crear otro. Si lo encuentra,
   guarda su clave.
5. **Las capturas** suben después, como adjuntos del ticket, cada una con un nombre estable que sale de su orden y su
   archivo (`captura-<orden desde 1>-<id del StoredFile>.png` o `.jpg`), leídas con `IPrivateFileStore`. Un reintento lee
   los adjuntos del ticket y sube sólo los que faltan: no se repiten. Una falla al listar o subir es un fallo, que no
   pierde la clave.
6. **Los reintentos.** Lo que falla, incierto o rechazado, se reintenta con una espera creciente de 1 minuto hasta 1 hora.
   Después del 5.º intento fallido el pedido se ve «No se pudo enviar», y se sigue intentando: cuando se arregla la
   conexión, se reenvía solo. Un intento incierto cuenta como fallido y espera, por lo menos, la búsqueda; un fallo posterior
   no borra lo incierto, que sólo se limpia al guardar la clave del ticket.

Las llamadas a Jira son `POST /rest/api/3/issue`, `POST /rest/api/3/search/jql`,
`GET /rest/api/3/issue/{key}?fields=attachment` y `POST /rest/api/3/issue/{key}/attachments`, con el correo y el token
de la cuenta. El cliente (`IHelpdeskTicketClient`) espera 30 s por llamada, devuelve el resultado sin excepciones y no
lleva el token en nada; una búsqueda rechazada cuenta como incierta, porque no asegura que no haya ticket.

### Los estados del envío

| Estado | Valor | Cuándo |
| --- | --- | --- |
| «Enviando» | `sending` | Falta el ticket o alguna captura, y van menos de 5 intentos fallidos |
| «Recibido» | `received` | El ticket y todas sus capturas están en Jira |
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
| `POST api/helpdesk/requests` | `helpdesk.request` | El alta, con el tope por persona; responde 202 con el pedido (`ToAcceptedResult`) |
| `GET api/helpdesk/limits` | `helpdesk.request` | Los topes y la versión para el diálogo |
| `POST api/helpdesk/refresh` | `helpdesk.request` | La consulta a Jira, a pedido (fase 2): 204, o 500 con `Helpdesk.Sync.JiraUnavailable` |
| `GET api/helpdesk/requests/{id}` | `helpdesk.request` (y `helpdesk.readall` para uno ajeno) | El pedido con su conversación (fase 2) |
| `GET api/helpdesk/requests/{id}/captures/{fileId}` | Como el detalle | Una captura del pedido |
| `POST api/helpdesk/requests/{id}/replies` | `helpdesk.request`, sólo quien pidió | La respuesta; 202 con la respuesta «Enviando» (fase 2) |

El alta responde 202 con `ToAcceptedResult`, con el pedido en el cuerpo y sin `Location`: el ticket de Jira se crea
después, en segundo plano, como el código de ingreso, la invitación o el robot de ARCA. No es 201 porque `ToCreatedResult`
pide una ruta de detalle, que no existía en la fase 1; la fase 2 la suma sin cambiar el alta. Su respuesta (`HelpdeskRequestResponse`) trae el id, la clave del
ticket o nada, el tipo, el título, la fecha de envío y el estado del envío, y el OpenAPI declara el 202 con ese esquema.

La lista lee sólo la base de la instalación (nunca Jira) y usa `PagedRequest` con `SortableFields`:

- **`search`:** busca en los títulos, sin distinguir mayúsculas y con `%` y `_` como texto (`ILIKE` escapado).
- **`type`:** `problem` o `improvement`. **`state`:** `sending`, `received`, `inProgress`, `resolved` o `failed`, el estado
  que se ve ([abajo](#el-estado-y-lo-nuevo)).
- **`scope`:** `mine` (por omisión) o `all`, que pide `helpdesk.readall` y suma quién pidió cada uno.
- **`sort`, `page` y `pageSize`:** como el resto de los listados; por omisión, `-createdAtUtc`, con `Id` como desempate.

Cada fila (`HelpdeskRequestListItemResponse`) trae el id, la clave del ticket (o nada mientras no existe), el tipo, el
título, la fecha de envío (`createdAtUtc`), el estado que se ve y si tiene algo nuevo para quien lista (`hasNews`, sólo
en los propios, también con «De todos»); quién lo pidió (`requesterName`) va sólo con `scope=all`.
Un filtro o un orden desconocido, o una página fuera de rango, responden 400 con el campo; `scope=all` sin
`helpdesk.readall` (o lo que lo incluye), 403 con `Helpdesk.Request.ReadAllForbidden`. Los órdenes son los del diseño:

| Campo | Orden |
| --- | --- |
| `ticketNumber` | Por el número entero del ticket (SOP-99 antes que SOP-100); los que no tienen, al final |
| `createdAtUtc` | Por la fecha de envío. Es el orden por omisión, el más reciente primero |
| `type` | «Mejora» antes que «Problema», que es alfabético en los dos idiomas |
| `title` | Por el texto |
| `requesterName` | Por el nombre de quien pidió, la copia guardada en la fila al crear |
| `state` | Enviando, Recibido, En curso, Resuelto, No se pudo enviar |

## Ver la respuesta (fase 2)

Decidida el 2026-12-02 (JT16 y JT17 de [G.0](../plans/integraciones/estudio-2026-10-22.md#g0-el-soporte-de-la-app-2026-11-29),
la [enmienda del ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md#enmienda-2026-12-02-la-fase-2-ver-la-respuesta)
y SO6-A, SO7-A y SO8 del diseño del front) y programada en el back con AB-173. No hay webhook, consulta periódica ni avisos
que lleguen solos: la app consulta a Jira cuando alguien entra a «Soporte», abre un pedido o toca «Actualizar».

### La consulta a Jira

- **`POST api/helpdesk/refresh`** la pide la pantalla. Como mucho hace **una consulta por minuto en cada instalación**,
  también con varios hosts: la fila única `HelpdeskSyncs` se toma (`FOR UPDATE`) para empezarla, y quien llega dentro del
  minuto usa lo guardado sin llamar a Jira. Responde 204; si Jira falla, 500 con `Helpdesk.Sync.JiraUnavailable` («No
  pudimos consultar al soporte: lo que ves puede no estar al día.») y **lo guardado no cambia**. Dentro del minuto de una
  consulta fallida responde el mismo error.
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

Lo nuevo es de quien pidió: la lista lo marca (`hasNews`) sólo en sus pedidos, y **abrir el pedido lo borra**, salvo
que haya llegado otra novedad mientras se abría. Quien ve «De todos» abre los ajenos sin borrarles lo nuevo y sin
responder. El alta (202) sigue con los estados del envío.

**Compatible con el front de la fase 1** ([ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md)): un push de
cualquiera de los dos repos publica `main` en dev, y ese front lee la lista con una guarda estricta. Por eso `hasNews`
sólo va en el JSON cuando es verdadero, y los estados nuevos sólo aparecen después de una consulta, que ese front no
pide.

### El detalle

`GET api/helpdesk/requests/{id}` (`HelpdeskRequestDetailResponse`): el id, la clave, el tipo, el título, la fecha de
envío, el estado que se ve, quién pidió, si es de quien lo abre (`isMine`), la descripción, las capturas (`captures`,
con el id del archivo y su tipo, que se abren con `GET api/helpdesk/requests/{id}/captures/{fileId}`) y la conversación
(`messages`): los comentarios del soporte (`author` `support`) y las respuestas (`author` `requester`, con `state`
`sending`, `sent` o `failed`), por fecha. No existe, o es ajeno sin `helpdesk.readall`: 404 con
`Helpdesk.Request.NotFound`.

### La respuesta

- **`POST api/helpdesk/requests/{id}/replies`** con `{ "text": "…" }`: sólo quien pidió (si no, 404) y con el ticket ya
  creado (si no, 409 con `Helpdesk.Reply.TicketMissing`); el texto, obligatorio, hasta 4.000 caracteres y guardable (400
  en `text`). Se guarda en `HelpdeskReplies`, despierta al worker y responde 202 con la respuesta «Enviando». Sin capturas.
- **El envío** lo hace el worker del pedido, con la misma cola ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)):
  la reserva con dueño y vencimiento (10 minutos, como el pedido), el comentario sin transacción y la confirmación. El comentario lleva
  arriba quién respondió y la marca `respuesta-<id>`; si el alta quedó incierta, el intento siguiente lee los comentarios
  del ticket y la busca antes de comentar otra vez. El id del comentario se guarda aunque la reserva haya vencido, porque
  el comentario existe. Lo que falla espera como el pedido y desde el 5.º intento se ve «No se pudo enviar», sin dejar de
  reintentar; `/health` queda en Degraded también con una respuesta así.

## Topes técnicos

Van en el código, porque son técnicos ([robustez](../decisions/0018-robustez-proporcional-al-efecto.md)); sólo el tope
por persona va en `appsettings.json`.

| Tope | Valor |
| --- | --- |
| Capturas | 5 de 5 MiB, PNG o JPG por los bytes; 0 sin almacenamiento privado |
| Título y descripción | 120 y 4000 caracteres |
| Espera del alta | 5 segundos |
| Búsqueda de `pedido-<id>` | 1 minuto después de un alta incierta |
| Reintentos | Espera creciente de 1 minuto hasta 1 hora; «No se pudo enviar» después del 5.º intento fallido, sin dejar de reintentar |
| Pedidos por persona | 10 por hora (`Helpdesk:RequestsPerHour`), 429 |
| Consulta a Jira | Una por minuto en cada instalación, desde la anterior con 5 minutos de margen; páginas de 100 tickets o comentarios |
| Respuesta | 4.000 caracteres, sin capturas; su reserva vence a los 10 minutos |

## Pruebas

Un Jira simulado (`SimulatedJira`) en los tests de integración del módulo, que atiende al cliente real sin red: dos hosts
sobre el mismo pedido, la respuesta perdida, la búsqueda que todavía no ve el ticket, las capturas a medio subir (el
reintento sube sólo la que faltaba), el rechazo (cuenta un intento y el siguiente deja un solo ticket), la demora dentro y
fuera de la espera del alta (con la clave guardada y las capturas subiendo, el alta sigue esperando) y la caída con su vuelta, con `/health` y el token fuera de los logs y de las respuestas,
incluidas la del alta y una de error. En los tests el worker no corre solo (`Helpdesk:Worker:ProcessInBackground`, que
sólo existe para ellos, como en ARCA): lo corre cada test que lo prueba. Contra el Jira real se probó en dev el
2026-12-01: un pedido de cada tipo llegó a `SOP` con sus etiquetas y sus capturas
([G.0](../plans/integraciones/estudio-2026-10-22.md#g0-el-soporte-de-la-app-2026-11-29)).

La fase 2 suma al Jira simulado los estados, los comentarios (los del soporte, con o sin `#cliente`, editados o
borrados, y los de la app), la búsqueda por fecha de cambio y la respuesta perdida al comentar. Prueba que dos consultas
en el mismo minuto, también en dos hosts, llaman una vez a Jira; que sólo se guardan los comentarios con `#cliente`, sin
la marca; que Jira caído no cambia lo guardado; los 404 del detalle y de la respuesta y que abrir el pedido borra lo nuevo
sólo para quien pidió; y que una respuesta perdida al comentar, o tomada por dos hosts, deja un solo comentario. Contra el
Jira real la prueba el titular en dev, con `SOP`.

## Lo que no entra

- **El pedido desde el asistente (SO4):** una acción declarada del
  [ADR 0034](../decisions/0034-acciones-del-asistente.md), cuando esté la primera etapa de su motor.
- **Los avisos que llegan solos (JT17):** el número en el menú, el aviso con la app abierta y WhatsApp. Para tenerlos
  haría falta algo que revise solo, una consulta periódica o un webhook.
- **Las capturas en la respuesta** y responder por WhatsApp.
- **Video y «Grabar la pantalla»** (fase 3), **pedidos parecidos** (fase 4) y **la clasificación con IA** (fase 5).
- **«Reportar el problema»** desde un error en pantalla y el cierre con la confirmación de la persona (fase 6).
