# Diseño: avisos en vivo por SSE y fin del sondeo desde las pantallas (AB-305)

- **Fecha:** 2026-12-08
- **Autor:** Antigravity (diseño técnico y validación contra el código de `ArquitecturaBase`, `ArquitecturaBaseFront` y `ArquitecturaBaseMutitenant`)
- **Alcance de esta entrega:** diseño completo sin modificar `src/`, `tests/` ni `../ArquitecturaBaseFront`, y sin commitear.
- **Veredicto de viabilidad:** **la idea cierra de punta a punta** con las reglas vigentes de ambos repositorios ([ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md), [ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md), [ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md), [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md), [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) y [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md)). En la revisión del código aparecieron **tres puntos técnicos críticos** que el diseño resuelve de entrada para no romper producción ni las suites:
  1. **`GlobalRequestLimits` (`ConcurrentRequests = 100`):** hoy cuenta todos los pedidos abiertos salvo `/health` y `/alive`. Una ruta SSE abierta minutos u horas agotaría ese semáforo de pedidos cortos y haría responder `429` al resto de la API si no se excluye de `InFlightPartition` con su propio cupo de conexiones SSE.
  2. **Apagado en 25 s (`HostOptions.ShutdownTimeout`):** si el stream SSE sólo mira `HttpContext.RequestAborted` y no enlaza `IHostApplicationLifetime.ApplicationStopping`, Kestrel retiene la parada 25 s completos en cada despliegue y en cada `aspire stop`.
  3. **Seis bucles imperativos además de `refetchInterval`:** fuera de las 8 consultas con `refetchInterval`, hay 6 hooks en `src/features/` que hacen sondeo HTTP con `setInterval` o `while + setTimeout`. Si no entran en el inventario y en el guardia de arquitectura del front, la premisa quedaría cumplida a medias.

---

## 1. Inventario completo de pantallas y hooks que hoy preguntan solos

La auditoría recorrió todo `../ArquitecturaBaseFront/src/` buscando `refetchInterval`, `setInterval`, `setTimeout` y bucles de espera. Se separan tres grupos: las consultas de TanStack Query con `refetchInterval`, los bucles imperativos de sondeo HTTP y los relojes locales de interfaz (que **no** llaman a la red).

### 1.1. Consultas de TanStack Query con `refetchInterval` (8 consultas en 7 archivos)

| # | Pantalla / hook | Archivo y línea | Qué pide hoy | Cada cuánto y cuándo | Permiso / módulo | Aviso SSE que lo reemplaza (`type` + `id`) y quién lo emite | Qué invalida el front |
|---|---|---|---|---|---|---|---|
| 1 | **Chat de WhatsApp** (bandeja) | `features/whatsapp/pages/WhatsAppChatPage.tsx:68` | `GET /api/whatsapp/chats?page=…&search=…&filter=…` | **Cada 5 s siempre** que la pestaña esté visible y no haya `403`, aunque no entre ni salga nada | `whatsapp.read` · módulo `WhatsApp` | `whatsapp.chat` (`id = contactId`), al confirmar: webhook entrante o estado de Meta, vuelta de entrada/salida, `markRead`, cierre de audio o sugerencia, cambio de modo | `[...listRoot]` (la bandeja del actor) |
| 2 | **Chat de WhatsApp** (conversación abierta y audios en curso) | `features/whatsapp/hooks/useChatThread.ts:62` *(también observado por `useChatAudioTranscription.ts:31`)* | `GET /api/whatsapp/chats/{contactId}/messages` | **Cada 5 s siempre** que haya un chat abierto, pestaña visible y sin `403` | `whatsapp.read` *(valores sujetos a `formrecords.read` en la respuesta)* · módulo `WhatsApp` | El mismo `whatsapp.chat` (`id = contactId`) | `[...root, "thread"]` **sólo si** `notice.id === selected` |
| 3 | **Soporte** («Mis pedidos» / «De todos») | `features/helpdesk/pages/HelpdeskPage.tsx:126` | `GET /api/helpdesk/requests?...` | **Cada 2 s** mientras alguna fila visible tenga `state === "sending"` | `helpdesk.request` *(alcance `all`: `helpdesk.readall`)* · módulo `Helpdesk` | `helpdesk.request` (`id = requestId`), al confirmar clasificación/despacho a Jira en `HelpdeskDispatchRoundService` o alta «Sistema» | `helpdeskRequestListsQueryKey` |
| 4 | **Soporte** (panel lateral del pedido) | `features/helpdesk/components/RequestPanel.tsx:88` | `GET /api/helpdesk/requests/{requestId}` | **Cada 2 s** mientras `onItsWay(data)` (pedido o mensaje/confirmación/adhesión en `"sending"`) | `helpdesk.request` (solicitante/seguidor o `helpdesk.readall`) · módulo `Helpdesk` | El mismo `helpdesk.request` (`id = requestId`) | `helpdeskRequestQueryKey(id)` (si está abierto) + `helpdeskRequestListsQueryKey` |
| 5 | **Inicio** (turno activo del asistente) | `features/artificial-intelligence/hooks/useAssistantConversation.ts:40` | `GET /api/ai/assistant/turns/{requestId}` | **Cada 1–2 s** (`pollingAfterSeconds`, sólo en primer plano) mientras `pending` o `running` | `ai.assistant.use` (**privado del `ownerUserId`**) · módulo `ArtificialIntelligence` | `ai.assistant` (`id = requestId`), al confirmar paso de herramienta o cierre terminal del turno en `AiAssistantDispatchService` | `[...assistantKey(userId), "turn", requestId]` *(al cerrar ya invalida conversación e historial)* |
| 6 | **Configuración › ARCA** (zona del robot de delegación) | `features/arca/connection/robot.ts:60` | `GET /api/arca/connection/robot-runs/current` | **Cada 2 s** mientras `robotIsMoving(data)` (empresa `Running`, o plataforma `Running`/`Waiting`) | `arca.read` · módulo `Arca` | `arca.robot` (`id = runId`), al confirmar cada paso, espera, alerta o cierre en `ArcaRobotRunStore` (lado empresa #18 y lado plataforma Wolverine) | `arcaRobotQueryKey` *(si avanzó un paso, invalida `arcaConnectionQueryKey` como hoy)* |
| 7 | **Formularios** («Armar formulario con la IA») | `features/business-forms/hooks/useDocumentFormProposal.ts:79` | `GET /api/forms/received-documents/form-proposals/{requestId}` | **Cada 2 s** mientras `state === "pending"` y sin error | `buildsForms` (`formdocuments.read` + `review` + `formtemplates.read` + `manage`, **privado del `ownerUserId`**) · módulo `BusinessForms` | `forms.document-proposal` (`id = requestId`), al cerrar la operación de IA o sellar la propuesta | `[...receivedDocumentsKey(owner), "form-proposal", requestId]` |
| 8 | **Formularios** (acciones y emisión de comprobante de una respuesta) | `features/business-forms/hooks/useResponseWorkflow.ts:19` *(alimenta también a `ResponseIssuance.tsx:48`)* | `GET /api/forms/records/{recordId}/workflow` | **Cada 2 s** mientras alguna acción esté en `"Waiting"` o `"Running"` | `formrecords.read` \| `formapprovals.decide` \| `formrules.manage` · módulo `BusinessForms` | `forms.response-workflow` (`id = recordId`), al confirmar avance/falla/revisión en `FormActionRoundService` o `BusinessFormActionSignal` (emisión ARCA) | `responseWorkflowKey(owner, formId, recordId)` (y planilla al salir de espera) |

### 1.2. Bucles imperativos de sondeo HTTP sin `refetchInterval` (6 hooks adicionales detectados)

| # | Pantalla / hook | Archivo y líneas | Qué pide hoy y cómo sondea | Permiso / módulo | Aviso SSE que lo despierta |
|---|---|---|---|---|---|
| 9 | **Chat de WhatsApp** (sugerencia del asistente en Manual) | `features/whatsapp/hooks/useAssistantSuggestion.ts:185-190` | `GET /api/whatsapp/chats/{contactId}/assistant-suggestions/{requestId}` con `window.setInterval(poll, 5000)` cada **5 s** mientras `state === "Pending"` | `whatsapp.read` · módulo `WhatsApp` | `whatsapp.chat` (`id = contactId`), emitido desde `WhatsAppAssistantOperationCompletionSignal` al cerrar `whatsapp-manual`: dispara `consult()` una vez |
| 10 | **WhatsApp › Asistente** (panel «Probar» del agente) | `features/whatsapp/hooks/useAssistantAgentTests.ts:21,50-57` | `GET /api/whatsapp/assistant/agent/tests/{requestId}?contactId=…` en bucle `for (;;)` con `pause(1500)` cada **1,5 s** mientras `state === "pending"` | `whatsapp.configureassistant` (**privado del `ownerUserId`**) · módulo `WhatsApp` | `whatsapp.assistant-test` (`id = requestId`), al cerrar la operación de prueba en el motor de IA |
| 11 | **Inicio** (normalización de dictado de audio) | `features/artificial-intelligence/hooks/useAssistantDictation.ts:36-39` | `GET /api/ai/assistant/audio/{requestId}` en bucle `while (pending \|\| running)` con `wait(pollingAfterSeconds * 1000)` (**~2 s**) | `ai.assistant.use` (**privado del `ownerUserId`**) · módulo `ArtificialIntelligence` | `ai.assistant` (`id = requestId`), al cerrar `NormalizeAudio` en `AiAssistantDispatchService` |
| 12 | **Inicio** (lectura previa de foto/PDF adjunto) | `features/artificial-intelligence/hooks/useAssistantDocument.ts:53-56` | `GET /api/ai/assistant/documents/{requestId}` en bucle `while (pending \|\| running)` con `wait(pollingAfterSeconds * 1000)` (**~2 s**) | `ai.assistant.use` (**privado del `ownerUserId`**) · módulo `ArtificialIntelligence` | `ai.assistant` (`id = requestId`), al cerrar `ReadDocument` en `AiAssistantDispatchService` |
| 13 | **Formularios** (bandeja de documentos recibidos: cambio de formulario / relectura) | `features/business-forms/hooks/useReceivedDocuments.ts:271-278` | `GET /api/forms/received-documents/{id}/extractions/{requestId}` en bucle `for (;;)` con `wait(2000)` cada **2 s** mientras `state === "pending"` | `formdocuments.read` · módulo `BusinessForms` | `forms.received-document` (`id = documentId`), al confirmar `FormDocumentRereadRoundService` o al entrar un documento nuevo (actualiza también lista y contador del menú) |
| 14 | **Formularios** (publicación en WhatsApp/Meta) | `features/business-forms/hooks/useFormPublication.ts:133-140` | `GET /api/forms/{definitionId}/publications/{requestId}` con `window.setTimeout(consult, delay)` (**1 s a 300 s**) mientras no sea `Published`/`Failed` | `formtemplates.publish` · módulo `BusinessForms` | `forms.publication` (`id = definitionId`), al confirmar avance o cierre en `FormPublicationRoundService` / `BusinessFormPublicationSignal` |

> **Relojes locales de UI que NO hacen llamadas HTTP (se conservan tal cual):** `useCountdown.ts`, `BusinessPlaceSearch.tsx:46` (cuenta regresiva de `429` y debounce de tipeo), `useAiConnectionTest.ts:24`, `useAiModels.ts:67`, `OfficialFormPreview.tsx:77` y `PublicationCheckDialog.tsx:56` (reloj de vencimiento en pantalla), `ChatComposer.tsx:43` (reloj local cada 15 s para la ventana de 24 h de Meta), `useFormComposer.ts:103`, `LastInvitationStrip.tsx:100` (cuenta regresiva de reenvío), `useAudioRecorder.ts:37` y `screenRecording.ts:114` (cronómetro de grabación local).

---

## 2. Diseño de la pieza

### 2.1. Endpoint HTTP y formato de los avisos

- **Ruta y ubicación:** `GET /api/live-notices` en `src/ArquitecturaBase.Api/Controllers/LiveNoticesController.cs`.
  - Es una acción MVC común con `[ApiController]`, `[Route("api/live-notices")]` y `[Authorize]` (pide sesión activa; no pide un permiso único porque cada aviso se filtra por los permisos efectivos de quien escucha).
  - Vive bajo `/api`, así que **no requiere un prefijo nuevo**: ya está cubierto por `BackendPrefixes` (`SpaExtensions`), excluido de `UseSpaFallback` y reenviado por `server.proxy["/api"]` en `vite.config.ts`.
  - Entra en `ExplicitRouteInventoryTests` y en `OpenApiTests` sin `[OwnProtocol]`: declara `[ProducesResponseType<LiveNoticeResponse>(StatusCodes.Status200OK, "text/event-stream")]` y `[ProducesProblem(StatusCodes.Status429TooManyRequests)]` (junto con `401`, `404` y `500` `ProblemDetails`).
- **Admisión antes de abrir el stream (`ProblemDetails` intacto):**
  - Una vez que `TypedResults.ServerSentEvents(...)` empieza a escribir `200 text/event-stream`, ya no se puede responder `4xx`. Por eso el controller sigue el recorrido obligatorio `Controller → ILiveNoticeService → LiveNoticeService`:
    1. `var opened = await liveNoticeService.OpenAsync(cancellationToken);` valida sesión/cuenta activa y adquiere lugar en el registro de conexiones SSE. Si falla (cuenta inhabilitada/inexistente o tope global superado), devuelve `Result.Failure(...)` y el controller responde `opened.ToActionResult(ProblemDetailsFactory, HttpContext)` (`ProblemDetails` estándar con `code`, `traceId` y `Retry-After` en `429`).
    2. Si admite la conexión, devuelve `TypedResults.ServerSentEvents(StreamAsync(opened.Value, hostLifetime.ApplicationStopping, cancellationToken))` (API estándar de ASP.NET Core 10 sobre `System.Net.ServerSentEvents.SseItem<LiveNoticeResponse>`).
- **Compresión y buffering:**
  - `TypedResults.ServerSentEvents` fija `Content-Type: text/event-stream`, `Cache-Control: no-cache,no-store`, `Pragma: no-cache` y llama a `IHttpResponseBodyFeature.DisableBuffering()`.
  - `AddResponseCompression` no incluye `text/event-stream` en `ResponseCompressionDefaults.MimeTypes` (se fija con un test explícito para que nadie lo agregue nunca, porque Brotli/gzip retendrían los frames chicos).
  - Las opciones JSON de `TypedResults` salen del `ConfigureHttpJsonOptions(ConfigureJson)` que ya registra `Api/DependencyInjection.cs` (`camelCase`, `JsonStringEnumConverter`, `UtcDateTimeConverter`).
- **Formato de los eventos SSE (nunca datos de negocio ni datos personales):**
  - `LiveNoticeResponse` tiene únicamente dos campos: `string Type` y `Guid? Id`.
  - Cuatro tipos de frame SSE (`event:`):
    1. **`event: ready`** (se envía en el instante `0 ms` al abrir, para destrabar los encabezados en proxies intermedios y fijar `retry: 3000`):
       ```text
       event: ready
       retry: 3000
       data: {"type":"system.ready","id":null}

       ```
    2. **`event: notice`** (un hecho confirmado después del commit):
       ```text
       event: notice
       id: 184
       data: {"type":"whatsapp.chat","id":"0193a8f2-7c10-7b31-9e44-52d198c0a112"}

       ```
    3. **`event: ping`** (latido en reposo cada 25 s, sin tocar base ni Redis):
       ```text
       event: ping
       data: {"type":"system.ping","id":null}

       ```
    4. **`event: resync`** / **`event: replaced`**:
       - `resync`: cuando la cola en memoria de esa conexión se llenó por lentitud de red (le dice al navegador «invalidá todas tus consultas activas observadas, porque se colapsaron avisos individuales»);
       - `replaced`: antes de cerrar la conexión más vieja de una misma cuenta que superó su tope de pestañas (si esa pestaña está oculta, no reconecta hasta volver a primer plano).

### 2.2. Publicación post-commit y registro por módulo sin acoplar el núcleo

- **El outbox efímero en `IUnitOfWork` (`ILiveNoticeOutbox`):**
  - Application declara `ILiveNoticeOutbox` en `Application/Interfaces/Integrations/Notifications/ILiveNoticeOutbox.cs`:
    ```csharp
    public interface ILiveNoticeOutbox
    {
        void Publish(LiveNotice notice);
    }
    ```
  - Infrastructure implementa `LiveNoticeOutbox` (scoped, igual que `MessageOutbox`) y lo integra en `UnitOfWork`:
    - `Publish(notice)` exige `dbContext.Database.CurrentTransaction is not null` (si alguien intenta publicar fuera de una unidad de trabajo, lanza `InvalidOperationException`, igual que `MessageOutbox.Publish` en el ADR 0039).
    - Acumula en memoria de ese `UnitOfWork` deduplicando por `(Type, Id, Audience)`: si una misma transacción toca tres filas del mismo contacto o respuesta, sale **un solo aviso**.
    - Si `!policy.Commits(result)` o si `SaveChangesAsync` / `CommitAsync` lanzan, `RollbackAsync` llama a `liveNotices.Discard()`: **con rollback jamás sale ningún aviso**.
    - Recién **después** de `await transaction.CommitAsync(cancellationToken)` (al lado de `await outbox.ReleaseAsync()`), `UnitOfWork` llama a `liveNotices.Release()`, que entrega los avisos al hub en memoria del proceso sin escribir ninguna tabla en PostgreSQL y sin propagar excepciones (un problema al notificar un socket nunca convierte un commit ya confirmado en `500`).
  - **Dónde se llama:** exactamente en el mismo lugar transaccional donde hoy se llama a `IMessageOutbox.Publish` al encolar/guardar cambios, o dentro de la transacción de cierre del `*RoundService` / `IAssistantOperationCompletionSignal` cuando termina el trabajo de fondo.
- **Cómo registra cada módulo sus tipos sin que el núcleo lo nombre:**
  - Sigue el mismo patrón de `IPermissionCatalog` / `IPermissionCatalogSource` ([ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md)) e `IClientCapabilitySource`:
  - El núcleo define en `Application/Interfaces/Channels/ILiveNoticeTypeSource.cs`:
    ```csharp
    public sealed record LiveNoticeTypeDefinition(
        string Type,
        IReadOnlyCollection<string> AnyOfPermissions);

    public interface ILiveNoticeTypeSource
    {
        IReadOnlyCollection<LiveNoticeTypeDefinition> Types { get; }
    }
    ```
  - Cada módulo opcional (`WhatsApp`, `Helpdesk`, `ArtificialIntelligence`, `Arca`, `BusinessForms`) registra su `ILiveNoticeTypeSource` con `TryAddEnumerable` dentro de su `Add<Módulo>Application()`.
  - `LiveNoticeCatalog` (en el núcleo) compone las fuentes presentes al arrancar y valida:
    1. formato `<prefijo>.<nombre>` no vacío y sin duplicados entre fuentes;
    2. que cada permiso declarado en `AnyOfPermissions` exista en `IPermissionCatalog.All` (si alguien escribe mal un permiso, falla al componer).
  - **Compatibilidad automática con el ADR 0040 (`Modules:<Módulo>:Enabled`):**
    - Cuando un módulo está apagado en la instalación (`Modules:<Módulo>:Enabled = false`), `Program.cs` no ejecuta `Add<Módulo>Application()`. Por lo tanto, su `ILiveNoticeTypeSource` no se registra, sus permisos no existen en `IPermissionCatalog` y ningún aviso de ese módulo puede registrarse ni emitirse.
    - Para los dos módulos que pueden estar «prendidos en código pero sin configurar» (`WhatsApp` sin `PhoneNumberId`, `Helpdesk` sin `Jira:BaseUrl`), aunque su fuente esté en el catálogo, ningún caso de uso ni worker produce avisos y el front tampoco monta sus pantallas.
  - Si se quita físicamente la carpeta `Modules/<M>` (`quitar-*.md`), el núcleo compila y pasa sus tests sin tocar una sola línea.

### 2.3. Permisos, privacidad entre usuarios y revocación en caliente

No alcanza con chequear un permiso por tipo de aviso: hay pantallas compartidas por equipo (como la bandeja de WhatsApp o el robot de ARCA) y pantallas estrictamente privadas de una persona (como sus conversaciones de Inicio) o mixtas (como Soporte: propios/seguidos vs «De todos»).

- **Tres audiencias en `LiveNotice` (del lado del servidor; al navegador sólo viajan `type` e `id`):**
  1. **`LiveNoticeAudience.Permitted()`:** llega a toda conexión abierta cuyos permisos efectivos contengan al menos uno de `AnyOfPermissions` del tipo (ej.: `whatsapp.chat` → `whatsapp.read`; `arca.robot` → `arca.read`; `forms.response-workflow` → `formrecords.read` \| `formapprovals.decide` \| `formrules.manage`; `forms.received-document` → `formdocuments.read`; `forms.publication` → `formtemplates.publish`).
  2. **`LiveNoticeAudience.OnlyUsers(params Guid[] userIds)`:** llega **únicamente** a conexiones de esos `userIds` que además conserven el permiso del tipo. Se usa para `ai.assistant`, `forms.document-proposal` y `whatsapp.assistant-test`: aunque dos personas tengan `ai.assistant.use`, el usuario B **jamás** recibe el `requestId` ni el `conversationId` de un turno, audio o documento privado del usuario A.
  3. **`LiveNoticeAudience.UsersOrPermission(IReadOnlyCollection<Guid> userIds, string allScopePermission)`:** llega a los `userIds` indicados (solicitante + seguidores de un pedido de Soporte con `helpdesk.request`) **o** a quien tenga `allScopePermission` (`helpdesk.readall`). Así una persona sin «De todos» no recibe ids ni dispara relecturas `403`/`404` por pedidos ajenos.
- **Sin consultas SQL en reposo ni por aviso, y revocación inmediata:**
  - Al abrir `GET /api/live-notices`, `LiveNoticeService.OpenAsync` lee los permisos efectivos del usuario **una sola vez** con `IPermissionService` ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)) y guarda ese `FrozenSet<string>` en la suscripción en memoria junto con el `exp` (vencimiento UTC) del access token.
  - Mientras la app está en reposo o emite avisos, **no hace ninguna consulta SQL a permisos**.
  - Cuando cambia la seguridad de una cuenta o de un rol dentro de este mismo proceso:
    - **Desactivación/borrado de cuenta (`UserService`), cierre de sesión (`ConnectController`) o rotación de credenciales (`ProfileService` / `UserService`):** al confirmar el `UnitOfWork`, se publica una orden interna al hub que **cierra en el acto** todas las conexiones SSE de ese `userId` (y envía antes `system.permissions` si sólo cambiaron roles).
    - **Edición o borrado de roles/asignaciones (`RoleService`, `UserService`):** al confirmar el `UnitOfWork`, el hub marca las conexiones afectadas para recargar su `FrozenSet<string>` de permisos (una consulta por conexión afectada) y les envía `{"type":"system.permissions","id":null}` para que el SPA invalide `currentUserQueryKey` y actualice pantalla y menú sin esperar.
    - **Vencimiento del access token (`exp`):** cumplido `TokenExpiresAtUtc` (medido con `TimeProvider`), el stream termina limpiamente con EOF; el cliente renueva el token una vez con `httpClient` y reconecta (o va a `/login` si la sesión ya no vale).

### 2.4. Cliente con `fetch` en `shared/api`, reconexión, latido y apagado

- **Cliente único en `../ArquitecturaBaseFront/src/shared/api/liveNotices.ts`:**
  - `EventSource` nativo queda descartado porque no admite `Authorization: Bearer <token>` y las reglas prohíben mandar tokens en la query string.
  - `shared/api/liveNotices.ts` usa `fetch("/api/live-notices", { headers, signal, cache: "no-store" })` reutilizando la infraestructura de sesión de `httpClient` (mismo `getAccessToken`, mismo `Accept-Language` y la **misma renovación única `renewOnce()`** ante un `401` inicial o al reconectar tras vencer el `exp`, llamando a `onSessionExpired` sólo si la renovación no devuelve token).
  - Parsea el `response.body` (`ReadableStream<Uint8Array>`) con `TextDecoderStream` línea por línea según la especificación WHATWG de Server-Sent Events (`event:`, `data:`, `id:`, `retry:` y línea en blanco como separador de bloque, soportando `\n`, `\r\n` y `\r`).
  - No importa ninguna feature (`featureDependencies.test.ts`). Expone un bus tipado liviano:
    - `useLiveNotice(type, handler)` para los hooks imperativos (ej. despertar `consult()` de una sugerencia o lectura cuando `notice.id === requestId`);
    - `useLiveQueryInvalidation(type, matchAndKeys)` para invalidar claves de TanStack Query con coalescing de un micro-turno (`50 ms`), de modo que una ráfaga de tres eventos seguidos invalide una sola vez cada `queryKey`.
  - Se monta **una sola vez** en el caparazón autenticado (`AppLayout` / sesión activa) y se aborta de inmediato al cerrar sesión (`useSignOut`, incluido el cierre recibido por `BroadcastChannel` desde otra pestaña).
- **Reconexión y relectura única:**
  - Si la conexión cae (corte de red, reinicio de réplica, EOF por `exp` del token) y la sesión sigue activa:
    - espera con backoff exponencial y jitter (`1 s → 2 s → 4 s → 8 s → máx. 30 s`, respetando `Retry-After` si recibió `429`);
    - si el navegador informa `navigator.onLine === false`, espera el evento `online` antes de gastar intentos;
    - cuando recibe `event: ready` de una **reconexión** (no en la primera apertura de la página, cuyas consultas ya acaban de montar y leer), ejecuta `queryClient.invalidateQueries({ type: "active" })` **una sola vez** y notifica `onReconnect` a los hooks imperativos con operación en vuelo, recuperando cualquier aviso que haya ocurrido durante el corte.
  - **Pestaña oculta (`document.visibilityState === "hidden"`):**
    - Mientras la pestaña está oculta en segundo plano, el cliente no dispara `GET` por cada aviso: anota en un `Set` las claves/suscriptores alcanzados y los invalida **una sola vez** apenas `visibilitychange` vuelve a `"visible"`. Un segundo monitor visible sigue teniendo `visibilityState === "visible"` y actualiza en tiempo real.
- **Latido (heartbeat):**
  - El servidor emite `event: ping` cada **25 s** mientras no haya avisos para esa conexión (usando `PeriodicTimer(TimeSpan.FromSeconds(25), timeProvider)` sobre la lectura del `Channel` en memoria de la suscripción —cero SQL, cero Redis—; en `BackgroundPollingTests` vive en el hub de streaming HTTP, no en un `BackgroundService`).
  - **Por qué 25 s:** el ingress Envoy de Azure Container Apps corta streams HTTP sin tráfico a los **240 s**, y muchos NAT móviles/corporativos entre 60 s y 120 s. Con 25 s sobra margen.
  - Del lado del navegador, si pasan **65 s** (dos latidos y medio) sin recibir ningún byte, el cliente aborta el `fetch` colgado y reconecta.
- **Apagado limpio de la app (`ApplicationStopping`):**
  - `Program.cs` fija `HostOptions.ShutdownTimeout = 25 s`. En `LiveNoticesController`, el token del stream es `CancellationTokenSource.CreateLinkedTokenSource(httpContext.RequestAborted, applicationLifetime.ApplicationStopping)`.
  - Apenas arranca el apagado de la Api (`aspire stop` o despliegue en Container Apps), todas las suscripciones completan su `ChannelWriter` y salen del `IAsyncEnumerable` en `< 50 ms`, liberando Kestrel de inmediato.

### 2.5. Límites, memoria y protección contra consumidores lentos

1. **Separación de `GlobalRequestLimits` (`Api/RateLimiting/GlobalRequestLimits.cs`):**
   - `GlobalRequestLimiter` hoy limita a `ConcurrentRequests = 100` todos los pedidos en vuelo salvo `/health` y `/alive`.
   - `LiveNoticesController` se marca con un atributo de metadata `[LongLivedStream]` en `Api/RateLimiting`, y `GlobalRequestLimiter` lo excluye de `InFlightPartition` igual que a los probes (conservando la ventana por IP anónima intacta para rutas anónimas). Así 100 pestañas conectadas a SSE ocupan **0** permisos del pool de pedidos cortos REST.
2. **Cupos propios en `LiveNoticesOptions` (`appsettings`, sección `LiveNotices`, con `ValidateOnStart`):**
   - `MaxConnectionsPerUser = 5` (rango `1..20`): si la misma cuenta abre una 6.ª conexión (por ejemplo tras varios `F5` rápidos cuyo FIN TCP aún no llegó, o una 6.ª pestaña), el hub envía `event: replaced` a la conexión **más vieja** de esa cuenta y la cierra. Si la pestaña desplazada está oculta (`hidden`), queda pausada hasta volver a primer plano, evitando tanto un `429` molesto en la pestaña activa como una guerra de reconexiones entre 6 pestañas.
   - `MaxConnectionsTotal = 200` (rango `1..10_000`, sobrado para una instalación por empresa): superado el techo total de la copia, `OpenAsync` devuelve `LiveNoticeErrors.TooManyConnections` → `429 ProblemDetails` con `Retry-After: 5`, sin cola de espera (`QueueLimit = 0`).
   - `HeartbeatSeconds = 25` y `ReconnectRetryMilliseconds = 3000`.
3. **Cola acotada por conexión (cero bloqueo y memoria fija):**
   - Cada conexión tiene un `Channel.CreateBounded<LiveNoticeFrame>(new BoundedChannelOptions(64) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.DropWrite })`.
   - `LiveNoticeHub.Publish` escribe con `TryWrite` **no bloqueante**: ningún cliente con red lenta o congelada puede frenar jamás el post-commit de `UnitOfWork` ni a los demás operadores.
   - Si el buffer de 64 avisos de una conexión lenta se llena, se marca una bandera atómica `_overflowed = 1` en esa suscripción; en cuanto el lector drena, emite `event: resync` para que ese navegador invalide sus consultas activas una vez y quede consistente.

### 2.6. Logs y privacidad

- **Cero datos personales:** los avisos sólo contienen `Type` (constante del código) e `Id` (`Guid?`), nunca nombres, teléfonos, correos, textos de mensajes ni estados de negocio. `LiveNotice` y `LiveNoticeResponse` no tienen propiedades de texto libre.
- **Cero ruido en reposo (`Information` = 0 líneas):**
  - Ni los latidos `ping`, ni cada `notice` individual, ni una apertura/cierre normal escriben en `Information` (igual que Wolverine y Hangfire tras MW7).
  - Apertura y cierre normales van en `Debug` con `[LoggerMessage]`, registrando únicamente la cantidad de conexiones activas de la copia (el `UserId` ya viaja en el scope estructurado de `UseUserLogScope`, sin correos ni tokens).
  - Un rechazo por `MaxConnectionsTotal` o un desborde `resync` van en `Warning` con `[LoggerMessage]` acotado, sin datos de la persona.
  - `LiveNoticeService.OpenAsync` usa `OperationLog.RunAsync` sólo si devuelve `Result` de admisión, o bien registra el punto de entrada con `[LoggerMessage]` propio en `Debug` para que las reconexiones de todas las pestañas tras un despliegue no inunden `Information` (si `OpenAsync` devuelve `Result`, recordemos que `backend.md` indica que los puntos de sondeo/conexión frecuente no usan `OperationLog` en `Information`; se documenta explícitamente esa misma excepción).

### 2.7. Cómo se prueba

- **Unitarios (`Application.UnitTests`):**
  - `LiveNoticeCatalogTests`: rechaza tipos vacíos, mal formados, duplicados o con permisos que no existen en `IPermissionCatalog`; sin un módulo, sus tipos no existen.
  - `LiveNoticeAudienceTests`: filtra por `Permitted`, `OnlyUsers` y `UsersOrPermission`; un cambio de permisos o desactivación actualiza/cierra en el acto; desborde de 64 ítems colapsa en `resync`; la 6.ª conexión de la misma cuenta desplaza a la más vieja con `replaced`.
- **Integración (`Api.IntegrationTests`):**
  - `LiveNoticesEndpointsTests`:
    1. `401 ProblemDetails` sin token; `200 text/event-stream` con `event: ready` inmediato, `Cache-Control: no-cache, no-store` y **sin `Content-Encoding`** aunque el cliente mande `Accept-Encoding: br, gzip`.
    2. **Commit vs rollback:** una escritura confirmada entrega `event: notice` en la conexión abierta; la misma escritura forzada a fallar en el commit con `FailingCommitUnitOfWork` (o con `Result.Failure` y `OnSuccess`) **no entrega ningún aviso**.
    3. **Permisos y privacidad:** un usuario sin `whatsapp.read` no recibe `whatsapp.chat`; un segundo usuario con `ai.assistant.use` no recibe `ai.assistant` del turno de otro; en Soporte, un usuario sin `helpdesk.readall` recibe sólo los suyos o seguidos, y al quitarle el rol en vivo deja de recibirlos de inmediato.
    4. **Módulo apagado (ADR 0040):** con `Modules:WhatsApp:Enabled = false`, el tipo `whatsapp.chat` no existe en el catálogo.
    5. **Límites y apagado:** 50 conexiones SSE abiertas no consumen cupos de `GlobalRequestLimits` (`ConcurrentRequests`); superar `MaxConnectionsTotal` responde `429 ProblemDetails` con `Retry-After`; disparar `StopApplication()` cierra los streams abiertos en `< 1 s`.
- **Front (`Vitest` + `Playwright`):**
  - `shared/api/liveNotices.test.ts`: parser SSE con chunks partidos a mitad de UTF-8/línea, `401` → una sola llamada a `renewSession` y reintento, reconexión con backoff que invalida consultas activas una sola vez, acumulación sin `GET` con pestaña `hidden` y descarga única al pasar a `visible`, pausa ante `event: replaced` en pestaña oculta y aborto al cerrar sesión.
  - Tests de cada feature verificando que, tras montar y cargar una vez, **no se emite ningún `GET` adicional** al avanzar `vi.advanceTimersByTime(60_000)` en reposo, y que al inyectar el aviso SSE correspondiente se relee únicamente la consulta afectada conservando borradores, foco y posición de lectura (`useChatHistoryViewport`).

---

## 3. Borrador del ADR y de la fila de las premisas

### 3.1. Borrador de `docs/decisions/0041-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md`

```markdown
# ADR 0041: avisos en vivo por SSE y pantallas sin sondeo por las dudas

## Estado

**Propuesta**, 2026-12-08 ([AB-305](https://ezequielellena0003.atlassian.net/browse/AB-305)). Complementa en el navegador al
[ADR 0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), que quitó las esperas fijas en los procesos de fondo, y
respeta los módulos por instalación del [ADR 0040](0040-modulos-habilitados-por-instalacion.md).

## Contexto

Con MW1 a MW7 ningún proceso del servidor le pregunta a PostgreSQL con una espera fija, pero varias pantallas abiertas siguen
preguntando por HTTP cada 1,5 a 5 segundos por si hubo novedades: el chat de WhatsApp todo el tiempo mientras está abierto, y
Soporte, Inicio, el robot de ARCA y cuatro flujos de Formularios mientras esperan un resultado. Una pestaña abierta en el chat
hace 24 consultas por minuto (y valida el token y sus permisos en cada una), impidiendo que la Api y la base queden en reposo.

## Decisión

1. **Premisa para todo el proyecto:** ninguna pantalla pregunta al servidor con un reloj fijo por si algo cambió; quien
   confirma la novedad avisa después del commit, y la pantalla vuelve a pedir sólo lo que cambió.
2. **Una sola conexión SSE por pestaña autenticada (`GET /api/live-notices`):**
   - servida desde un controller MVC con `TypedResults.ServerSentEvents` (.NET 10), previa admisión con `Result` para que
     `401`, `404` y `429` respondan `ProblemDetails`;
   - leída en `shared/api` con `fetch` y `ReadableStream`, mandando el Bearer token en `Authorization` (nunca en la URL) y
     compartiendo la renovación única ante `401` de `httpClient`.
3. **Avisos mínimos, después del commit y nunca en rollback:**
   - cada aviso lleva únicamente `{ type, id }` (`string` y `Guid?`), nunca textos, estados ni datos personales;
   - se publica con `ILiveNoticeOutbox.Publish` dentro de `IUnitOfWork.ExecuteInTransactionAsync`, en el mismo punto que hoy
     publica el mensaje de Wolverine o guarda el cierre del handler;
   - `UnitOfWork` lo descarta si la transacción no confirma y lo libera a memoria recién después del `CommitAsync`, sin tablas
     nuevas en PostgreSQL.
4. **Catálogo por módulos y autorización del lado del servidor:**
   - cada módulo aporta sus tipos con `ILiveNoticeTypeSource` (`TryAddEnumerable`), sin que el núcleo lo nombre; un módulo
     apagado (`Modules:<M>:Enabled = false`, ADR 0040) no registra tipos;
   - el servidor filtra cada aviso por los permisos efectivos y la audiencia privada del destinatario (y cierra o recarga la
     suscripción apenas cambian sus roles, su sesión o el estado de su cuenta).
5. **Operación y límites:**
   - la ruta queda fuera del `ConcurrencyLimiter` de pedidos cortos (`GlobalRequestLimits`) y aplica su propio tope por cuenta
     (desplazando la conexión más vieja con `replaced`) y por instalación (`429 ProblemDetails`), con cola acotada por conexión
     y `resync` si un cliente lento se atrasa;
   - latido cada 25 s sin tocar la base y cierre inmediato con `ApplicationStopping` para no demorar los 25 s del apagado;
   - al reconectar tras un corte, el front invalida una sola vez sus consultas activas; en una pestaña oculta difiere las
     relecturas HTTP hasta volver a primer plano.

## Consecuencias

- Con pantallas abiertas y sin actividad, las consultas de negocio y de permisos bajan a cero; sólo viaja un `ping` de pocos
  bytes cada 25 s por conexión abierta.
- Las novedades (un WhatsApp entrante, un paso del robot, un turno de IA o un ticket creado) se ven en el acto tras el commit,
  en lugar de esperar hasta 5 s.
- Un guardia de arquitectura en cada repositorio impide reintroducir `refetchInterval` o sondeos HTTP con `setInterval`, y
  obliga a publicar avisos únicamente por `ILiveNoticeOutbox` con `{ type, id }`.
- En esta plantilla (una réplica por instalación) el hub vive en memoria del proceso; en `ArquitecturaBaseMutitenant` (varias
  réplicas) el mismo puerto se respalda con Redis Pub/Sub particionado por `(Access, TenantId, UserId)` y `resync` si Redis cae.

## Alternativas descartadas

- **SignalR / WebSockets:** protocolo bidireccional y negociación extra para un flujo que es sólo de avisos chicos del servidor
  al navegador; las escrituras siguen por rutas HTTP con sus contratos, permisos, idempotencia y `ProblemDetails`.
- **`EventSource` nativo con token en query o cookie para `/api`:** el token en la URL viola las reglas de seguridad (historiales,
  logs, proxies) y cambiar la autenticación de `/api` a cookies reabriría superficie CSRF.
- **Mandar el DTO nuevo dentro del evento SSE:** duplica proyecciones por permiso/idioma/gate de valores (`formrecords.read` en
  WhatsApp) y arriesga filtrar datos privados fuera de los lectores canónicos.
```

### 3.2. Borrador de la fila nueva en `docs/architecture/premisas-de-la-plantilla.md`

| Premisa | Fuente completa y evidencia que la protege |
| --- | --- |
| Ninguna pantalla sondea al servidor por las dudas: los cambios confirmados emiten un aviso mínimo (`type` e `id`, sin datos) por una única conexión SSE autenticada (`GET /api/live-notices`, `TypedResults.ServerSentEvents` leído con `fetch` y Bearer en memoria), recién después del commit y filtrado por módulo habilitado, permisos efectivos y audiencia privada. La pantalla invalida sólo la consulta alcanzada y relee una vez al reconectar. | [ADR 0041](../decisions/0041-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md), [Borde HTTP y avisos en vivo](backend.md#borde-http), [Transporte del front](../../../ArquitecturaBaseFront/docs/architecture.md#reglas), `LiveNoticeBoundaryTests`, `LiveNoticesEndpointsTests` (commit vs rollback, permisos y apagado) y `noPollingQueries.test.ts` en `src/test/architecture`. |

### 3.3. Los tres tests que hacen cumplir la regla automáticamente

1. **En el front (`src/test/architecture/noPollingQueries.test.ts`, corre en `npm run lint` y `npm run test`):**
   - Analiza el AST de TypeScript (`ts.createSourceFile`, como `featureDependencies.test.ts` y `designArchitecture.test.ts`) en todos los `.ts`/`.tsx` de `src/` fuera de `src/test/`:
     - **Falla** si cualquier objeto de opciones pasado a `useQuery`, `useInfiniteQuery`, `queryOptions` o `setQueryDefaults` contiene la propiedad `refetchInterval` o `refetchIntervalInBackground` fuera de `ALLOWED_POLLING_FILES` (lista vacía al cerrar AV5; durante AV1–AV4 sólo contiene los archivos aún no migrados, y el test falla también si un archivo de la lista ya no la usa, igual que `ServiceOutputNamingTests.Exceptions`).
     - **Falla** si un `setInterval` o un bucle `for`/`while` invoca funciones de `api.*` o `*/api/*` para sondear estado.
   - **Casos de control:** prueba el detector contra snippets en memoria que deben fallar (`useQuery({ queryKey: k, queryFn: f, refetchInterval: 2000 })`, `refetchInterval: q => 5000`, `setInterval(() => void fetchStatus(), 2000)`) y snippets que deben pasar (`setInterval(() => setNow(Date.now()), 1000)`, `useQuery({ queryKey: k, queryFn: f })`).
2. **En arquitectura del backend (`tests/ArquitecturaBase.ArchitectureTests/LiveNoticeBoundaryTests.cs`):**
   - Inspecciona el IL con `CallSites` (como `MessagingBoundaryTests` y `BackgroundPollingTests`):
     - Sólo `UnitOfWork` llama a `LiveNoticeOutbox.Release` y `Discard`; ningún controller, servicio o repositorio llama directo al hub en memoria salteándose `ILiveNoticeOutbox`.
     - Todo `LiveNotice` lleva únicamente `Type`, `Id` (`Guid?`) y `Audience` (prohibidas propiedades `string` adicionales o DTO de negocio), y toda constante de `Type` usada en `new LiveNotice(...)` pertenece al `ILiveNoticeCatalog` compuesto.
   - **Casos de control:** un publicador que llama al hub directo y un modelo con texto libre son detectados; un servicio que publica por `ILiveNoticeOutbox` pasa.
3. **En integración del backend (`LiveNoticesEndpointsTests.Notice_arrives_after_commit_and_never_on_rollback`):**
   - Abre un stream real `GET /api/live-notices` con `HttpCompletionOption.ResponseHeadersRead`, espera `event: ready`:
     - ejecuta una escritura que falla antes de confirmar (`Result.Failure` con `CommitPolicy.OnSuccess`) y otra cuyo `CommitAsync` falla con `FailingCommitUnitOfWork.Replace(...)`, verificando que **no llega ningún `event: notice`**;
     - ejecuta la misma escritura con commit real y verifica que el stream recibe `event: notice` con el `type` y el `id` esperados, y que un `GET` inmediato ya lee la fila confirmada en PostgreSQL.

---

## 4. Cortes de implementación (empezando por el chat de WhatsApp)

Cada corte deja `main` compilando, sin advertencias y con suites verdes, reduciendo progresivamente la lista transitoria de `noPollingQueries.test.ts` hasta dejarla vacía en `AV5`.

### Corte `AV1` · Pieza común (back + front) y Chat de WhatsApp
- **Qué entra:**
  - **Back:** `ILiveNoticeOutbox` en `UnitOfWork`, `ILiveNoticeTypeSource` + `LiveNoticeCatalog`, `LiveNoticeHub` en memoria (cola acotada de 64, `ping` cada 25 s, exclusión `[LongLivedStream]` en `GlobalRequestLimits`, tope por cuenta y total, cierre con `ApplicationStopping` y revocación inmediata al cambiar roles/estado de cuenta), `LiveNoticesController` (`GET /api/live-notices`), y `WhatsAppLiveNoticeTypeSource` (`whatsapp.chat`) emitido en webhook entrante/estados, vueltas `WhatsAppInboundRoundService` y `WhatsAppOutgoingRoundService`, `MarkReadAsync`, transcripción de audio y `WhatsAppAssistantOperationCompletionSignal` (`whatsapp-manual` / `whatsapp-assistant`).
  - **Front:** `shared/api/liveNotices.ts` (`fetch` + `ReadableStream`, renovación `401`, backoff, diferido en pestaña oculta y relectura única al reconectar), montaje en el caparazón autenticado, adopción en `WhatsAppChatPage.tsx`, `useChatThread.ts` y `useAssistantSuggestion.ts` (quitando sus dos `refetchInterval` de 5 s y el `setInterval` de 5 s), más `noPollingQueries.test.ts` bloqueando desde el día 1 que `whatsapp/pages/WhatsAppChatPage.tsx`, `whatsapp/hooks/useChatThread.ts` y `whatsapp/hooks/useAssistantSuggestion.ts` vuelvan a sondear.
- **Tests de `AV1`:**
  - `LiveNoticeCatalogTests` y `LiveNoticeAudienceTests` (unitarios);
  - `LiveNoticesEndpointsTests` (401, `ready`, commit vs rollback con `FailingCommitUnitOfWork`, permisos, revocación de rol/cuenta en vivo, módulo apagado ADR 0040, sin `ResponseCompression`, no consume `GlobalRequestLimits`, 429 global y cierre `< 1 s` con `ApplicationStopping`) + `WhatsAppLiveNoticesTests` (mensaje entrante, estado de Meta, salida y sugerencia Manual avisan a `whatsapp.read` y no a quien no lo tiene) + actualización de `ExplicitRouteInventoryTests` y `OpenApiTests`;
  - `shared/api/liveNotices.test.ts` y pruebas de `WhatsAppChatPage`, `useChatThread` y `useAssistantSuggestion` comprobando 0 lecturas en 60 s ociosos, actualización inmediata al recibir `whatsapp.chat` y conservación de borrador y posición de scroll (`whatsapp.spec.ts`).

### Corte `AV2` · Soporte y el robot de ARCA
- **Qué entra:**
  - **Back:** `HelpdeskLiveNoticeTypeSource` (`helpdesk.request`, audiencia `UsersOrPermission` para solicitante + seguidores o `helpdesk.readall`) en `HelpdeskDispatchRoundService` y pedidos «Sistema»; `ArcaLiveNoticeTypeSource` (`arca.robot`, permiso `arca.read`) en `ArcaRobotRunStore` (cubre tanto el robot de empresa #18 en memoria como el de plataforma en Wolverine).
  - **Front:** retiro de `refetchInterval` en `HelpdeskPage.tsx`, `RequestPanel.tsx` y `arca/connection/robot.ts`, reemplazados por invalidación al recibir `helpdesk.request` y `arca.robot` (se mantiene `POST /api/helpdesk/refresh` manual y al abrir para sincronizar cambios hechos afuera en Jira). Se quitan esos tres archivos de la lista transitoria de `noPollingQueries.test.ts`.
- **Tests de `AV2`:**
  - Integración en Soporte: un pedido que pasa de `sending` a `received` o `failed` notifica al autor, a un seguidor y a quien tiene `helpdesk.readall`, pero **no** a otro operador con sólo `helpdesk.request`;
  - Integración en ARCA: avance de pasos del robot emite `arca.robot` sólo a `arca.read`;
  - Vitest de `HelpdeskPage`, `RequestPanel` y `useArcaRobotRun` sin `refetchInterval`.

### Corte `AV3` · Inicio (turnos, dictado y documentos) y «Probar» del agente de WhatsApp
- **Qué entra:**
  - **Back:** `AiLiveNoticeTypeSource` (`ai.assistant`, audiencia estricta `OnlyUsers(turn.OwnerUserId)` con `ai.assistant.use`) emitido en `AiAssistantDispatchService` al guardar progreso de herramientas y al cerrar turnos, normalizaciones de audio y lecturas de documentos del canal Inicio; `whatsapp.assistant-test` (`OnlyUsers(ownerUserId)` con `whatsapp.configureassistant`) al cerrar pruebas del agente.
  - **Front:** retiro de `refetchInterval` en `useAssistantConversation.ts` y reemplazo de los bucles `while (wait(pollingAfterSeconds))` / `pause(1500)` en `useAssistantDictation.ts`, `useAssistantDocument.ts` y `useAssistantAgentTests.ts` por espera despertada por aviso SSE (con lectura única al reconectar).
- **Tests de `AV3`:**
  - Integración de privacidad entre usuarios: dos sesiones abiertas con `ai.assistant.use`; el turno, audio y documento de A emiten `ai.assistant` únicamente en el stream de A y jamás en el de B;
  - Vitest de `useAssistantConversation`, `useAssistantDictation`, `useAssistantDocument` y `useAssistantAgentTests` verificando resolución inmediata al llegar el aviso, cancelación limpia al salir y recuperación al reconectar.

### Corte `AV4` · Formularios (propuesta con IA, acciones/emisión, documentos recibidos y publicación)
- **Qué entra:**
  - **Back:** `BusinessFormsLiveNoticeTypeSource` (`forms.document-proposal` privado del autor con `buildsForms`; `forms.response-workflow` con permisos de lectura/decisión/reglas; `forms.received-document` con `formdocuments.read`; `forms.publication` con `formtemplates.publish`), emitidos desde el cierre de propuestas, `FormActionRoundService` / `BusinessFormActionSignal`, `FormDocumentRereadRoundService` / captura de documentos recibidos y `FormPublicationRoundService` / `BusinessFormPublicationSignal`.
  - **Front:** retiro de `refetchInterval` en `useDocumentFormProposal.ts` y `useResponseWorkflow.ts`, y de los bucles `wait(2000)` / `setTimeout(consult)` en `useReceivedDocuments.ts` y `useFormPublication.ts` (invalidando también `receivedDocumentMenuCountsKey` cuando entra o cambia un documento recibido).
- **Tests de `AV4`:**
  - Integración de los cuatro avisos de `BusinessForms` (incluida la emisión fiscal de ARCA que notifica `forms.response-workflow` por el puerto neutral sin acoplar módulos);
  - Vitest de `useDocumentFormProposal`, `useResponseWorkflow` (+ `ResponseIssuance`), `useReceivedDocuments` y `useFormPublication`.

### Corte `AV5` · Cierre documental, guardias finales y corrida completa
- **Qué entra:**
  - Vaciar por completo la lista transitoria de `noPollingQueries.test.ts` (0 excepciones de `refetchInterval` y 0 `setInterval` con llamadas a `api`);
  - Agregar `LiveNoticeBoundaryTests.cs` en `ArchitectureTests` con sus casos de control;
  - Pasar el ADR 0041 a **Aceptada**, sumar la fila en `docs/architecture/premisas-de-la-plantilla.md` y actualizar `docs/architecture/backend.md`, `docs/features/*`, `../ArquitecturaBaseFront/docs/architecture.md` y los `AGENTS.md` locales (verificando el tope de 30 KB en ambos repositorios);
  - Corrida completa por el carril de backend y front.

---

## 5. Lo que cambia en `ArquitecturaBaseMutitenant`

El contrato HTTP hacia el navegador (`GET /api/live-notices`, `fetch` + Bearer en memoria, `{ type, id }` sin datos e invalidación en TanStack Query) es **idéntico**, pero la implementación interna en `../ArquitecturaBaseMutitenant` cambia en cinco puntos concretos por su arquitectura B2B + B2C + Plataforma con varias réplicas:

1. **Canal compartido entre réplicas con Redis Pub/Sub y degradación limpia ([ADR 0052](../../../ArquitecturaBaseMutitenant/docs/decisions/0052-cache-compartida-redis.md), [ADR 0058](../../../ArquitecturaBaseMutitenant/docs/decisions/0058-sin-redis-la-copia-sigue-en-el-trafico.md)):**
   - Una escritura o un handler de Wolverine confirma en la Réplica A mientras el navegador escucha en la Réplica B.
   - `LiveNoticeOutbox.Release()` publica el sobre interno en un único canal de Redis Pub/Sub (`arquitecturabasemt:<ambiente>:live-notices`) mediante un adaptador dedicado en `Infrastructure` autorizado por `CacheArchitectureTests` (respetando la prohibición de tocar `IConnectionMultiplexer` fuera del adaptador).
   - **Si Redis se cae (ADR 0058):** publicar después del commit **nunca lanza ni devuelve 500** (entrega en memoria a los conectados de esa misma réplica y deja un `Warning` acotado a 1 por minuto); `/health` ya pasa a `Degraded` por Redis, y apenas Redis reconecta, cada réplica se resuscribe y envía `event: resync` a sus navegadores abiertos para que invaliden sus consultas activas una vez.
2. **Aislamiento estricto por `(Access, TenantId, UserId)` del token (`docs/architecture/multitenancy.md` §3 y §4):**
   - Una misma persona tiene una sola cuenta con accesos que no se mezclan (`access = consumer | business | platform`), y el tenant privado sale **únicamente del claim `tenant_id`**, jamás del `Host`/subdominio ni de un parámetro.
   - Cada conexión SSE queda indizada por `(Access, TenantId, UserId)`:
     - **Datos privados (`ITenantOwned`, esquema `tenant`):** el sobre interno en Redis lleva `TenantId` obligatorio y sólo se entrega a conexiones cuyo token tenga ese mismo `access` y ese mismo `tenant_id`. Si la misma persona tiene abierta otra pestaña en su espacio `Personal` (`consumer`) o en otra organización B2B, esa pestaña **no recibe nada**.
     - **Permisos por empresa (`Organization`, `AnyCompany`, `SpecificCompany`, ADR 0012 y 0034):** cuando el recurso pertenece a una empresa dentro de la organización (`CompanyId`), el filtro del servidor evalúa el permiso efectivo del miembro **para ese `CompanyId`**, no sólo a nivel organización.
     - **Datos compartidos persona ↔ empresa (`IConsumerBusinessShared`, esquema `engagement`):** un cambio confirmado emite en la misma unidad de trabajo dos avisos independientes —uno dirigido a `(business, BusinessTenantId)` y otro a `(consumer, ConsumerTenantId)`—, sin exponer nunca el `TenantId` de una parte a la otra.
     - **Sitios públicos en subdominio (`[PublicSite]`):** no usan `/api/live-notices`; abrir streams SSE anónimos en páginas públicas abriría agotamiento de conexiones sin necesidad funcional.
     - **Operadores de Plataforma (`access = platform`, ADR 0042):** sólo reciben avisos `platform.*` acordes a sus permisos individuales; entrar puntualmente a una organización con `ITenantScope.Enter(tenantId)` nunca suscribe streams de ese tenant.
   - **En el front (`ArquitecturaBaseMutitenantFront`):** al cambiar de acceso u organización (donde ya se ejecuta `queryClient.clear()`), el cliente aborta la conexión SSE anterior y abre una nueva con el token del nuevo perfil.
3. **Módulos habilitados por organización (`[FeatureGate]` / `t:<tenantId>:features`):**
   - A diferencia del ADR 0040 (interruptor de despliegue por instalación), en el multitenant la plataforma prende, apaga o vence módulos **por organización** (plan, manual o prueba con vencimiento). El filtro de entrega en el hub comprueba también que la organización activa conserve el módulo vigente en `t:<tenantId>:features`.
4. **Cuotas compartidas sin `UseRateLimiter` (`docs/rules/cuotas.md`):**
   - El multitenant prohíbe `UseRateLimiter` y cualquier limitador sólo por proceso para las cuotas de `/api`. La apertura de `GET /api/live-notices` pasa por `RateLimitMiddleware` (`ip` + `identity` + `tenant`) para frenar tormentas de reconexión entre réplicas, y el tope de conexiones abiertas por `identity` usa un contador/lease liviano con TTL renovado por latido en Redis (con techo local por réplica como respaldo si Redis no responde).
5. **Convivencia de dos versiones en cada despliegue (`ADR 0060`):**
   - Durante un despliegue conviven dos versiones de la Api sobre el mismo canal de Redis Pub/Sub y pestañas con el bundle anterior. El serializador del canal ignora campos desconocidos y tanto las réplicas como el SPA ignoran silenciosamente cualquier `type` que su versión aún no conozca, sin cerrar el stream ni fallar.

---

## 6. Preguntas para el titular (con la opción recomendada primero)

1. **¿Incluimos también los 6 bucles imperativos de sondeo HTTP además de los 8 `refetchInterval`?** *(En la auditoría aparecieron 6 hooks que preguntan en bucle con `setInterval` o `while + setTimeout`: la sugerencia Manual del chat cada 5 s, «Probar» del agente cada 1,5 s, dictado y adjunto de Inicio cada ~2 s, relectura de documento recibido cada 2 s y publicación de formulario en Meta).*
   - **(Recomendada) Sí, migrar los 14 puntos en los cortes AV1–AV4 y prohibir ambos patrones en `noPollingQueries.test.ts`**, dejando únicamente los relojes visuales locales que no hacen llamadas HTTP.
   - Migrar sólo los 8 `refetchInterval` (más la sugerencia del chat) y dejar las esperas cortas de subidas puntuales (dictado, adjunto, prueba del agente y publicación) en una lista blanca explícita.

2. **¿Qué hacemos cuando una misma persona supera el tope de conexiones abiertas (ej. 5 pestañas, o varios `F5` seguidos con red lenta)?** *(Cada pestaña guarda su token en memoria, así que abre su propia conexión SSE).*
   - **(Recomendada) Tope de 5 conexiones por cuenta desplazando a la más vieja con un evento `replaced`** (si esa pestaña vieja está oculta en segundo plano, queda pausada hasta que la persona vuelva a mirarla; así un `F5` nunca choca con `429` y 6 pestañas abiertas nunca entran en guerra de reconexión; el tope total de la instalación sí responde `429 ProblemDetails`).
   - Rechazar la conexión nueva con `429 ProblemDetails` apenas la cuenta tenga 5 abiertas, sin cerrar la más vieja.
   - Compartir una sola conexión SSE entre pestañas del mismo navegador eligiendo una pestaña líder por `BroadcastChannel`.

3. **¿Cómo tratamos a una pestaña que queda horas oculta en segundo plano (`document.visibilityState === "hidden"`)?**
   - **(Recomendada) Mantener la conexión SSE abierta (en reposo sólo recibe el `ping` de 22 bytes cada 25 s, 0 SQL) pero diferir los `GET` de invalidación hasta que la pestaña vuelva a estar visible**, pidiendo una sola vez lo que cambió al volver (un segundo monitor a la vista sigue actualizando en el acto).
   - Cerrar también la conexión SSE tras unos minutos con la pestaña oculta y reconectar (releyendo las consultas activas) recién cuando vuelva a primer plano.

4. **En Soporte, ¿mantenemos que las respuestas que escribe soporte directamente en Jira se sigan trayendo al abrir `/soporte` o tocar «Actualizar» (`POST /api/helpdesk/refresh`)?** *(Con AV2 desaparece el sondeo cada 2 s mientras un pedido o mensaje está «Enviando» o clasificándose con IA; lo externo a la app en Jira hoy no empuja webhooks por el ADR 0036).*
   - **(Recomendada) Sí, mantener el ADR 0036:** avisos en vivo para todo lo que procesa y confirma nuestra app (eliminando el sondeo de 2 s), y sincronización con Jira a pedido al abrir o tocar «Actualizar».
   - Planificar aparte un webhook o conector desde Jira para empujar también comentarios externos sin tocar «Actualizar».
