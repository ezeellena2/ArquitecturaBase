# Revisión adversarial del back de Soporte (Helpdesk), fases 1 a 7

Fecha: 2026-12-06. Revisor: Antigravity. Alcance: `src/*/Modules/Helpdesk`, las 12 migraciones de Soporte
(`20261130221247_AddHelpdeskRequests` a `20261205170235_AddHelpdeskConfirmationDays`) y la entrada desde WhatsApp
(`ISupportRequestChannel`, `WhatsAppAssistantSupportPolicy`). No se cambió código ni se commiteó.

## Qué se corrió

| Qué | Resultado |
| --- | --- |
| `dotnet build ArquitecturaBase.slnx --artifacts-path .artifacts/antigravity` | Correcto, 0 advertencias. La carpeta se borró al terminar. El restore necesita leer `%APPDATA%\NuGet\NuGet.Config`, que el sandbox no deja: el build se corrió fuera del sandbox con permiso del titular |
| `ArquitecturaBase.Domain.UnitTests` | 1.587, 0 fallidos |
| `ArquitecturaBase.Application.UnitTests` | 7.089, 0 fallidos |
| `ArquitecturaBase.ArchitectureTests` | 252, 0 fallidos |
| Integración (Docker) | No se corrió: no hubo visto bueno de máquina libre |

Resumen: **0 altas, 4 medias y 8 bajas confirmadas; 7 dudosos** (1 alta si se confirma, 1 media y 5 bajas).

## Confirmados

### A1 · media · Abrir un pedido consulta su ticket en Jira y descarta el estado que vuelve

- **Dónde:** [HelpdeskSyncService.cs:124-129](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncService.cs#L124-L129).
- **Regla:** [soporte.md, «Eliminado en Jira» y el borrado, L428-437](../features/soporte.md#eliminado-en-jira-y-el-borrado):
  con `requestId`, «si existe, actualiza su categoría y su fecha de cierre».
- **Escenario:** otra persona tocó «Actualizar» hace 30 s (la consulta global está dentro de su minuto). El soporte pasa
  `SOP-7` a «Listo». Quien pidió abre el pedido: `CheckTicketAsync` responde `Exists(Done, fecha)`, pero el servicio
  devuelve `Result.Success()` sin guardar nada. El pedido sigue «En curso», sin `ClosedAtUtc` ni «¿Se arregló?», y la
  llamada a Jira se gastó (y `TicketCheckedAtUtc` impide repetirla durante un minuto). Si el cambio no aparece en la
  búsqueda de Jira dentro de los 5 minutos de margen de la consulta global, el pedido queda «En curso» hasta que el ticket
  vuelva a cambiar: no se pregunta por él, la pasada diaria no lo borra (no está cerrado) y el plazo de «¿Se arregló?»
  corre sin que nadie lo vea.
- **Evidencia:**
  ```csharp
  return await tickets.CheckTicketAsync(ticketKey, cancellationToken) switch
  {
      HelpdeskTicketPresenceResult.Exists => Result.Success(),
      HelpdeskTicketPresenceResult.NotFound => await steps.MarkDeletedAsync(requestId, cancellationToken),
  ```
  `HelpdeskSyncServiceTests` sólo prueba el 404 (`Refreshing_a_request_whose_ticket_returns_404_…`), nunca `Exists`.
- **Test que lo habría atrapado:** `ArquitecturaBase.Application.UnitTests`, `HelpdeskSyncServiceTests`,
  `Opening_a_request_whose_ticket_exists_saves_its_status_and_closing_date_even_inside_the_minute`. Prepara un pedido
  recibido `SOP-1` en «Por hacer», una consulta global ya hecha en el minuto y el Jira falso con `SOP-1` «Listo» y su
  `statuscategorychangedate`. Positivo: `RefreshAsync(ct, id)` deja `TicketStatus = Done`, `ClosedAtUtc` = la fecha de Jira
  y `NewsAtUtc` marcado. Negativo: con el mismo estado que el guardado, no cambia nada ni marca lo nuevo.
- **Ticket y decisión del titular (2026-12-06, `AB-284`):** resolver. Actualizar categoría y fecha de cierre cuando cambian y,
  si el estado cambió, leer y guardar también los comentarios `#cliente` de ese ticket (nunca llamar a `SyncTicket` con lista
  vacía sin haberlos leído). **Resuelto en `main` (`ab2c18cd`).**

### A2 · media · Lo que Jira rechaza para siempre se reintenta para siempre y nadie lo purga

- **Dónde:**
  - responder un pedido «Eliminado en Jira»: [HelpdeskRequestQueryService.cs:97](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestQueryService.cs#L97)
    (`canReply` no mira `TicketStatus`), [HelpdeskReplyRecorder.cs:32-45](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyRecorder.cs#L32-L45)
    y [HelpdeskReply.cs:103](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskReply.cs#L103) (sólo exige la clave);
  - el rechazo cierto vuelve a la cola: [HelpdeskReplyDispatchService.cs:148-167](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyDispatchService.cs#L148-L167),
    [HelpdeskDispatchService.cs:233-251](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskDispatchService.cs#L233-L251);
  - la purga lo saltea: [HelpdeskRequestRepository.cs:81-91](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Repositories/HelpdeskRequestRepository.cs#L81-L91);
  - un pedido `Failed` no se puede borrar a mano: [HelpdeskRequest.cs:754-763](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L754-L763).
- **Regla:** [premisas, «cada tabla con datos personales nombra quién la purga»](../architecture/premisas-de-la-plantilla.md);
  [soporte.md L443-450](../features/soporte.md#eliminado-en-jira-y-el-borrado) (la pasada diaria) y [`/health`](../features/soporte.md#health)
  («vuelve a Healthy cuando se envía»); [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md): un rechazo es cierto.
- **Escenario:**
  1. El soporte elimina `SOP-9`. Quien pidió abre el pedido, se marca «Eliminado en Jira» y la API le sigue aceptando
     `POST …/replies` (202). Jira responde 404 al comentar: `Rejected`, `RecordFailure`, y desde el 5.º intento «No se pudo
     enviar», para siempre. `/health` queda en Degraded sin arreglo posible. La pasada diaria no borra el pedido porque
     tiene una respuesta sin enviar, así que su nombre, correo, descripción y capturas no se purgan nunca (sólo a mano).
  2. Lo mismo con «Sigue pasando» sin el permiso de transición (documentado como «No se pudo enviar»): la respuesta queda
     sin enviar para siempre y el pedido no se purga.
  3. Un pedido con clave y adjuntos pendientes cuyo ticket se elimina: listar adjuntos da 404, `Failed` para siempre. Como
     `IsClosed` exige `State == Received`, ni la pasada diaria ni `DELETE` (409 `NotClosed`) lo pueden sacar.
- **Evidencia:** `Reply.Refused { StatusCode: 404 }` → `HelpdeskCommentCreateResult.Rejected` → `HelpdeskDispatchOutcome.Failed`
  → `reply.RecordFailure(nowUtc)`, que siempre programa otra vuelta (`Fail`, [HelpdeskReply.cs:281-287](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskReply.cs#L281-L287)).
  `ListExpiredClosedAsync` excluye `reply.State != Sent`, y `ExistsFailedAsync` mira las respuestas `Failed`.
- **Test que lo habría atrapado:** `ArquitecturaBase.Api.IntegrationTests`, `HelpdeskReplyTests`,
  `A_reply_to_a_request_deleted_in_jira_neither_retries_forever_nor_blocks_its_purge`. Prepara un pedido propio con ticket,
  `SimulatedJira.DeleteIssue` y la consulta con `requestId` que lo marca eliminado. Positivo: `POST …/replies` responde 409
  (o, si se acepta, el envío la termina sin reintentar), `/health` vuelve a Healthy y la pasada diaria lo borra al vencer.
  Negativo: con el ticket «Listo» (no eliminado), la respuesta se acepta y llega como comentario.
- **Ticket y decisión del titular (2026-12-06, `AB-285`):** conservar la regla de negocio para fallos de conexión/permisos
  (JT35: reintentan cada hora y dejan `/health` en Degraded sin poder borrarse) y resolver sólo el caso de «Eliminado en Jira»:
  `canReply = false` y `409` al intentar responder/confirmar un pedido eliminado, y frenar los envíos pendientes de pedidos
  marcados «Eliminado en Jira» para que no degraden `/health` ni bloqueen su purga o borrado. **Resuelto en `main` (`f376f630`).**

### A3 · media · Configuración › Soporte sube la revisión aunque no cambie nada

- **Dónde:** [HelpdeskSettings.cs:47-62](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskSettings.cs#L47-L62),
  [HelpdeskSettingsService.cs:29-39](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSettingsService.cs#L29-L39).
- **Regla:** [soporte.md L418](../features/soporte.md#configuración--soporte): «guardar los mismos valores no escribe ni sube
  la revisión».
- **Escenario:** dos administradores abren la pantalla con `revision = 3`. Uno toca «Guardar» sin cambiar nada: queda la
  revisión 4, con `ModifiedAtUtc`/`ModifiedBy` nuevos. El otro guarda un cambio real y recibe 409 por un guardado que no
  cambió nada. Antes del primer guardado, guardar los valores por omisión crea la fila con revisión 1.
- **Evidencia:** `Update` compara sólo la revisión y los rangos y siempre hace `Revision = checked(Revision + 1)`; el servicio
  siempre agrega la fila si no existía. Ningún test de `HelpdeskSettingsTests` ni de `HelpdeskSettingsServiceTests` prueba
  «mismos valores».
- **Test que lo habría atrapado:** `ArquitecturaBase.Domain.UnitTests`, `HelpdeskSettingsTests`,
  `Update_with_the_same_values_keeps_the_revision`. Positivo: con los valores guardados, la revisión no cambia. Negativo:
  con un valor distinto, sube una. En `HelpdeskSettingsServiceTests`, `Saving_the_defaults_before_the_first_save_adds_no_row`.
- **Ticket y decisión del titular (2026-12-06, `AB-286`):** resolver en el back cumpliendo `soporte.md` (con los mismos valores
  no escribir ni subir `Revision`, y sin fila todavía no insertarla). **Resuelto en `main` (`c34bec9f`, `4284deca`).**

### A4 · media · Borrar a mano se lleva una respuesta que todavía no llegó a Jira

- **Dónde:** [HelpdeskRequestDeleteService.cs:32-43](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestDeleteService.cs#L32-L43)
  y [HelpdeskRequest.cs:758-763](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L758-L763), frente a
  la protección de la pasada diaria en [HelpdeskRequestRepository.cs:90-91](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Repositories/HelpdeskRequestRepository.cs#L90-L91).
- **Regla:** [soporte.md L448-449](../features/soporte.md#eliminado-en-jira-y-el-borrado) (AB-261: una respuesta sin enviar
  «se perdería») y [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md) (lo que va afuera no se pierde).
- **Escenario:** Jira está caído o falta el permiso de transición. Quien pidió contesta «Sigue pasando» (202): se guarda
  `ConfirmedAtUtc` y la respuesta queda «Enviando», pero el ticket sigue «Listo» hasta que el envío lo reabra. Alguien con
  `helpdesk.delete` ve el pedido «Resuelto» y lo borra: la cascada se lleva la respuesta, el ticket nunca se reabre y el
  soporte nunca lee que sigue pasando. Lo mismo con cualquier respuesta común pendiente.
- **Evidencia:** `EnsureCanDelete` sólo pide pertenencia o `helpdesk.delete` e `IsClosed`; no mira `HelpdeskReplies`.
- **Test que lo habría atrapado:** `ArquitecturaBase.Api.IntegrationTests`, `HelpdeskRequestDeleteTests`,
  `Deleting_a_closed_request_with_a_reply_not_yet_in_jira_keeps_it`. Prepara un pedido «Resuelto» con una respuesta
  `StillHappening` en `Sending` (`SimulatedJira.Down`). Positivo: `DELETE` responde 409 y la respuesta sigue en la base.
  Negativo: con todas las respuestas `Sent`, 204 y cascada completa.
- **Ticket y decisión del titular (2026-12-06, `AB-287`):** resolver. Rechazar `DELETE` con `409` en pedidos «Resuelto»
  (`Done`) que tengan respuestas sin enviar (`Sending` o `Failed`), pero permitir borrar los «Eliminado en Jira» (`Deleted`).
  **Resuelto en `main` (`f376f630`).**

### A5 · baja · La reserva de una respuesta dura 30 minutos, no 10

- **Dónde:** [HelpdeskReplyDispatchService.cs:98](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyDispatchService.cs#L98)
  usa `HelpdeskDispatchService.LeaseDuration` (30 min).
- **Regla:** [soporte.md, Topes técnicos L830](../features/soporte.md#topes-técnicos) («su reserva vence a los 10 minutos»),
  y L364 y L501.
- **Escenario:** el host se cae con un comentario a medio enviar; el reintento espera 30 minutos en lugar de 10. Sin daño
  más allá de la demora, pero el tope escrito no es el del código.
- **Test que lo habría atrapado:** `ArquitecturaBase.Application.UnitTests`, `HelpdeskReplyDispatchServiceTests`,
  `A_reply_reservation_expires_after_ten_minutes` (positivo: `LeaseExpiresAtUtc = ahora + 10 min`; negativo: la del pedido
  sigue en 30). O se corrige el documento.

### A6 · baja · La búsqueda de la marca de un comentario mira todo el texto, también lo que escribió una persona

- **Dónde:** [JiraHelpdeskTicketClient.cs:304-314](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L304-L314)
  (`comment.Text.Contains(marker)`); los ids de las respuestas salen en el detalle
  ([HelpdeskRequestQueryService.cs:82-90](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestQueryService.cs#L82-L90)).
- **Regla:** [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md) y [soporte.md L365-366](../features/soporte.md#la-respuesta):
  la marca `respuesta-<id>` identifica el comentario propio.
- **Escenario:** la respuesta R1 de quien pidió quedó incierta. Un compañero que sigue el pedido lee `messages[].id` de R1 y
  responde con un texto que contiene `respuesta-<id de R1>`. En el reintento, `FindCommentAsync` encuentra ese comentario y
  R1 queda `Sent` con el id ajeno: nunca llega a Jira. También pasa si el soporte pega la marca en otro comentario antes del
  reintento.
- **Test que lo habría atrapado:** `ArquitecturaBase.Api.IntegrationTests`, `JiraHelpdeskTicketClientTests`,
  `Finding_a_comment_matches_only_its_marker_line`. Positivo: el comentario con «Marca: respuesta-X» en el encabezado se
  encuentra. Negativo: un comentario con marca Y cuyo cuerpo dice «respuesta-X» da `NotFound`.

### A7 · baja · El tope horario por HTTP no cuenta los pedidos de WhatsApp y es por proceso

- **Dónde:** [HelpdeskApiRegistration.cs:36-54](../../src/ArquitecturaBase.Api/Modules/Helpdesk/HelpdeskApiRegistration.cs#L36-L54)
  (ventana fija en memoria) frente a [HelpdeskChannelRequestRecorder.cs:100-109](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskChannelRequestRecorder.cs#L100-L109)
  (cuenta en la base los dos orígenes).
- **Regla:** [soporte.md, Topes técnicos L828](../features/soporte.md#topes-técnicos): 10 pedidos por hora por persona.
- **Escenario:** una persona crea 10 pedidos por WhatsApp y después 10 por la app: el limitador HTTP está en 0 y acepta
  los 10. Al revés no pasa (el canal cuenta los de la app). Con dos réplicas de la Api, cada una deja 10.
- **Test que lo habría atrapado:** `ArquitecturaBase.Api.IntegrationTests`, `HelpdeskChannelRequestIntegrationTests`,
  `An_http_creation_after_ten_channel_requests_in_the_hour_answers_429`. Positivo: 10 por el puerto y el 11.º por HTTP da
  429. Negativo: 9 por el puerto y uno por HTTP da 202.

### A8 · baja · Métodos públicos que devuelven `Result` sin `OperationLog.RunAsync`

- **Dónde:** `ListAsync` y `GetAsync` de [HelpdeskRequestQueryService.cs:31-117](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestQueryService.cs#L31-L117),
  `OpenAsync` de [HelpdeskCaptureService.cs:25-47](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskCaptureService.cs#L25-L47)
  y `PurgeBatchAsync` de [HelpdeskClosedRequestRetentionService.cs:25-52](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskClosedRequestRetentionService.cs#L25-L52).
- **Regla:** [backend.md L84, «Log de la operación»](../architecture/backend.md#validación-guardado-y-errores); el área de
  referencia (`RoleService`, `UserQueryService`) envuelve también las lecturas.
- **Escenario:** un 404 del detalle o de una captura no deja «failed with Helpdesk.Request.NotFound» en los logs, a
  diferencia del resto de las áreas. Ningún test lo exige (`OperationLoggingTests` sólo mira los literales).
- **Test que lo habría atrapado:** `ArquitecturaBase.ArchitectureTests`, `OperationLoggingTests`,
  `Every_public_service_method_returning_a_result_runs_inside_operation_log`. Positivo: marca
  `HelpdeskRequestQueryService.GetAsync`. Negativo: `RoleService.GetRoleAsync` pasa.

### A9 · baja · Escrituras sobre el pedido sin tomar la fila: «lo nuevo» y el estado pueden pisarse

- **Dónde:** [HelpdeskRequestQueryService.cs:132-149](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestQueryService.cs#L132-L149)
  (`MarkSeenAsync` con `GetAsync`, sin lock), [HelpdeskReplyDispatchService.cs:73](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyDispatchService.cs#L73)
  (`MarkReopened`) y [HelpdeskSyncSteps.cs:62-69](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncSteps.cs#L62-L69);
  `HelpdeskRequest` no tiene token de concurrencia ([HelpdeskRequestConfiguration.cs](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Configurations/HelpdeskRequestConfiguration.cs)).
- **Regla:** [soporte.md L332-334 y L483](../features/soporte.md#el-estado-y-lo-nuevo): abrir borra lo nuevo «sólo si coincide
  con lo leído», «salvo que haya llegado otra novedad mientras se abría».
- **Escenario:** el detalle lee `NewsAtUtc = X`; entre su lectura y su `UPDATE` (misma transacción) la consulta a Jira guarda
  `NewsAtUtc = Y`; el detalle compara contra X en memoria y escribe `NULL`: la novedad Y se pierde. Del mismo modo, una
  consulta que leyó el ticket «Listo» antes de que el envío lo reabriera guarda «Listo» después de `MarkReopened` (se
  corrige en la consulta siguiente). La ventana es de milisegundos; la confirmación sí toma la fila antes (AB-261).
- **Test que lo habría atrapado:** `ArquitecturaBase.Application.UnitTests`, `HelpdeskRequestQueryServiceTests`,
  `Opening_a_request_locks_its_row_before_reading_its_news`, como el de la confirmación. Positivo: `LockAsync` antes de
  `GetAsync` en `MarkSeenAsync`. Negativo: sin novedades, no abre límite.

### A10 · baja · El `AGENTS.md` de persistencia dice que `HelpdeskSettings` tiene rangos CHECK y no los tiene

- **Dónde:** [Persistence/AGENTS.md L122](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/AGENTS.md)
  («con rangos CHECK»), frente a [HelpdeskSettingsConfiguration.cs](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Configurations/HelpdeskSettingsConfiguration.cs)
  y [20261203015132_AddHelpdeskSettings.cs:31](../../src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261203015132_AddHelpdeskSettings.cs#L31),
  que sólo tienen `CK_HelpdeskSettings_SingleRow` (`ConfirmationDays` tampoco).
- **Regla:** [instrucciones por carpeta](../guides/instrucciones-por-carpeta.md): el `AGENTS.md` describe lo que hay.
- **Test que lo habría atrapado:** si se quieren los CHECK, `HelpdeskRequestPersistenceTests`,
  `The_settings_row_refuses_values_out_of_range` (positivo: 0 o 101 en `MaxVideoMiB` falla en la base; negativo: 100 entra).
  Si no, corregir el texto.

### A11 · baja · El permiso de subida del video no tiene tope de tamaño

- **Dónde:** [AzureBlobUploadGrantIssuer.cs:66-74](../../src/ArquitecturaBase.Infrastructure/Files/AzureBlobUploadGrantIssuer.cs#L66-L74)
  y [HelpdeskVideoUploadService.cs:24-27](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskVideoUploadService.cs#L24-L27);
  el tope se mira recién en el alta ([HelpdeskRequestRecorder.cs:53-57](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestRecorder.cs#L53-L57)).
- **Regla:** [soporte.md, Topes técnicos L821-822](../features/soporte.md#topes-técnicos) (hasta 100 MiB) y la premisa de
  topes de abuso en `appsettings`.
- **Escenario:** una cuenta con `helpdesk.request` pide 10 permisos por hora y sube a cada clave un blob de cientos de GB
  (un SAS `sp=c` no limita el tamaño). Nunca crea el pedido: los blobs viven hasta la limpieza diaria (más de un día), con
  el costo en la cuenta de Storage del cliente.
- **Test que lo habría atrapado:** si se decide acotarlo, `AzureBlobUploadGrantIntegrationTests`,
  `An_upload_over_the_video_cap_does_not_stay_in_storage` (positivo: un blob de 101 MiB no sobrevive a su verificación;
  negativo: uno de 1 MiB queda). Si se acepta el riesgo, anotarlo en la enmienda de la fase 3.

### A12 · baja · El relleno de `SearchText` no normaliza como la entidad

- **Dónde:** [20261204114930_AddHelpdeskSimilarAndFollowers.cs:94](../../src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261204114930_AddHelpdeskSimilarAndFollowers.cs#L94)
  (`translate` de `áéíóúüñ`) frente a `NormalizeSearchText` ([HelpdeskRequest.cs:1088-1118](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L1088-L1118),
  `FormD` sin ninguna marca).
- **Regla:** [soporte.md L461-464](../features/soporte.md#la-búsqueda-de-parecidos): la migración rellena con el mismo texto
  normalizado.
- **Escenario:** un pedido anterior a la fase 4 titulado «Exportação falla» queda con `exportação` en `SearchText`; buscar
  «exportacao» no lo encuentra, y uno creado después sí.
- **Test que lo habría atrapado:** `HelpdeskRequestPersistenceTests`, `The_backfilled_search_text_equals_the_entity_normalization`
  (positivo: con «ç», «ã», «à», igual a `HelpdeskRequest` creado hoy; negativo: un título ASCII da lo mismo en los dos).

## Dudosos

### D1 · alta si se confirma · Ticket duplicado si la búsqueda de Jira tarda más de un minuto

- **Dónde:** [HelpdeskDispatchService.cs:197-210](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskDispatchService.cs#L197-L210),
  `HelpdeskRequest.SearchDelay` (1 min) y [JiraHelpdeskTicketClient.cs:127-150](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L127-L150).
- **Por qué es dudoso:** después de un alta incierta se busca una sola vez, al minuto; si da `NotFound` se crea otro. La
  búsqueda `search/jql` es de consistencia eventual. Con un retraso mayor a un minuto quedan dos tickets. En el código es
  determinista; lo que no pude medir es cuánto tarda el Jira real. `HelpdeskDispatchTests` prueba sólo `SearchLag = 50 s`.
- **Test:** `HelpdeskDispatchTests`, `A_lost_response_and_a_search_slower_than_its_wait_still_leave_one_ticket`, con
  `SearchLag = 3 min`. Positivo: un solo ticket con `pedido-<id>`. Negativo: con `SearchLag = 50 s`, igual que hoy.

### D2 · media · Un pedido cuyo archivo falta en el Storage queda trabado para siempre

- **Dónde:** [HelpdeskDispatchService.cs:257-265](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskDispatchService.cs#L257-L265)
  (`CaptureMissing` → `Failed` en cada vuelta) y [HelpdeskRequestRecorder.cs:40-63](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskRequestRecorder.cs#L40-L63)
  (la clave del video se acepta sin importar cuándo se subió).
- **Por qué es dudoso:** hace falta que el objeto desaparezca: la limpieza diaria lo borra entre la validación del alta y el
  commit (un video subido hace más de un día), o una restauración del Storage. Si pasa, el pedido queda `Failed` con
  `/health` en Degraded, sin purga ni `DELETE` posibles (A2).
- **Test:** `HelpdeskDispatchTests`, `A_request_whose_capture_is_missing_from_storage_does_not_retry_forever`. Positivo:
  borrar el blob de una captura; el envío termina sin trabarlo. Negativo: con el blob, «Recibido».

### D3 · baja · Un 413 permanente vuelve a subir el video cada hora

- **Dónde:** `AttachFileAsync` y `RetryDelay` (máximo una hora). Si Jira rechaza el tamaño (o el sitio llenó su espacio), cada
  intento sube hasta 100 MiB del Storage a Jira, para siempre. Depende del plan y de los límites del Jira real.
- **Test:** `HelpdeskDispatchTests`, `An_attachment_jira_refuses_by_size_is_not_uploaded_every_hour` (positivo: 413 sin
  guardar dos veces seguidas no repite la subida sin límite; negativo: un 503 sí reintenta).

### D4 · baja · Una página repetida en la búsqueda tira la consulta con un 500

- **Dónde:** [HelpdeskSyncSteps.cs:63](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncSteps.cs#L63)
  (`ToDictionary`). Si `search/jql` con `nextPageToken` devuelve la misma clave en dos páginas, lanza: 500 sin
  `Helpdesk.Sync.JiraUnavailable`, un pedido «Sistema» por el log del 500 y la fila de la consulta empezada sin cerrar. No
  sé si Jira repite claves al paginar mientras cambian los tickets.
- **Test:** `HelpdeskSyncServiceTests`, `A_ticket_listed_twice_is_applied_once` (positivo: dos veces `SOP-1`, un solo
  `SyncTicket`; negativo: claves distintas, las dos).

### D5 · baja · Para AB-275: una consulta cortada deja la fila como si hubiera salido bien

- **Dónde:** [HelpdeskSyncService.cs:40-55](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncService.cs#L40-L55).
  Si el pedido HTTP se cancela (la persona se va) o el host cae entre `ReserveAsync` y `SaveAsync`/`FailAsync`,
  `QueriedAtUtc` queda puesto y `LastQueryFailed` en falso: durante ese minuto los demás reciben 204 sin consultar. La vuelta
  siguiente sí mira desde la última guardada. Lo anoto para AB-275.

### D6 · baja · La pasada diaria puede llevarse una respuesta que entra en el mismo momento

- **Dónde:** [HelpdeskRequestRepository.cs:75-96](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Repositories/HelpdeskRequestRepository.cs#L75-L96)
  (lee sin tomar las filas) y [HelpdeskReplyRecorder.cs:32](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyRecorder.cs#L32)
  (agrega sin lock). Si la respuesta se confirma entre la lectura de la pasada y su `DELETE`, la cascada la borra después de
  responder 202. Ventana chica, una vez por día. Test con dos scopes coordinados en `HelpdeskClosedRequestRetentionTests`.

### D7 · baja · `POST refresh` no tiene tope por persona y la cuenta de Jira es de todas las instalaciones

- **Dónde:** [HelpdeskRequestsController.cs:104-109](../../src/ArquitecturaBase.Api/Modules/Helpdesk/Controllers/HelpdeskRequestsController.cs#L104-L109).
  Con `requestId` distintos (los propios, los abiertos que da `requests/similar`), una persona provoca una llamada a Jira
  por pedido y por minuto. Con una sola cuenta para todas las instalaciones (JT14), un 429 de Jira afectaría a los demás
  clientes. Depende de los límites reales de Jira.

## Revisado y bien

- **Alta del ticket:** reserva con `FOR NO KEY UPDATE SKIP LOCKED` y dueño nuevo por reserva; la reserva vencida cuenta como
  incierta sin clave y como fallo con clave; la clave se guarda en su límite aunque venza la reserva; `TicketKey` único
  filtrado; búsqueda rechazada = incierta; 408/429/5xx/timeout/red = incierto, otro 4xx = rechazo; `ClassificationRejected`
  sólo con un 400 que nombra únicamente esos campos.
- **Adjuntos:** se listan antes de subir, nombres estables, sin repetir tras 413/504 con el archivo guardado; streaming sin
  cargar el video; timeout de 10 min; reserva de 30 min mayor que el peor caso.
- **Comentarios y reabrir:** búsqueda de la marca antes de reintentar; `ReopenAsync` lee la categoría antes de mover; la
  lista vacía es rechazo; `MarkSent` y `MarkReopened` como hechos; dos hosts no comentan dos veces.
- **Clasificación:** «pedida» se guarda antes de `SubmitAsync`; mismo id al repetir; cada paso comprueba la reserva propia;
  minuto de espera con cancelación; una excepción confirma el intento como fallido; el texto a la IA no lleva nombre, correo,
  versión ni último error.
- **Consulta a Jira:** una por minuto con `FOR UPDATE` en la fila única; tres límites sin HTTP adentro; la más vieja no pisa
  a la nueva; sólo salen los comentarios `#cliente`.
- **Pedidos «Sistema»:** locks de huella y día antes de leer, tope de 20, índice único filtrado, reintento ante 23505,
  `IgnoreCurrentFlow`, categorías del módulo/EF/Npgsql ignoradas, sin mensaje ni pila.
- **Permisos y visibilidad:** cada ruta con `[HasPermission]` (`helpdesk.request` o `settings.manage`); 404 para lo que no
  se ve (detalle, capturas por `fileId` del mismo pedido, respuesta, adhesión, confirmación, borrado); `scope=all` 403 sin
  `readall`; «Sistema» sólo con `readall` y nunca en «Míos» ni en parecidos; `Includes` delete → readall → request.
- **Video:** clave armada por el servidor; dueño verificado con `TryParseVideoKey`; clave ya usada rechazada; tamaño y tipo
  por los primeros 64 bytes; SAS `sp=c` y `spr=https` en Azure; `ToString` del permiso sin la URL.
- **WhatsApp:** `RequesterUserId` explícito del vínculo vigente (H20), cuenta activa con `helpdesk.request` en el puerto y
  en la capacidad, `ProposalId` idempotente con el dueño comprobado, copia verificada (tamaño, SHA-256, firma, 5 MiB) y
  tope horario en la base bajo `helpdesk:requester:<id>`.
- **Secretos y logs:** cliente sin loggers, resiliencia ni redirecciones; ni resultados ni excepciones llevan el token;
  `ToString` de opciones, `JiraConnection`, contratos HTTP y modelos redactados; `/health` sin datos; los `[LoggerMessage]`
  del módulo llevan sólo ids, claves, códigos, nombres de archivo, huellas y tipos de excepción.
- **Datos:** FK en cascada de capturas, comentarios, seguidores y respuestas; `Restrict` hacia `StoredFile`; el borrado y la
  pasada diaria borran también los `StoredFile`; `Down` con guarda en las migraciones de origen, sistema y caso de WhatsApp;
  valores por omisión coherentes con la convivencia (`Origin`, `ClassificationState`, `FailureOccurrences`, `ConfirmationDays`).
- **Topes técnicos:** todos los de la tabla están en el código con su valor, salvo la reserva de la respuesta (A5) y el
  tope por persona por HTTP (A7).
- **Configuración › Soporte:** lock `helpdesk:settings`, `Revision` como token de concurrencia, 409 con revisión vieja y
  rangos validados (salvo A3).

## No pude revisar

- La integración con Docker (PostgreSQL, Azurite, `SimulatedJira`): no hubo visto bueno de máquina libre. D1, D2, D4 y D6
  necesitan esas pruebas.
- El comportamiento del Jira real (retraso de la búsqueda, paginación, límites de tamaño y de pedidos) y de Azure real.
- El motor de IA por dentro (cuotas, cómo reconoce un id repetido) y el módulo de WhatsApp más allá de
  `WhatsAppAssistantSupportPolicy`.
- El front: si oculta «Responder» en un pedido «Eliminado en Jira» no cambia A2, porque la API lo acepta.
