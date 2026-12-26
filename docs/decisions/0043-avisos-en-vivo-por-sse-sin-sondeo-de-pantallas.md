# ADR 0043: avisos en vivo por SSE, sin sondeo de pantallas

## Estado

**Aceptada**, 2026-12-08, por el titular, con las respuestas de la revisión de ese día (`AB-305`). Rige por los cortes
`LV1` a `LV5` de [su diseño](../reviews/2026-12-08-antigravity-avisos-en-vivo.md#4-cortes-de-implementacion-lv1-a-lv5).
Al 2026-12-26 quedan cinco consultas transitorias (dos de `LV2` y tres de `LV4`), que preguntan sólo mientras algo está en
curso: cada una se pasa al aviso cuando se toque su pantalla.
Mantiene el [ADR 0036](0036-soporte-como-modulo-opcional.md) (Soporte sigue consultando comentarios externos de Jira al
abrir `/soporte` o pulsar «Actualizar»).

## Contexto

Con el [ADR 0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), ningún proceso de fondo del servidor le
pregunta a la base con esperas fijas. Del lado del navegador quedaban 14 puntos de sondeo HTTP periódico (`refetchInterval`
en TanStack Query y lazos imperativos con `setInterval` o `while + setTimeout`): la bandeja, el hilo y la sugerencia
Manual del chat de WhatsApp, los pedidos en envío de Soporte, los turnos del asistente en Inicio y editores, la lectura de
documentos y planillas, el robot de delegación de ARCA y las acciones asíncronas de una respuesta.

Ese sondeo genera consultas SQL constantes aunque no haya novedades, multiplica carga por cada pestaña abierta y agrega
demora artificial entre el commit del servidor y lo que ve la persona.

## Decisión

1. **Premisa en toda la plantilla:** una pantalla no pregunta por las dudas; quien guarda la novedad avisa.
2. **Un único canal SSE por sesión autenticada:** `GET /api/live-notices`, expuesto desde `LiveNoticesController` con
   `[Authorize]`, `[LongLivedStream]` (exento del semáforo de pedidos cortos de `GlobalRequestLimits`) y
   `TypedResults.ServerSentEvents` de ASP.NET Core 10.
   - Sin sesión responde `401`; si la cuenta ya no está activa, `404`; si se supera el tope global de la instalación
     (`LiveNotices:MaxConnectionsTotal`, 200 por defecto), `429` con `ProblemDetails` y `Retry-After`.
   - Hasta **5 conexiones simultáneas por cuenta** (`LiveNotices:MaxConnectionsPerUser = 5`); al abrir la sexta, el
     servidor envía `event: replaced` a la más vieja y la cierra.
   - Latido `event: ping` cada 25 s; cola acotada por conexión que ante desborde emite `event: resync` sin bloquear a
     quien publica; cierre inmediato en `ApplicationStopping` y al vencer el `exp` del token.
3. **Avisos livianos y post-commit (`ILiveNoticeOutbox`):** viajan únicamente `{ type, id }` (`Guid?`), nunca payloads de
   negocio ni datos personales. `UnitOfWork` descarta los avisos en `RollbackAsync` y los libera a `LiveNoticeHub` recién
   después de `CommitAsync`.
4. **Composición modular y permisos en vivo:** cada módulo opcional registra sus tipos mediante `ILiveNoticeTypeSource`
   (sin que el núcleo nombre módulos, [ADR 0007](0007-whatsapp-como-modulo-opcional.md) y
   [0040](0040-modulos-habilitados-por-instalacion.md)). Cada conexión filtra en memoria por los permisos efectivos de la
   cuenta (o destinatarios explícitos), recarga permisos al cambiar roles y se cierra en el acto al revocar sesiones.
5. **Cliente único con `fetch` en `shared/api/liveNotices.ts`:** envía `Authorization: Bearer` desde memoria, invalida las
   consultas activas de TanStack Query afectadas, refresca una sola vez al reconectar y, con la pestaña oculta
   (`document.visibilityState === "hidden"`), mantiene abierto el stream pero difiere los `GET` hasta volver a estar
   visible. Falla en silencio sin abrir toasts.

## Consecuencias

- En reposo, una pestaña abierta genera **0 consultas HTTP y 0 consultas SQL** de refresco.
- Cada instalación single-tenant con una réplica despacha en memoria (`LiveNoticeHub`); en `ArquitecturaBaseMultitenant`,
  con varias réplicas, el mismo contrato se respalda con Redis Pub/Sub particionado por organización.
- `noPollingQueries.test.ts` bloquea en el front cualquier `refetchInterval` y cualquier lazo con `setInterval` o
  `setTimeout` que dispare llamadas HTTP a la API; sólo quedan relojes visuales locales.
- En pruebas de integración del backend se verifica que un aviso sale después de `CommitAsync`, no sale ante rollback y
  respeta permisos efectivos y revocación en caliente.

## Alternativas descartadas

- **Seguir con `refetchInterval` más espaciado:** mantiene carga inútil en reposo y empeora la latencia percibida.
- **`EventSource` nativo con el access token en la query string:** expone el token en URLs y registros de proxies,
  prohibido por las reglas de seguridad del repositorio.
- **Enviar el payload completo del cambio por SSE:** duplica proyecciones, localización y reglas de visibilidad por campo,
  y acopla el canal común a los DTO de cada módulo.
- **WebSockets / SignalR bidireccional:** innecesario para invalidaciones unidireccionales servidor → navegador; suma
  protocolo de negociación y estado que HTTP + SSE estándar resuelven con menos piezas.

## Enmiendas

**Enmienda (2026-12-12, A2 de la revisión integral del 12/12):** cada aviso le llega sólo a quien le cambia la pantalla, y
el cliente los entrega juntos, una vez por ventana. Con diez mil contactos, cada aviso de WhatsApp hacía releer la bandeja a todos los
operadores, y un turno del asistente suma de cinco a diez. En WhatsApp, `whatsapp.chat` (cambió la fila de la bandeja)
llega a todos los que leen el chat; `whatsapp.thread` (estados de entrega, salidas en cola, formularios, el asistente) sólo
refresca la conversación abierta; y `whatsapp.read-state`, lo leído, le llega sólo al operador que leyó. El cliente junta
los avisos por `(tipo, id)` en una ventana de 300 ms (`LIVE_NOTICE_WINDOW_MS`) y vuelve a leer cada consulta una vez por
ventana con `cancelRefetch: false`; si la consulta ya estaba leyendo, la espera y lee una vez más, para no quedarse con
una lectura anterior al cambio. Lo prueban `WhatsAppLiveNoticesTests`, `liveNotices.test.ts` y el contador de
`GET /api/whatsapp/chats` ante diez avisos (`WhatsAppChatLiveNotices.test.tsx`).

**Enmienda (2026-12-12, M14 de la revisión integral del 12/12):** reconectar y cambiar permisos deja de multiplicar el
trabajo. Al vencer el token (cada 15 minutos) la pestaña ya no relee todas sus consultas: el hub recuerda los últimos avisos
(`LiveNoticesOptions.ReplayBufferSize`, 1024) con una época por proceso, la pestaña vuelve con `Last-Event-ID`
(`<época>.<id>`) y recibe lo que se perdió, filtrado por sus permisos de ahora; el `ready` dice si reanudó
(`{ v, epoch, resumed, last }`) y sólo si no reanudó (otra época o más de lo que el hub recuerda) relee todo, como antes.
Para que el último id leído alcance, cada stream recibe sus avisos en el orden de sus ids. Un intento rechazado por el tope
ya no lee la cuenta ni sus permisos (`ILiveNoticeHub.CheckCapacity`), y la pestaña rechazada espera Retry-After o más, con
el backoff de cualquier falla y repartida entre pestañas. Editar un rol relee los permisos de todos los conectados en una
sola consulta (`IPermissionService.GetPermissionsForUsersAsync`) y `system.permissions` le llega sólo a quien le cambiaron; a
quien no tenía un stream para comparar (una pestaña que estaba reconectando) el hub se lo guarda y le llega al reanudar.
Lo prueban `LiveNoticeHubTests`, `LiveNoticesEndpointsTests`, `LiveNoticeServiceTests`, `PermissionServiceTests` y
`liveNotices.test.ts`.
