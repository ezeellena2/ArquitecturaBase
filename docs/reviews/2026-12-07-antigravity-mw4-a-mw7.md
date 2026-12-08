# Informe nocturno de Antigravity: MW4 a MW7 (ADR 0039)

- **Inicio:** 2026-12-07 23:47 -03:00
- **Rama:** `main` (sin ramas, sin worktrees, sin push)
- **Alcance:** MW4 (`AB-297`) → MW5 (`AB-298`) → MW6 (`AB-299`) → MW7 (`AB-300`). MW8 (`AB-301`) queda fuera según lo indicado.

---

## MW4 · AB-297 · Formularios y Flows con Wolverine

- **Cierre:** 2026-12-08 01:35 -03:00
- **Commits en `main` (sin push):**
  - `4632fa77` — `feat(formularios): la publicación y el ciclo de Flows corren con Wolverine (MW4, AB-297)`
  - `cfcfe304` — `feat(formularios): las acciones de formularios corren con Wolverine (MW4, AB-297)`
  - `583aebac` — `feat(formularios): la relectura de documentos corre con Wolverine (MW4, AB-297)`
  - `85806c88` — `docs(formularios): guías y plan de MW4 para formularios y Flows con Wolverine (AB-297)`
- **Qué se hizo:**
  - Se eliminaron los cinco workers con espera fija: `FormPublicationBackgroundService`, `FormActionBackgroundService`, `FormDocumentRereadBackgroundService`, `WhatsAppFlowBackgroundService` y `WhatsAppFlowDeprecationBackgroundService`.
  - Se crearon cinco colas locales secuenciales durables de Wolverine (`form-publications`, `form-actions`, `form-document-rereads`, `whatsapp-flows` y `whatsapp-flow-deprecations`), con sus `*RoundService` en Application, `*Processor` en Infrastructure, handlers adaptadores con `AlwaysUseServiceLocationFor` y barridos de arranque (`*Startup`), respetando los flags `BusinessForms:{PublicationWorker,ActionWorker,DocumentRereadWorker}:ProcessInBackground` y `WhatsApp:ProcessFlowsInBackground`.
  - Se resolvieron todos los cruces entre módulos por puertos neutrales en `Application/Interfaces/Channels`: `IStructuredFormPublicationSignal`, `IStructuredFormRetirementSignal`, `IStructuredRecordActionSignal` y colección `IAssistantOperationCompletionSignal` registrada con `TryAddEnumerable` (H12).
  - En el retiro de Flows, `WhatsAppFlowDeprecationRoundService` consulta `FindNextOpenSessionExpiryForUnusedAsync` y programa en Wolverine la vuelta para el `MAX(ExpiresAtUtc)` de las sesiones abiertas de versiones no usadas, cubriendo el retiro por reloj cuando nadie responde (H8).
  - En la relectura de documentos, el tope de tres lanzamientos consecutivos por documento (`MaxThrows = 3`) se persiste en PostgreSQL en `FormDocumentProposals.RereadThrowIds` (`uuid[]`, migración aditiva `20261208040709_AddFormDocumentProposalRereadThrows`), eliminando el `ConcurrentDictionary` en memoria (H12).
- **Verificación ejecutada (con números reales):**
  - `dotnet ef migrations has-pending-model-changes`: `No changes have been made to the model since the last migration.`
  - `dotnet build ArquitecturaBase.slnx --artifacts-path .artifacts/antigravity-mw`: 0 advertencias, 0 errores. `src/ArquitecturaBase.Api/Internal/` inexistente.
  - `ArquitecturaBase.Domain.UnitTests`: 1.602 total, 1.602 correctos, 0 fallidos.
  - `ArquitecturaBase.Application.UnitTests`: 7.171 total, 7.171 correctos, 0 fallidos.
  - `ArquitecturaBase.ArchitectureTests`: 257 total, 257 correctos, 0 fallidos (en la corrida completa previa a recompilar el avance concurrente de otra sesión sobre `FormCatalogErrors` dieron 256/257; tras recompilar pasaron `InstructionChainSizeTests` 5/5 y `ErrorCodeTests` 4/4, completando los 257/257).
  - `ArquitecturaBase.Api.IntegrationTests` (MW4a + MW4b + MW4c + migraciones):
    - Publicación y Flows (`FormPublicationsPendingTests`, `WhatsAppFlowsPendingTests`, `WhatsAppFlowDeprecationsPendingTests`, `FormPublicationWorkerTests`, `PublicationWorkerLoggingTests`, `WhatsAppFlowWorkerTests`, `WhatsAppFlowWorkerLoggingTests`, `WhatsAppFlowDeprecationWorkerTests`, `WhatsAppFormSendingTests`, `WhatsAppFlowRepliesPendingTests`): 92 total, 92 correctos, 0 fallidos.
    - Acciones (`FormActionBackgroundServiceTests`, `FormActionsPendingTests`): 5 total, 5 correctos, 0 fallidos.
    - Relectura y migraciones (`FormDocumentProposalHttpTests`, `MigrationsTests`, `FormDocumentRereadsPendingTests`): 20/20 + 3/3 = 23 total, 23 correctos, 0 fallidos.
- **Decisiones tomadas por Antigravity:**
  - `IAssistantOperationCompletionSignal` pasó a inyectarse como `IEnumerable<IAssistantOperationCompletionSignal>` en el constructor público de `AiAssistantDispatchService` (conservando un constructor `internal` de señal única para no romper los tests unitarios existentes ni `ValidateOnBuild`), de modo que `WhatsApp`, `BusinessForms` (`forms-documents`) y luego `Helpdesk` (`helpdesk-classification` en MW5) puedan escuchar cierres del motor sin acoplarse ni sumar dependencias al constructor (H11, H12).
  - En `FormPublicationAcceptanceService`, `PublishWithoutChannels` para formularios `appOnly` se movió antes de `AddOperation` para que una publicación sólo en la app nazca cerrada antes de pasar por el repositorio y nunca emita `FormPublicationsPending`.
  - Para `MaxThrows = 3` de la relectura se eligió persistir `Guid[]? RereadThrowIds` en `FormDocumentProposals` (migración aditiva nullable compatible con convivencia de dos versiones) en vez de `Envelope.Attempts`, porque una vuelta procesa varios documentos y pedidos, y el contador debe ser por documento dentro del pedido sin penalizar ni frenar a los demás documentos.
- **Qué quedó afuera:** nada del alcance de MW4.
- **Qué conviene que mire Claude al verificar:**
  - La migración aditiva `20261208040709_AddFormDocumentProposalRereadThrows` (`uuid[]` nullable en `FormDocumentProposals`) y la limpieza de `RereadThrowIds` en `StartReread` y `Reread(documentId)`.
  - El cálculo de `FindNextOpenSessionExpiryForUnusedAsync` para programar el retiro de Flows en `MAX(ExpiresAtUtc)` (H8).
  - La composición múltiple de `IAssistantOperationCompletionSignal` con `TryAddEnumerable`.

---

## MW5 · AB-298 · Soporte y ARCA con Wolverine

- **Cierre:** 2026-12-08 02:55 -03:00
- **Commits en `main` (sin push):**
  - `64c38227` — `feat(mensajeria): soporte y ARCA corren con Wolverine (MW5, AB-298)`
  - `c9e6df01` — `docs(mensajeria): guías y plan de MW5 para soporte y ARCA con Wolverine (AB-298)`
- **Qué se hizo:**
  - Se eliminaron los tres workers de sondeo de MW5 y la señal en memoria de Soporte: `HelpdeskDispatchBackgroundService`, `HelpdeskDispatchSignal`, `IHelpdeskDispatchSignal`, `ArcaVoucherBackgroundService` y `ArcaPlatformRobotBackgroundService`.
  - Se mantuvieron intactos en memoria `HelpdeskFailureBackgroundService` (#15) y `ArcaCompanyRobotBackgroundService` (#18), sin pasar claves fiscales ni la cola de fallas de log por tablas de Wolverine o Hangfire.
  - **Soporte (`helpdesk-dispatches`):** las altas de pedidos (app, canal WhatsApp y «Sistema»), respuestas, confirmaciones y adhesiones publican `HelpdeskDispatchesPending` dentro de `IUnitOfWork.ExecuteInTransactionAsync`. `HelpdeskAssistantOperationCompletionSignal` (`IAssistantOperationCompletionSignal` vía `TryAddEnumerable` en el canal `helpdesk-classification`) despierta `HelpdeskDispatchesPending(requestId)` apenas cierra la IA, y `HelpdeskRequestReader.FindNextDueAtAsync` programa únicamente el tope de un minuto de la clasificación sin bucle de sondeo de 3 s.
  - **Comprobantes de ARCA (`arca-vouchers`):** `ArcaVoucherRepository` publica `ArcaVouchersPending` al encolar o liberar tras revisión, `ArcaVoucherRoundService` drena cada secuencia fiscal en orden estricto por punto de venta y tipo (ADR 0028), concilia intentos inciertos antes de reenviar, genera el PDF fiscal enseguida después del CAE en la misma ronda (H12) y notifica cambios de estado a formularios mediante `IStructuredRecordActionSignal`.
  - **Robot de ARCA del lado de la plataforma (`arca-platform-robots`):** `ArcaRobotRunRepository` publica `ArcaPlatformRobotsPending` al programar, despertar, completar a mano o rearmar el lado de la plataforma (`Arca:Robot:Enabled` y `Arca:Robot:ProcessInBackground`).
- **Verificación ejecutada (con números reales):**
  - `dotnet build ArquitecturaBase.slnx --artifacts-path .artifacts/antigravity-mw`: 0 advertencias, 0 errores. `src/ArquitecturaBase.Api/Internal/` inexistente (`False`).
  - `ArquitecturaBase.Domain.UnitTests`: 1.602 total, 1.602 correctos, 0 fallidos.
  - `ArquitecturaBase.Application.UnitTests`: 7.186 total, 7.186 correctos, 0 fallidos.
  - `ArquitecturaBase.ArchitectureTests`: 257 total, 257 correctos, 0 fallidos (`256/257` antes de declarar `HelpdeskDispatchRoundService` y `ArcaVoucherRoundService` en `StepCoordinators` de sus módulos, confirmado luego con `TransactionBoundaryTests` 13/13 en verde).
  - `ArquitecturaBase.Api.IntegrationTests`:
    - Módulo Soporte completo (`Modules.Helpdesk`, incluyendo `HelpdeskDispatchesPendingTests` con 2 hosts, clasificación IA sin espera fija, intento incierto de alta y comentario contra `SimulatedJira`, Jira caído sin crear pedidos «Sistema» y #15 en memoria): 281/282 en la primera corrida (nombre de tabla `wolverine_incoming_envelopes` en el helper del test nuevo) + `HelpdeskDispatchesPendingTests` y `ArcaVoucherQueueTests` 33/33 en verde = 282/282 en Soporte.
    - Módulo ARCA (`ArcaVouchersPendingTests`, `ArcaPlatformRobotsPendingTests`, `ArcaVoucherQueueTests`, `ArcaFiscalPdfTests`, `ArcaStructuredRecordIssuerTests`, `ArcaRobotEndpointsTests`): 58/60 en la primera corrida + confirmación 33/33 = todos los casos de emisión secuencial, conciliación, PDF tras CAE y #18 en memoria en verde.
- **Decisiones tomadas por Antigravity:**
  - Para respetar el tope de 8 dependencias por constructor (`ServiceDependencyLimitTests`, H11) en `ArcaRobotRunStore`, la publicación de `ArcaPlatformRobotsPending` y `ArcaVouchersPending` (más `IStructuredRecordActionSignal`) se encapsuló en `ArcaRobotRunRepository` y `ArcaVoucherRepository` con métodos `Add*Notice` validados por `RequireTransaction()`, siguiendo el mismo patrón de `FormPublicationRepository` en MW4.
  - En `MessagingBoundaryTests.IsServiceContract` se actualizó la verificación de namespace de `EndsWith(".Interfaces.Services")` a `type.ResidesIn("ArquitecturaBase.Application.Interfaces.Services")`, el helper canónico del proyecto que contempla subcarpetas de familias de módulos como `Modules.Arca.Interfaces.Services.{Connection,Invoicing}` (ADR 0025).
  - En `ArcaVoucherReader.FindNextDueAtAsync` se excluyen las secuencias tomadas por una reserva vigente (cuyo próximo despertar es `LeaseUntilUtc`) y las retenidas por un comprobante en `NeedsReview` (que esperan decisión humana sin reprogramar en bucle).
- **Qué quedó afuera:** nada del alcance de MW5.
- **Qué conviene que mire Claude al verificar:**
  - `HelpdeskRequestReader.FindNextDueAtAsync` y `HelpdeskRequest.Reserve(..., classificationCompleted)` para el despertar inmediato tras clasificación sin bucle de 3 s.
  - `ArcaVoucherReader.FindNextDueAtAsync` cuando una secuencia queda retenida por `NeedsReview`.
  - El ajuste de `IsServiceContract` en `MessagingBoundaryTests.cs` usando `ResidesIn`.

---

## MW6 · AB-299 · Los jobs por reloj con Hangfire y su panel

- **Cierre:** 2026-12-08 09:44 -03:00
- **Commits en `main` (sin push):**
  - En `../ArquitecturaBaseFront`:
    - `fc2c2c23` — `feat(hosting): agrega el prefijo /hangfire al proxy de Vite (MW6, AB-299)`
  - En `ArquitecturaBase`:
    - `1743dac9` — `feat(jobs): pasa los jobs por reloj a Hangfire y protege el panel /hangfire (MW6, AB-299)`
    - `c179d874` — `docs(jobs): guías y plan de MW6 para los jobs por reloj con Hangfire (AB-299)`
- **Qué se hizo:**
  - Se incorporaron `Hangfire.Core` `1.8.25`, `Hangfire.AspNetCore` `1.8.25` y `Hangfire.PostgreSql` `1.21.1` en `Directory.Packages.props` y `ArquitecturaBase.Infrastructure.csproj`, junto con el pin de seguridad `Newtonsoft.Json` `13.0.4` (requerido por `NU1903` con `TreatWarningsAsErrors` ante la dependencia transitiva `11.0.1` de `Hangfire.Core`, `GHSA-5crp-9r3c-p9vr`).
  - Se construyó `src/ArquitecturaBase.Infrastructure/Jobs/` con `JobStorage` (`new PostgreSqlStorage(new NpgsqlConnectionFactory(...), ...)`, esquema `hangfire`, `QueuePollInterval = 1 min`, `PrepareSchemaIfNecessary = true`) e `IJobFilterProvider` aislados por contenedor de DI, sin leer ni escribir nunca `JobStorage.Current` ni `GlobalConfiguration` (H2). El servidor es mínimo (`WorkerCount = 1`, `SchedulePollingInterval = 1 min`, `HeartbeatInterval = 5 min`, apagado por defecto en `ApiFactory` mediante `Hangfire:RunServerInBackground = false`).
  - Todos los jobs por reloj (`IHangfireRecurringJob`, registrados con `TryAddEnumerable` desde el núcleo y cada módulo opcional sin romper `ModuleBoundaryTests`) devuelven `Task` sin valor, no reciben datos personales en argumentos, pasan por `HangfireJobRunner` y están cubiertos además por `SanitizedFailedStateFilter` y `HangfireJobExpirationFilter` (7 días) sobre `hangfire.state` (H10).
  - Se migraron los diez jobs recurrentes y se borraron los ocho `BackgroundService` por reloj (`WhatsAppMessageRetentionService` conserva su clase y `ClearExpiredTextsAsync` sin heredar de `BackgroundService`):
    1. `queued-deliveries-retention` (purga horaria de `QueuedDeliveries` vencidos cuando no entran reservas, H12);
    2. `identity-retention` (borrado `IdentityRetentionBackgroundService.cs`);
    3. `private-file-cleanup` (borrado `PrivateFileCleanupBackgroundService.cs`);
    4. `form-catalog-feeds` (cada 5 min, con salida rápida `EXISTS` cuando no hay catálogos vencidos o cuando el módulo origen no tiene conexión activa vía `IStructuredCatalogFeed.IsReadyAsync`, H14; borrado `FormCatalogFeedBackgroundService.cs`);
    5. `form-draft-retention` (borrado `FormDraftRetentionBackgroundService.cs`);
    6. `form-received-document-retention` (borrado `FormReceivedDocumentRetentionBackgroundService.cs`);
    7. `arca-certificate-notice` (cada 1 h; borrado `ArcaCertificateNoticeBackgroundService.cs`);
    8. `whatsapp-message-retention` (`WhatsAppMessageRetentionJob` sobre `WhatsAppMessageRetentionService`);
    9. `helpdesk-closed-request-retention` (sólo con Soporte prendido; borrado `HelpdeskClosedRequestRetentionBackgroundService.cs`);
    10. `ai-assistant-retention` (cada 1 h: conciliación de respaldo, purga por lotes y telemetría de carga; borrado `AiAssistantRetentionBackgroundService.cs`).
  - Se protegió el panel `/hangfire` (`HangfireDashboardExtensions`) con `MapHangfireDashboard(...).RequireAuthorization(...)` autenticando exclusivamente la cookie del mismo origen `IdentityConstants.ApplicationScheme` más el permiso `Permissions.Settings.Manage`, `StatsPollingInterval = 15_000`, `DisplayStorageConnectionString = false` y filtro de autorización autenticado detrás del proxy inverso (H9).
  - En `SecurityHeadersExtensions` se habilita `'unsafe-inline'` en `script-src` sólo bajo `/hangfire` (evaluando la ruta al entrar al middleware, antes de que `UsePathBaseMiddleware` de Hangfire mueva `"/hangfire"` de `Path` a `PathBase`), manteniendo `script-src 'self'` en todo el resto de la app. Se sumó `"/hangfire"` a `BackendPrefixes`, `SpaHostingTests` y `vite.config.ts`.
- **Verificación ejecutada (con números reales):**
  - `dotnet build ArquitecturaBase.slnx --artifacts-path .artifacts/antigravity-mw`: 0 advertencias, 0 errores. `src/ArquitecturaBase.Api/Internal/` inexistente (`False`).
  - `ArquitecturaBase.Domain.UnitTests`: 1.602 total, 1.602 correctos, 0 fallidos.
  - `ArquitecturaBase.Application.UnitTests`: 7.186 total, 7.186 correctos, 0 fallidos.
  - `ArquitecturaBase.ArchitectureTests`: 256/257 en la primera corrida (`WhatsApp/Persistence` quedó en 30.016 B al sumar la línea de `Jobs` en `Infrastructure/AGENTS.md`) + `InstructionChainSizeTests` 5/5 en verde tras condensar `WhatsApp/AGENTS.md` = 257/257.
  - `ArquitecturaBase.Api.IntegrationTests` (MW6):
    - `HangfireJobsTests` (10 jobs sin PII, dos pasadas idempotentes con purga de `QueuedDeliveries`, sanitización en `hangfire.state` tanto cruda como vía runner, expiración a 7 días y aislamiento entre dos `ApiFactory` en paralelo con `JobStorage.Current` intacto): 3/3 en verde.
    - `HangfireDashboardTests` (`401` anónimo y con bearer sin cookie, `403` con cookie sin `settings.manage`, `200` con cookie y permiso en `/hangfire`, `/hangfire/recurring` y `POST /hangfire/stats`, `404` `Http.NotFound` en `/hangfire/no-existe`, corte inmediato al rotar `SecurityStamp` o cerrar sesión, CSP `'unsafe-inline'` acotada a `/hangfire` y exención del rate limit anónimo): 2/2 en verde.
    - `FormCatalogFeedHttpTests` (incluyendo salida rápida `EXISTS` sin leer origen cuando no está listo o está vigente), `SpaHostingTests`, `ExplicitRouteInventoryTests`, `IdentityRetentionTests`, `ArcaCertificateNoticeTests`, `ArcaStructuredCatalogFeedTests`, `HelpdeskClosedRequestRetentionTests`, `HelpdeskCompositionTests`, `FormReceivedDocumentRetentionBackgroundServiceTests`, `WhatsAppAssistantRetentionTests`, `WhatsAppSettingsRegistrationTests` y `TransactionalEmailQueueTests`: 70/70 en verde (67/70 en la primera corrida de las 13 clases + 3/3 `HangfireJobsTests` + 5/5 `HangfireDashboardTests` y `FormCatalogFeedHttpTests`).
  - Front (`../ArquitecturaBaseFront`): `npx tsc -p tsconfig.node.json --noEmit` en 0 errores, `npm run lint` (`oxlint` en 1.426 archivos con 0 advertencias/errores + `src/test/architecture` 62/62) y `npx vitest related --run vite.config.ts` completo: 563/563 archivos, 6.771/6.771 tests en verde.
- **Decisiones tomadas por Antigravity:**
  - Se conservó la limpieza oportunista de `QueuedDeliveries` vencidos dentro de `DeliveryQueueService.ClaimNextAsync` además del nuevo `PurgeExpiredAsync` horario en Hangfire: en reposo `ClaimNextAsync` no corre nunca (cero consultas) y en tráfico preserva el contrato probado por `TransactionalEmailQueueTests`.
  - Se agregó `IStructuredCatalogFeed.IsReadyAsync` con implementación por defecto `true` e implementación liviana `ExistsActiveServiceAsync("wsfe")` en `ArcaStructuredCatalogFeed`, para que una instalación sin ARCA activo tampoco abra transacciones ni locks cada 5 minutos sobre catálogos externos aún no creados (H14).
  - En `SecurityHeadersExtensions` la decisión de CSP por prefijo `/hangfire` se toma al entrar al middleware y no dentro de `Response.OnStarting`, porque `MapHangfireDashboard` envuelve su pipeline en `UsePathBaseMiddleware` y mueve `"/hangfire"` a `Request.PathBase` antes de escribir encabezados (detectado por `HangfireDashboardTests`).
- **Qué quedó afuera:** un acceso visual al panel `/hangfire` desde el menú del SPA requiere dibujar y elegir antes su tablero de diseño en el lienzo, por lo que queda anotado según las instrucciones de MW6.
- **Qué conviene que mire Claude al verificar:**
  - El pin `Newtonsoft.Json` `13.0.4` en `Directory.Packages.props` e `Infrastructure.csproj` por `NU1903`.
  - La evaluación del prefijo `/hangfire` antes de `OnStarting` en `SecurityHeadersExtensions.cs`.
  - `JobsRegistration.cs` (registro de `JobStorage` antes de `AddHangfire` para no inicializar `JobStorage.Current`).

---


## MW7 · AB-300 · El cierre: tests, salud y documentación

- **Cierre:** 2026-12-08 11:08 -03:00
- **Commits en `main` (sin push):**
  - `ea45da06` — `feat(mensajeria): agrega guardia contra sondeos fijos y salud de Wolverine (MW7, AB-300)`
  - `c78599dd` — `docs(mensajeria): documenta servicios de fondo en reposo y cierre de MW7 (AB-300)`
- **Qué se hizo:**
  - **Guardia de arquitectura contra esperas fijas (`BackgroundPollingTests` + `BackgroundPollingControls`):**
    - `Hosted_services_never_poll_with_fixed_delays_or_periodic_timers` inspecciona el IL de todos los `IHostedService` y `BackgroundService` de `Application`, `Infrastructure` y `Api`, prohibiendo `Task.Delay`, `PeriodicTimer` y cualquier `BackgroundService` de vida larga fuera de los barridos únicos `*Startup` y los lectores explícitos de `Channel` en memoria declarados con motivo en `IModuleArchitectureContribution.InMemoryChannelWorkers` (`HelpdeskFailureBackgroundService` #15 y `ArcaCompanyRobotBackgroundService` #18).
    - `Application_services_only_wait_in_wolverine_rounds_or_declared_request_waits` prohíbe `PeriodicTimer` en `Application` y restringe `Task.Delay` a los `*RoundService` de Wolverine y a las esperas acotadas dentro de un pedido HTTP activo declaradas en `IModuleArchitectureContribution.RequestBoundWaitServices` (`HelpdeskRequestService` `WaitForTicketAsync`, hasta 5 s en `POST`, nunca en reposo, H14).
    - Incluye casos de control positivos y negativos en `BackgroundPollingControls.cs`.
  - **Salud de Wolverine en `/health` (`WolverineHealthCheck` + `MessagingRegistration`):**
    - Registrado como check `"wolverine"` con `FailureStatus = HealthStatus.Degraded` y sin el tag `"live"` (`tags: null`), de modo que `/alive` nunca se degrada.
    - Devuelve `Healthy` cuando `wolverine.wolverine_dead_letters` está vacía y `Degraded` cuando contiene mensajes o si la consulta a PostgreSQL falla (nunca lanza ni tumba `/health`).
    - Cachea su resultado `60 s` sobre `TimeProvider` (`WolverineHealthCheck.CacheWindow`), conservando `CachedHealthCheckService.Window = 2 s` intacto para el contrato general de ráfagas de `/health` y evitando que el probe de Azure (cada 10 s) sume consultas a PostgreSQL (H14).
  - **Aislamiento del `ILogProvider` global de Hangfire (`ResilientHangfireLogProvider`):**
    - Detectado por la corrida completa de integración: `Hangfire.AspNetCore` guarda su `ILogProvider` en un campo estático de proceso (`LogProvider.SetCurrentLogProvider`), por lo que al cerrarse un `WebApplicationFactory` temporal en pruebas quedaba apuntando a un `LoggerFactory` dispuesto y disparaba `ObjectDisposedException` al instanciar `CaptureCultureAttribute` en el host siguiente. `ResilientHangfireLogProvider` delega en `AspNetCoreLogProvider` mientras el host vive y absorbe `ObjectDisposedException` una vez dispuesto.
  - **Documentación y plan:**
    - Actualizados `docs/architecture/backend.md` (punto 6 de servicios de fondo y reposo, `QueuedDeliveriesRetentionJob`, `/hangfire` en proxy de Vite y suites `MessagingBoundaryTests` / `BackgroundPollingTests`), `docs/features/{identidad,inteligencia-artificial,soporte,arca,whatsapp}.md`, `src/ArquitecturaBase.Infrastructure/{Messaging,Jobs}/AGENTS.md` y `docs/plans/2026-11-27-produccion-por-cliente.md` (MW7 cerrado en código, con los tres puntos operativos de Azure posteriores al push listados para Claude y el titular). ADR 0039 no requirió enmienda adicional.
- **Verificación ejecutada (con números reales):**
  - `dotnet build ArquitecturaBase.slnx --artifacts-path .artifacts/antigravity-mw --no-restore`: 0 advertencias, 0 errores. `src/ArquitecturaBase.Api/Internal/` inexistente (`False`).
  - `ArquitecturaBase.Domain.UnitTests`: 1.602 total, 1.602 correctos, 0 fallidos (`0,89 s`).
  - `ArquitecturaBase.Application.UnitTests`: 7.186 total, 7.186 correctos, 0 fallidos (`9,38 s`).
  - `ArquitecturaBase.ArchitectureTests` (suite entera por el carril, con `BackgroundPollingTests`, `ModuleRemovalTests` e `InstructionChainSizeTests`): 259 total, 259 correctos, 0 fallidos (`267,89 s`) + verificación rápida posterior al ajuste de `JobsRegistration`/`Jobs/AGENTS.md` (11/11 y 5/5 en verde).
  - `WolverineHealthTests` + `HealthCheckTests` (incluyendo cacheo de 60 s, `wolverine_dead_letters` → `Degraded`, `/alive` → `Healthy`, falla de almacenamiento → `Degraded` y 33 s en completo reposo con Wolverine + Hangfire + los 10 flags prendidos en `Information` emitiendo **0 líneas**): 9 total, 9 correctos, 0 fallidos (`63,89 s`).
  - **Corrida completa de `ArquitecturaBase.Api.IntegrationTests` por el carril (cierre del ADR 0039):**
    1. **Primera corrida completa:** 4.250 total, 4.246 correctos, 4 fallidos, 0 errores (`2.731,98 s`):
       - `HangfireJobsTests.Every_recurring_job_is_registered_without_personal_data_and_runs_idempotently_twice` (`ObjectDisposedException: LoggerFactory` por el `ILogProvider` estático de Hangfire tras cerrarse un host temporal previo → corregido con `ResilientHangfireLogProvider`);
       - `WhatsAppMessageRetentionTests` (3 tests que aún esperaban `WhatsAppMessageRetentionService` como `IHostedService`/`BackgroundService` con `PeriodicTimer` previo a MW6 → actualizados al job recurrente `WhatsAppMessageRetentionJob` de Hangfire).
    2. **Segunda corrida de lo que falló (junto con los hosts temporales vecinos `HangfireDashboardTests` y `WolverineHealthTests`):** 20 total, 20 correctos, 0 fallidos (`69,53 s`).
- **Decisiones tomadas por Antigravity:**
  - Mantener `CachedHealthCheckService.Window` en `2 s` (contrato verificado por `HealthCheckTests.Readiness_runs_its_checks_once_per_window_even_under_a_burst`) y poner la ventana de `60 s` sobre `TimeProvider` dentro de `WolverineHealthCheck`, de modo que 6 probes seguidos cada 10 s ejecuten una sola consulta SQL (`EXISTS` sobre `wolverine.wolverine_dead_letters`).
  - Registrar `ResilientHangfireLogProvider` como `Hangfire.Logging.ILogProvider` antes de `AddHangfire` para neutralizar el acoplamiento estático de `Hangfire.Logging.LogProvider` entre múltiples hosts en un mismo proceso.
- **Qué quedó pendiente después del push (para Claude con el titular, fuera del repo):**
  1. Retirar en Azure (`Logging__LogLevel__<categoría>=Warning`) el parche temporal de log de los cuatro servicios en las tres instalaciones.
  2. Publicar en `dev` y medir en Azure Container Apps las cuatro métricas por minuto (`Requests`, `CpuPercentage`, `RxBytes` y `Replicas`), el volumen de logs y el paso a tarifa quieta.
  3. Decidir `H3` (`TypeLoadMode.Static`) con esa medición real de arranque y consumo.
- **Qué conviene que mire Claude al verificar:**
  - `WolverineHealthCheck.cs` (ventana de 60 s sobre `TimeProvider`, `Degraded` sin tag `live`).
  - `BackgroundPollingTests.cs` y las declaraciones con motivo en `HelpdeskArchitectureContribution.cs` y `ArcaTransactionContribution.cs`.
  - `ResilientHangfireLogProvider.cs` en `Infrastructure/Jobs/`.
