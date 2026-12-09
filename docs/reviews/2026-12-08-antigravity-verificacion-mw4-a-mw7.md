# Verificación adversarial de MW4 a MW7 (AB-297 a AB-300, ADR 0039)

- **Fecha:** 2026-12-08
- **Revisor:** Antigravity (verificación adversarial de sólo lectura, sin cambios en código ni commits)
- **Alcance revisado:**
  - **MW4 (`AB-297`):** `4632fa77`, `cfcfe304`, `583aebac`, `85806c88`.
  - **MW5 (`AB-298`):** `64c38227`, `c9e6df01`.
  - **MW6 (`AB-299`):** `1743dac9`, `c179d874`; en `../ArquitecturaBaseFront`, `fc2c2c23`.
  - **MW7 (`AB-300`):** `ea45da06`, `c78599dd`.
- **Fuentes contrastadas:** [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) (con sus enmiendas `H1` a `H14` del 2026-12-07), sección `MW` de [2026-11-27-produccion-por-cliente.md](../plans/2026-11-27-produccion-por-cliente.md), informe de implementación [2026-12-07-antigravity-mw4-a-mw7.md](2026-12-07-antigravity-mw4-a-mw7.md), [backend.md](../architecture/backend.md), [premisas-de-la-plantilla.md](../architecture/premisas-de-la-plantilla.md), guías de retirada `quitar-*.md` y toda la cadena de `AGENTS.md` de los archivos citados.

---

## Pruebas rápidas ejecutadas por el carril

- `dotnet build ArquitecturaBase.slnx`: **0 advertencias, 0 errores**. `src/ArquitecturaBase.Api/Internal/` no existe.
- `ArquitecturaBase.Domain.UnitTests`: **1.602 / 1.602** en verde.
- `ArquitecturaBase.Application.UnitTests`: **7.186 / 7.186** en verde.
- `ArquitecturaBase.ArchitectureTests`: **falla en `main`** en `HelpdeskRemovalGuideTests.The_final_search_finds_only_files_the_guide_tells_to_edit` por dos archivos del núcleo agregados en MW7 (`ea45da06`, ver **V1**). *(Nota de separación con otras sesiones en el mismo checkout: durante la corrida apareció además `SynchronousPersistenceCallTests`, archivo untracked `??` de otra sesión activa sobre `EC-D1`, ajeno a MW4–MW7).*

---

## Hallazgos

### V1 — `HelpdeskRemovalGuideTests` está roto en `main` y `WolverineHealthTests` acopla pruebas del núcleo a cuatro módulos opcionales

- **Gravedad:** **Alta** (MW7 · `AB-300`)
- **Archivo y línea:**
  - `tests/ArquitecturaBase.Api.IntegrationTests/Messaging/WolverineHealthTests.cs:100-108`
  - `tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingTests.cs:15`
  - `tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/HelpdeskRemovalGuideTests.cs:26-31, 79-95`
  - `docs/guides/quitar-soporte.md:139` y `docs/guides/quitar-arca.md:140`
- **Escenario:**
  En `ea45da06`, dos archivos del núcleo fuera de `Modules/*` nombraron a módulos opcionales: `BackgroundPollingTests.cs:15` escribió `<c>HelpdeskRequestService.WaitForTicketAsync</c>` en su comentario XML y `WolverineHealthTests.cs:100-108` cableó a mano claves de `WhatsApp:*`, `BusinessForms:*`, `Helpdesk:Worker:ProcessInBackground` y `Arca:Invoicing:Worker:ProcessInBackground`.
  Como `HelpdeskRemovalGuideTests.SourceFiles()` (`línea 80`) ejecuta `git ls-files -z`, cuando quien programó corrió `ArchitectureTests` antes de hacer `git add`, ambos archivos eran untracked (`??`) y `git ls-files` los ignoró; una vez commiteados en `ea45da06`, `HelpdeskRemovalGuideTests.The_final_search_finds_only_files_the_guide_tells_to_edit` **quedó en rojo en `main`**, y la búsqueda «Sin rastros» de `quitar-arca.md:140` (`git grep -nE '\bArca|\barca\b|\bARCA\b'`) también encuentra a `WolverineHealthTests.cs`.
- **Propuesta:**
  1. En `BackgroundPollingTests.cs:15`, describir el mecanismo neutral (`IModuleArchitectureContribution.RequestBoundWaitServices`) sin nombrar `HelpdeskRequestService`.
  2. En `WolverineHealthTests.cs`, quitar las claves de módulos opcionales y delegar la activación de workers/colas de cada módulo en un método con implementación vacía por defecto en `IApiTestModule` (ADR 0013), sumando desde sus módulos también `ArtificialIntelligence:Assistant:ProcessInBackground` y `Arca:Robot:ProcessInBackground` (hoy omitidos en la prueba de reposo).
- **Test que lo atraparía:**
  `HelpdeskRemovalGuideTests.The_final_search_finds_only_files_the_guide_tells_to_edit` (ya falla hoy al correr `ArchitectureTests` sobre lo commiteado); adicionalmente, que `HelpdeskRemovalGuideTests` (y un equivalente en `ArcaFamilyBoundaryTests` o `ModuleBoundaryTests`) incluya `git ls-files --cached --others --exclude-standard` para que detecte infracciones en archivos nuevos antes del `git add`.

---

### V2 — Bucle infinito de `0 ms` en Wolverine en las cinco colas de MW4 (tanto en `DeferActivation` sin errores como ante fallas en `ReserveAsync`)

- **Gravedad:** **Alta** (MW4 · `AB-297`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Domain/Modules/BusinessForms/BusinessFormPublicationOperation.cs:70-71, 109-114`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormPublicationReader.cs:15-24`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormPublicationProcessor.cs:35-39, 50-54`
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormPublicationRoundService.cs:18-24`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Messaging/FormPublicationsPendingHandler.cs:13-20`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormActionProcessor.cs:43-46, 75-78` y `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormActionRoundService.cs:17-25`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormDocumentRereadProcessor.cs:137-140` y `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormDocumentRereadRoundService.cs:17-25`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppFlowProcessor.cs:38-41, 52-56` y `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowRoundService.cs:16-24`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppFlowDeprecationProcessor.cs:38-41, 52-56` y `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowDeprecationRoundService.cs:25-54`
- **Escenario:**
  1. **Sin ninguna falla técnica (`DeferActivation`):** Una operación `ActivationPending` reserva su lease de 2 min a las `10:00` (`LeaseExpiresAtUtc = 10:02`, `BusinessFormPublicationOperation.cs:70-71`) y difiere la activación con `DeferActivation(10:00)` (`líneas 109-114`), que fija `NextCheckAtUtc = 10:05` **sin limpiar `LeaseExpiresAtUtc`**. A las `10:02`, Wolverine ejecuta la revisión programada: `ListDueIdsAsync` no toma la fila porque `NextCheckAtUtc = 10:05 > 10:02`, pero `FindNextCheckAtAsync` evalúa `value.LeaseExpiresAtUtc ?? value.NextCheckAtUtc ?? value.AcceptedAtUtc` (`FormPublicationReader.cs:21-22`), obtiene `10:02 <= now`, `FormPublicationRoundService` devuelve `TimeSpan.Zero` y `FormPublicationsPendingHandler` republica un sobre nuevo sin demora (`0 ms`). Durante **3 minutos seguidos (`10:02` a `10:05`)** la cola `form-publications` entra en un spin-loop infinito de `0 ms` contra PostgreSQL.
  2. **Con error o `Result.Failure` durante `ReserveAsync`:** Los cinco `*Processor` de MW4 absorben cualquier excepción o `Result.Failure` al reservar una fila vencida sin avanzar su `LeaseExpiresAtUtc`/`NextCheckAtUtc` ni informar falla al `*RoundService`. Acto seguido, `FindNext*Async` vuelve a ver esa misma fila con instante `<= nowUtc`, el `*RoundService` devuelve `TimeSpan.Zero` y el `*PendingHandler` publica inmediatamente otro sobre durable con `0 ms`, esquivando `RetryWithCooldown`/`ScheduleRetry` de Wolverine y saturando CPU y PostgreSQL.
- **Propuesta:**
  1. Limpiar `LeaseExpiresAtUtc = null` en `BusinessFormPublicationOperation.DeferActivation`, y en `FormPublicationReader.FindNextCheckAtAsync` (y `WhatsAppFlowReader.FindNextPublicationCheckAtAsync`) calcular la próxima fecha exactamente con el complemento del predicado de `ListDue*Async` (si `NextCheckAtUtc > now`, esa espera gobierna cuando el lease ya venció).
  2. Hacer que los `*Processor` informen si procesaron o fallaron, o imponer en los `*RoundService` una espera mínima de respaldo (`FallbackRetryDelay`, p. ej. `30 s`, como en `ArcaVoucherRoundService`) cuando `FindNext*Async <= nowUtc` después de una pasada que no logró avanzar ninguna fila, o propagar excepción sanitizada para delegar en el backoff de Wolverine.
- **Test que lo atraparía:**
  - En `BusinessFormPublicationOperationTests` / `FormPublicationsPendingTests`: diferir la activación de una operación `ActivationPending`, avanzar `FakeTimeProvider` `2 min + 1 s` y verificar que `FormPublicationRoundService.RunAsync` devuelve `~3 min` y **nunca** `TimeSpan.Zero`.
  - En `Application.UnitTests`: para cada uno de los cinco `*RoundService` de MW4, simular un `*Processor` que no avanza la fila vencida (`FindNext*Async` sigue devolviendo `<= nowUtc`) y verificar que `RunAsync` aplica backoff o lanza excepción sanitizada en vez de devolver `TimeSpan.Zero`.

---

### V3 — Mensajes y trazas crudas de excepciones de terceros escapan de ocho handlers de Wolverine a `wolverine.wolverine_dead_letters` en claro (`H10`)

- **Gravedad:** **Alta** (MW4 y MW5 · `AB-297`, `AB-298`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormPublicationRoundService.cs:14-24`
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormActionRoundService.cs:15-26`
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormDocumentRereadRoundService.cs:15-26`
  - `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowRoundService.cs:14-24`
  - `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowDeprecationRoundService.cs:23-54`
  - `src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskDispatchRoundService.cs:25-77`
  - `src/ArquitecturaBase.Application/Modules/Arca/Services/Invoicing/ArcaVoucherRoundService.cs:18-38`
  - `src/ArquitecturaBase.Application/Modules/Arca/Services/Connection/ArcaPlatformRobotRoundService.cs:15-26`
  - Contraste con MW3: `src/ArquitecturaBase.Application/Services/Emails/EmailDeliveryRoundService.cs:36-39`
- **Escenario:**
  El ADR 0039 (§5 y `H10`) y `src/ArquitecturaBase.Infrastructure/Messaging/AGENTS.md:11` establecen que *«ninguna excepción de terceros sale con su texto»* de un handler de Wolverine, porque al agotar reintentos `MoveToErrorQueue()` guarda `exception_message` y la pila en texto plano en `wolverine.wolverine_dead_letters` hasta su expiración.
  Mientras MW3 sanitizó `EmailDeliveryRoundService.RunAsync` (`catch (Exception ex) when (ex is not OperationCanceledException) { throw new InvalidOperationException($"... ({ex.GetType().Name})."); }`), **ninguno** de los 8 `*RoundService` ni sus `*PendingHandler` agregados en MW4 y MW5 sanitiza excepciones. Las consultas sin `try/catch` en `ListDue*Async` (`FormActionProcessor.cs:25`, `FormDocumentRereadProcessor.cs:29`, `HelpdeskDispatchProcessor.cs:53`, `ArcaVoucherProcessor.cs:31, 45, 71`, `ArcaRobotProcessor.cs:46`) y todas las llamadas a `FindNext*Async` / `ListDeprecationScheduleAsync` dejan escapar `NpgsqlException`, `TimeoutException`, `JsonException`, etc. con su `Message` completo y stack trace hacia los logs de error de Wolverine y `wolverine.wolverine_dead_letters`.
- **Propuesta:**
  Agregar una frontera única de sanitización para todos los handlers de Wolverine (middleware/política común en `MessagingRegistration` o helper invocado por cada `*Handler`, análogo a `HangfireJobRunner` + `SanitizedFailedStateFilter`), además de conservar excepciones sin `InnerException` y con sólo `ex.GetType().Name`.
- **Test que lo atraparía:**
  Un test en `Application.UnitTests` o `Api.IntegrationTests` que recorra por reflexión todos los `*Handler` de `Infrastructure`, inyecte un doble del `*Service` que lance `new InvalidOperationException("secreto-cliente@ejemplo.com")` (o una excepción de terceros como `NpgsqlException`) y compruebe que la excepción que recibe Wolverine sólo expone el nombre del tipo y ningún fragmento del `Message` original ni `InnerException`, verificando en PostgreSQL que `wolverine.wolverine_dead_letters.exception_message` no contiene el secreto.

---

### V4 — Relecturas de documentos (`FormDocumentReread`) quedan huérfanas permanentemente en tres caminos y `RereadThrowIds` cuenta fallas no consecutivas

- **Gravedad:** **Alta** (MW4 · `AB-297`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormDocumentProposalReader.cs:38-70`
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormDocumentRereadRoundService.cs:15-26`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormDocumentRereadProcessor.cs:25-44, 59-72`
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Messaging/FormDocumentRereadStartup.cs:29-37`
  - `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormDocumentRereadService.cs:88-107`
  - `src/ArquitecturaBase.Domain/Modules/BusinessForms/Documents/FormDocumentProposal.cs:148-175`
  - `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261208040709_AddFormDocumentProposalRereadThrows.cs:11-26`
  - `tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms/FormDocumentRereadsPendingTests.cs:422-429`
- **Escenario:**
  1. **Extracciones ya enviadas a IA ignoradas por `FindNextRereadAtAsync`:** Cuando `RereadAsync` envía un documento a `forms-documents`, `RecordAsync` lo quita de `PendingRereadIds` y deja `ExtractionRequestId != null` en `FormReceivedDocuments`. Sin embargo, `FindNextRereadAtAsync` (`FormDocumentProposalReader.cs:57-70`) **sólo** inspecciona propuestas con `PendingRereadIds.Length > 0`:
     - *(a)* Si al llegar el único aviso `IAssistantOperationCompletionSignal` del cierre del turno, `ApplyAsync` sufre una falla transitoria (`operations.GetAsync` devuelve error transitorio en `FormReceivedDocumentExtractionService.cs:125`, o `StepAsync` absorbe un error transitorio de base en `FormDocumentRereadProcessor.cs:34-36, 70`), `FindNextRereadAtAsync` devuelve `null`. Como el turno de IA ya cerró, nunca habrá segunda señal y el documento queda en `"reading"` hasta que alguien lo abra a mano o venza a los 7 días.
     - *(b)* Al arrancar, `FormDocumentRereadStartup.cs:33-37` publica un único `FormDocumentRereadsPending` cuando `ListRereadingDocumentIdsAsync(1)` encuentra al menos una extracción pendiente de aplicar. Si había más de `20` (`BatchSize`), la primera vuelta aplica `20`, `FindNextRereadAtAsync` devuelve `null` y los documentos `21+` nunca se aplican.
  2. **Bloqueo cruzado perpetuo por desajuste de `ChannelVersions` entre `ListRereadsDueAsync` y `FindNextRereadAtAsync`:** En `FormDocumentProposalReader.cs:44-45`, `ListRereadsDueAsync` bloquea una propuesta si *otra* propuesta del mismo `ActorUserId` tiene `other.PendingRereadIds.Length > 0 && other.RereadAfterUtc > nowUtc` **sin exigir que `other` esté en `ChannelVersions`**, mientras que `FindNextRereadAtAsync` (`líneas 64-69`) **sí** exige `ChannelVersions`. Si la Propuesta 1 queda diferida hasta medianoche por cuota diaria, el usuario da de baja ese formulario y publica un segundo formulario (Propuesta 2, `RereadAfterUtc == null`), `ListRereadsDueAsync` devuelve `[]` (bloqueada por Propuesta 1) y `FindNextRereadAtAsync` devuelve `null` (Propuesta 1 fuera de `ChannelVersions`, Propuesta 2 con `RereadAfterUtc == null`), dejando a la Propuesta 2 **huérfana para siempre**.
  3. **`RereadThrowIds` acumula excepciones no consecutivas y el test de integración falsea la espera:** El DDL de `20261208040709_AddFormDocumentProposalRereadThrows` es aditivo (`uuid[]` nullable, apto para dos versiones en convivencia), pero en `FormDocumentRereadService.RecordAsync` (`líneas 96-102`) + `FormDocumentProposal.DeferReread` (`líneas 148-156`), un diferimiento normal sin excepción (p. ej. `429` de cuota o capacidad de IA) **no limpia las marcas previas de `documentId` en `RereadThrowIds`** (a diferencia del `throws.TryRemove` del `BackgroundService` anterior cuando `recorded == true`). Tres excepciones aisladas separadas por horas de esperas normales de cuota suman 3 entradas y descartan el documento como `ExtractionUnavailable`, rompiendo la regla de «tres veces seguidas». Además, en `FormDocumentRereadsPendingTests.cs:422-429`, `HoldAdvancingRereadProcessor` ejecuta `factory.Clock.Advance(Hold)` *adentro* de `ProcessNextAsync`, antes de que `FormDocumentRereadRoundService` calcule `nextAtUtc - timeProvider.GetUtcNow().UtcDateTime`, por lo que la vuelta devuelve `TimeSpan.Zero` y el test nunca ejercita de verdad `DelayedFor(1 min)`.
- **Propuesta:**
  1. Si `ProcessNextAsync` llenó el lote de `ListRereadingDocumentIdsAsync` (`== BatchSize`) o alguna aplicación de extracción falló de forma transitoria/quedó en vuelo sin cierre, devolver en `FormDocumentRereadRoundService` una reprogramación (`TimeSpan.Zero` si quedó lote lleno listo, o espera de respaldo de `30–60 s` si falló `ApplyAsync`).
  2. Filtrar `other` en `ListRereadsDueAsync` también por `ChannelVersions` con lectura activa (solo una propuesta publicable puede retener el turno del actor).
  3. Pasar `documentId` a `DeferReread(Guid documentId, DateTime retryAtUtc)` para limpiar sus ocurrencias en `RereadThrowIds`, y en `FormDocumentRereadsPendingTests` avanzar el reloj fuera del procesador o usar el reloj real de reprogramación.
- **Test que lo atraparía:**
  - Integración con `25` extracciones ya completadas antes de `FormDocumentRereadStartup`: verificar que se aplican las `25` sin intervención manual.
  - Integración con Propuesta 1 diferida + formulario 1 dado de baja + Propuesta 2 recién publicada por el mismo actor: verificar que la Propuesta 2 se relee de inmediato.
  - Unitario en `FormDocumentProposalTests`: secuencia `RecordRereadThrow` → `DeferReread` → `RecordRereadThrow` → `DeferReread` → `RecordRereadThrow` nunca alcanza el umbral de 3 fallas consecutivas.

---

### V5 — Vulnerabilidad CSRF en todos los `POST` del panel `/hangfire`, agravada por `SameSite=Lax` entre subdominios hermanos de clientes (`PR6`)

- **Gravedad:** **Alta** (MW6 · `AB-299`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Api/Hosting/HangfireDashboardExtensions.cs:20-38`
  - `src/ArquitecturaBase.Infrastructure/Identity/IdentityRegistration.cs:30-35`
  - `src/ArquitecturaBase.Api/Hosting/SecurityHeadersExtensions.cs:24-44`
  - `src/ArquitecturaBase.Api/Program.cs:54-60, 177`
  - `tests/ArquitecturaBase.Api.IntegrationTests/Jobs/HangfireDashboardTests.cs:73, 139`
- **Escenario:**
  El panel `/hangfire` se autentica exclusivamente mediante la cookie `IdentityConstants.ApplicationScheme` (`SameSite=Lax`, `IdentityRegistration.cs:34`) con `Permissions.Settings.Manage`. A diferencia de `/account` (protegido contra CSRF porque sólo acepta `application/json` y rechaza formularios con `415`, `SpaHostingTests.cs:54-64`), los endpoints mutantes de Hangfire (`/hangfire/recurring/trigger`, `/hangfire/recurring/remove`, `/hangfire/jobs/enqueued/delete`, `/hangfire/jobs/failed/requeue`, etc.) aceptan `application/x-www-form-urlencoded`.
  En `Hangfire.AspNetCore` `1.8.25`, `AspNetCoreDashboardMiddleware.Invoke` mantiene `IgnoreAntiforgeryToken = false`, pero resuelve `httpContext.RequestServices.GetService<IAntiforgery>()` como servicio **opcional**: como `Program.cs` registra `AddControllers()` sin `AddAntiforgery()`, `GetService<IAntiforgery>()` devuelve `null` y Hangfire **omite en silencio toda verificación CSRF**. Prueba directa: `HangfireDashboardTests.cs:73, 139` hace `POST /hangfire/stats` con `new FormUrlEncodedContent([])` sin token ni cookie antiforgery y obtiene `200 OK`.
  Con el esquema de dominios por cliente de `PR6` (`<cliente>.<dominio-del-titular>`, `docs/plans/2026-11-27-produccion-por-cliente.md:35`), todas las instalaciones comparten el mismo sitio registrable (`eTLD+1`): para el navegador, un `POST` con `<form>` o `fetch` desde `cliente-a.<dominio>` hacia `https://cliente-b.<dominio>/hangfire/recurring/remove` es **same-site**, por lo que envía la cookie `SameSite=Lax` del administrador y permite eliminar o disparar en ráfaga cualquier job de `cliente-b` (la directiva `form-action 'self'` de la CSP de `cliente-b` sólo restringe formularios originados en documentos de `cliente-b`, no los enviados desde otro origen).
- **Propuesta:**
  Registrar `builder.Services.AddAntiforgery(options => { options.Cookie.HttpOnly = true; options.Cookie.SecurePolicy = CookieSecurePolicy.Always; options.Cookie.SameSite = SameSiteMode.Strict; });` en `HangfireDashboardExtensions` / `Program.cs`. Con `IAntiforgery` presente en DI, `Hangfire.AspNetCore` emite automáticamente `<meta name="csrf-token">` + cookie antiforgery en `GET /hangfire` y exige `IsRequestValidAsync` en todo `POST` bajo `/hangfire`.
- **Test que lo atraparía:**
  En `HangfireDashboardTests`: verificar que un `POST /hangfire/recurring/trigger` (y `POST /hangfire/stats`) autenticado con cookie de administrador pero **sin** token antiforgery responde `403 Forbidden`, y que al incluir la cookie y el token antiforgery emitidos por `GET /hangfire` responde `200 OK`.

---

### V6 — Los jobs de Hangfire en `FailedState` nunca vencen a los 7 días pese a `H10` y `backend.md`, y `HangfireRecurringJobRegistrar` deja jobs recurrentes huérfanos en PostgreSQL

- **Gravedad:** **Media** (MW6 · `AB-299`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Jobs/JobsRegistration.cs:74-82`
  - `src/ArquitecturaBase.Infrastructure/Jobs/HangfireStateFilters.cs:39-46`
  - `src/ArquitecturaBase.Infrastructure/Jobs/HangfireRecurringJobRegistrar.cs:14-24`
  - `tests/ArquitecturaBase.Api.IntegrationTests/Jobs/HangfireJobsTests.cs:114-129`
  - `docs/architecture/backend.md:49`
- **Escenario:**
  1. **`FailedState` queda con `expireat IS NULL` para siempre:** En `Hangfire.Core` `1.8.25` (verificado sobre el IL de `FailedState.get_IsFinal` y `StateMachine`), Hangfire sólo aplica `transaction.ExpireJob(jobId, context.JobExpirationTimeout)` cuando `context.NewState.IsFinal == true`, y ejecuta `transaction.PersistJob(jobId)` (`expireat = NULL`) cuando `IsFinal == false`. Mientras `SucceededState.IsFinal` y `DeletedState.IsFinal` son `true`, **`FailedState.IsFinal` es `false`**, y `new AutomaticRetryAttribute { Attempts = 3 }` (`JobsRegistration.cs:78`) usa por defecto `OnAttemptsExceeded = AttemptsExceededAction.Fail`. Todo job fallido tras sus 3 reintentos permanece indefinidamente en `hangfire.job` y `hangfire.state` (`expireat IS NULL`), contradiciendo `H10` y `docs/architecture/backend.md:49` (*«excepciones sanitizadas en `hangfire.state` y vencimiento a 7 días»*). `HangfireJobsTests.cs:126` sólo comprobó `WaitForExpireAtAsync` sobre `okJobId` (`Succeeded`), nunca sobre `failedJobId`.
  2. **Jobs recurrentes huérfanos al apagar configuración o retirar un módulo:** `HangfireRecurringJobRegistrar.RegisterAll()` (`HangfireRecurringJobRegistrar.cs:17-23`) sólo llama `AddOrUpdate` sobre los `IHangfireRecurringJob` presentes en DI y nunca remueve de PostgreSQL los `recurring-jobs` que ya no están registrados. Si una instalación apaga `Helpdesk:Jira:BaseUrl` después de haber corrido una vez (`HelpdeskInfrastructureRegistration` deja de registrar `HelpdeskClosedRequestRetentionJob`) o retira un módulo siguiendo `quitar-*.md`, la entrada sigue en `hangfire.set`/`hangfire.hash` disparándose en cada cron y fallando al intentar resolver un tipo no registrado o eliminado.
- **Propuesta:**
  1. En `HangfireJobExpirationFilter.OnStateApplied`, si `context.NewState is FailedState`, llamar explícitamente `transaction.ExpireJob(context.BackgroundJob.Id, timeout)` (o configurar `AutomaticRetryAttribute { Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete }`).
  2. En `HangfireRecurringJobRegistrar.RegisterAll()`, leer `connection.GetRecurringJobs()` y ejecutar `manager.RemoveIfExists(stored.Id)` para todo `stored.Id` que no pertenezca al conjunto actual de `IHangfireRecurringJob`.
- **Test que lo atraparía:**
  En `HangfireJobsTests`: (a) exigir `WaitForExpireAtAsync(storage, failedJobId)` en `~7 días` además de `okJobId`; (b) sembrar un `recurring-job` obsoleto en `RecurringJobManager`, ejecutar `RegisterAll()` y comprobar que desapareció de `connection.GetRecurringJobs()`.

---

### V7 — Defectos en `FindNextDueAtAsync` de Soporte y en `ListDueSequencesAsync` / drenaje de ARCA

- **Gravedad:** **Media** (MW5 · `AB-298`)
- **Archivo y línea:**
  - Soporte: `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Readers/HelpdeskRequestReader.cs:96-149`, `src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskClassificationService.cs:69-83, 128-129`, `src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs:462-475`
  - ARCA: `src/ArquitecturaBase.Infrastructure/Modules/Arca/Persistence/Readers/Invoicing/ArcaVoucherReader.cs:21-32, 50-73`, `src/ArquitecturaBase.Application/Modules/Arca/Services/Invoicing/ArcaVoucherRoundService.cs:20-37`
- **Escenario:**
  1. **Soporte — regreso del sondeo cada 3 s en memoria cuando `Attempts > 0` y pérdida del reenvío al reiniciar:**
     - Si en el primer intento (`Attempts == 0`, `ClassificationState == Undecided`) `ListClassificationOptionsAsync` sufre un fallo transitorio de Jira (`429`/`503`, `HelpdeskClassificationService.cs:69-74`), el intento cierra como `Failed` e incrementa `Attempts = 1`. En el reintento siguiente Jira responde, se guarda `ClassificationState = Requested` conservando `Attempts == 1`, y `AwaitClassification` fija `NextAttemptAtUtc = now + 3 s` (`ClassificationRecheckDelay`). Como `HelpdeskRequestReader.FindNextDueAtAsync` (`líneas 126 y 135`) filtra **`request.Attempts == 0`**, `dueRequest` incluye esa fila (`NextAttemptAtUtc = now + 3 s`, que es `<= MaxInMemoryWait` de `5 s`) y `oldestClassificationRequested` ignora su tope de `1 min`: `HelpdeskDispatchRoundService` vuelve a hacer `Task.Delay(3 s)` en bucle dentro del handler reescribiendo PostgreSQL cada 3 s durante todo el minuto.
     - Además, si el proceso cae entre `steps.RequestAsync` (que ya commiteó `ClassificationState = Requested`) y `SubmitAsync` (`Attempts == 0`), al arrancar `HelpdeskDispatchStartup` consulta `FindNextDueAtAsync`, que posterga el aviso hasta `ClassificationRequestedAtUtc + 1 min`; cuando despierta, `timedOut` ya es `true` (`HelpdeskClassificationService.cs:118, 129`), por lo que jamás reenvía la operación a IA dentro del minuto y el ticket sale sin clasificar.
     - Por último, `ListDueIdsAsync` (`líneas 99-106`) no excluye `ClassificationState == Requested` antes del minuto, así que cualquier otro aviso en `helpdesk-dispatch` pasados 3 s re-reserva innecesariamente los pedidos que esperan señal de IA.
  2. **ARCA — inanición (`starvation`) por secuencias en `NeedsReview` y espera extra de 30 s tras reconciliar:**
     - Mientras `ArcaVoucherReader.FindNextDueAtAsync` (`líneas 55-64`) excluye secuencias con `LeaseUntilUtc > nowUtc` o con `PendingVoucherId` en `NeedsReview`, **`ListDueSequencesAsync(nowUtc, limit)` (`líneas 21-32`) no excluye ninguna de las dos** y toma `.OrderBy(x => x.Oldest).Take(BatchSize)`. Si `BatchSize` secuencias viejas quedan frenadas esperando revisión humana (`NeedsReview`) con otro comprobante `Queued` detrás, ocupan todo el lote de `ListDueSequencesAsync` en cada vuelta (`ReserveAsync` entra, choca contra `NeedsReview` tras incrementar `sequence.Fence` y sale), dejando en **inanición indefinida** a secuencias nuevas de otros puntos de venta o tipos de comprobante y despertando cada `30 s` (`FallbackRetryDelay`).
     - Además, en `ArcaVoucherRoundService.cs:20-26, 36`, cuando `ReconcileAsync` destraba una secuencia sin llamar a `RequestAuthorizationAsync` ni guardar un PDF en esa misma pasada (p. ej. `DateRefused` libera el número), `askedForCae` y `stored` quedan en `false`: el `do/while` corta y demora `30 s` (`FallbackRetryDelay`) al siguiente comprobante de la secuencia que ya estaba listo para salir.
- **Propuesta:**
  1. En `HelpdeskRequestReader`: quitar `request.Attempts == 0` de las líneas `126` y `135` (toda clasificación `Requested` sin `TicketKey` espera a `IAssistantOperationCompletionSignal` o a su tope `ClassificationRequestedAtUtc + classificationWait`), y aplicar el mismo predicado en `ListDueIdsAsync` para no reservarla antes del minuto salvo cuando llega explícitamente por `ClassifiedRequestId`.
  2. En `ArcaVoucherReader.ListDueSequencesAsync`: aplicar en SQL los mismos filtros `!HasActiveLease` y `PendingStatus != ArcaVoucherStatus.NeedsReview` que ya usa `FindNextDueAtAsync`, y reportar progreso desde `ArcaVoucherProcessor` cuando la reconciliación cierra o destraba el pendiente.
- **Test que lo atraparía:**
  - Soporte: test en `HelpdeskDispatchRoundServiceTests` / `HelpdeskRequestPersistenceTests` con un pedido que falló en opciones en el intento 1 (`Attempts = 1`) y pidió clasificación en el intento 2, comprobando que `FindNextDueAtAsync` devuelve `ClassificationRequestedAtUtc + 1 min` y nunca `+ 3 s`.
  - ARCA: test en `ArcaVouchersPendingTests` con `BatchSize` secuencias antiguas cuyo `PendingVoucherId` está en `NeedsReview` (y tienen otro comprobante en cola) más una secuencia nueva lista, verificando que la secuencia nueva emite el CAE en el acto y que luego `FindNextDueAtAsync` devuelve `null`.

---

### V8 — Brechas en `IAssistantOperationCompletionSignal`, registro `Disabled` dependiente del orden en DI y doble barrido completo en retiro de Flows

- **Gravedad:** **Media** (MW4 y MW6 · `AB-297`, `AB-299`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantRetentionService.cs:23-33, 64`
  - `src/ArquitecturaBase.Application/DependencyInjection.cs:49`
  - `src/ArquitecturaBase.Application/Interfaces/Channels/AGENTS.md:12`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppFlowReader.cs:30-66`
  - `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowDeprecationRoundService.cs:23-54`
  - `docs/reviews/2026-12-07-antigravity-mw4-a-mw7.md:21, 40`
- **Escenario:**
  1. **Reconciliación y purga de respaldo sin señal:** `AiAssistantRetentionService.ReconcileExpiredBatchAsync` (`líneas 23-33`, corrido cada hora por `AiAssistantRetentionJob`) y `PurgeBatchAsync` (`línea 64`, cancelación de turnos de cuentas eliminadas) cierran turnos activos a estado terminal **sin** notificar a `IEnumerable<IAssistantOperationCompletionSignal>`. Si el sobre programado `AiAssistantTurnDue` se demoró o perdió, cuando corra verá el turno ya terminal (`AiAssistantDispatchService.cs:264`) y tampoco notificará: WhatsApp, Documentos recibidos y Soporte pierden el aviso de cierre.
  2. **`TryAddSingleton` + `TryAddEnumerable` en DI:** `Application/DependencyInjection.cs:49` registra `services.TryAddSingleton<IAssistantOperationCompletionSignal, DisabledAssistantOperationCompletionSignal>()`, mientras los tres módulos registran sus señales con `TryAddEnumerable`. Contradice `Application/Interfaces/Channels/AGENTS.md:12` (*«no inventar un adaptador apagado por simetría»* para puertos consumidos como colección) y hace que el contenido de `IEnumerable<IAssistantOperationCompletionSignal>` dependa del orden entre `AddApplication()` y los registros de módulos.
  3. **Desalineación entre el informe y el código real en retiro de Flows:** El informe de implementación (`2026-12-07-antigravity-mw4-a-mw7.md:21, 40`) afirma haber creado `FindNextOpenSessionExpiryForUnusedAsync`, método que no existe en el código. En su lugar se agregó `ListDeprecationScheduleAsync` (`WhatsAppFlowReader.cs:34-59`), que lee sin límite (`Take`) **todos** los `WhatsAppFlowBindings` publicados no retirados (incluidos formularios activos), ejecutándose **dos veces en cada ronda** (`WhatsAppFlowDeprecationService.DeprecateDueAsync` y luego `WhatsAppFlowDeprecationRoundService.RunAsync`), y dejando `IWhatsAppFlowReader.ListDueDeprecationBindingsAsync` (`WhatsAppFlowReader.cs:30-32, 61-66`) como código muerto en producción.
- **Propuesta:**
  1. Notificar a `IEnumerable<IAssistantOperationCompletionSignal>` en `AiAssistantRetentionService` dentro de la misma `IUnitOfWork` cuando un turno de canal pasa de activo a terminal.
  2. Quitar `DisabledAssistantOperationCompletionSignal` de `Application/DependencyInjection.cs` (sin consumidores instalados, `IEnumerable<IAssistantOperationCompletionSignal>` ya se inyecta vacío).
  3. Hacer que `DeprecateDueAsync` calcule y devuelva la próxima fecha de retiro en una sola pasada y eliminar `ListDueDeprecationBindingsAsync` si ya no tiene uso.
- **Test que lo atraparía:**
  Unitario en `AiAssistantRetentionServiceTests`: reconciliar un turno vencido de `helpdesk-classification` / `forms-documents` / `whatsapp-assistant` y verificar que el espía de `IAssistantOperationCompletionSignal` recibe el cierre con su `ChannelId` y `RequestId`.

---

### V9 — `BackgroundPollingTests` pasa en verde ante cuatro formas directas de agregar una espera fija o un worker de sondeo

- **Gravedad:** **Media** (MW7 · `AB-300`)
- **Archivo y línea:**
  - `tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingTests.cs:19-22, 99-176`
  - `tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingControls.cs:8-74`
  - `tests/ArquitecturaBase.ArchitectureTests/Support/CallSites.cs:47-50`
- **Escenario:**
  Al poner a prueba si `BackgroundPollingTests` falla de verdad cuando alguien agrega una espera fija, aparecen cuatro puntos ciegos por los que la suite da **100 % verde**:
  1. **Delegación a cualquier clase no-`IHostedService` en `Infrastructure` o `Api`:** `HostedServiceViolations` (`líneas 119-125`) sólo busca llamadas cuyo `call.Owner == fullName` (el propio tipo `IHostedService`, sin seguir llamadas a otros tipos), y `ApplicationWaitViolations` (`línea 95`) sólo inspecciona `ArquitecturaBase.Application`. Agregar `await Task.Delay(TimeSpan.FromSeconds(5), ct)` o `new PeriodicTimer(...)` en **cualquier `*Processor`, servicio o helper de `Infrastructure` o `Api`** (donde viven todos los procesadores invocados por workers) pasa completamente inadvertido.
  2. **Implementar `IHostedService` directo en vez de heredar de `BackgroundService`:** La regla de workers de vida larga no declarados (`línea 129`: `if (typeof(BackgroundService).IsAssignableFrom(type))`) ignora las clases que implementan `IHostedService` directamente. Un `internal sealed class MyPoller : IHostedService` con `Timer` pasa en verde sin ser `*Startup` ni estar en `InMemoryChannelWorkers`.
  3. **Otras primitivas de espera fija (incluido `TimeProvider.CreateTimer`, estándar del repositorio):** Sólo detecta `System.Threading.Tasks.Task::Delay` y `System.Threading.PeriodicTimer` (`líneas 19-21`). No detecta `System.TimeProvider::CreateTimer`, `System.Threading.Timer`, `System.Timers.Timer`, `System.Threading.Thread::Sleep`, `System.Threading.WaitHandle::WaitOne` ni esperas con `CancellationTokenSource(TimeSpan)` / `CancelAfter`.
  4. **Exenciones abiertas por sufijo de nombre:** Cualquier tipo de `Application` cuyo nombre termine en `RoundService` (`línea 165`) queda exento para usar `Task.Delay` sin comprobar que sea invocado por un handler de Wolverine, y cualquier `BackgroundService` terminado en `Startup` (`línea 131`) queda exento sin comprobar que no contenga un bucle de sondeo sin `Task.Delay`.
- **Propuesta:**
  1. Extender el escaneo de primitivas de espera/temporizadores a **todos los tipos** de `Application`, `Infrastructure` y `Api` (no sólo `IHostedService`), con inventario explícito y con motivo de las únicas excepciones válidas.
  2. Cambiar `typeof(BackgroundService).IsAssignableFrom(type)` en `línea 129` por `typeof(IHostedService).IsAssignableFrom(type)` (declarando explícitamente cualquier `IHostedService` de arranque legítimo como `WhatsAppWebhookOffNotice`).
  3. Incluir en las primitivas prohibidas `System.TimeProvider::CreateTimer`, `System.Threading.Timer`, `System.Timers.Timer`, `System.Threading.Thread::Sleep` y `System.Threading.WaitHandle::WaitOne`.
  4. Verificar que los únicos `*RoundService` exentos en `Application` sean las implementaciones de contratos inyectados por un `*Handler` de Wolverine.
- **Test que lo atraparía:**
  Sumar en `BackgroundPollingControls.cs` controles negativos para: (a) un `BackgroundService` que llama a `ControlHelperProcessor.WaitAsync` con `Task.Delay`; (b) un `ControlTimerHostedService : IHostedService` con `TimeProvider.CreateTimer`; y (c) un `ControlSleepService` con `Thread.Sleep`; exigiendo que `BackgroundPollingTests` los detecte a todos.

---

### V10 — `ResilientHangfireLogProvider` pisa estado estático de proceso (`LogProvider.SetCurrentLogProvider`), deja mudos los logs de hosts sobrevivientes y debilita la prueba de reposo

- **Gravedad:** **Media** (MW7 · `AB-300`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Jobs/JobsRegistration.cs:45-51`
  - `src/ArquitecturaBase.Infrastructure/Jobs/ResilientHangfireLogProvider.cs:14-50`
  - `src/ArquitecturaBase.Infrastructure/Jobs/AGENTS.md:7`
  - `tests/ArquitecturaBase.Api.IntegrationTests/Support/AGENTS.md:14`
  - `tests/ArquitecturaBase.Api.IntegrationTests/Messaging/WolverineHealthTests.cs:90-124, 162-165`
- **Escenario:**
  1. **Secuestro y apagón permanente de logs entre hosts en un mismo proceso:** `JobsRegistration.cs:45-50` llama `global.UseLogProvider(...)` y `LogProvider.SetCurrentLogProvider(...)`, mutando un único campo estático global de proceso (en contradicción directa con `Infrastructure/Jobs/AGENTS.md:7`: *«Prohibido leer o escribir `JobStorage.Current`, `GlobalConfiguration.Configuration` o `RecurringJob.*`: se pisan entre hosts de tests en paralelo»*, donde `ApiTestCollectionFactory` corre hasta 32 colecciones con `ApiFactory` a la vez en el mismo proceso). Cuando un host temporal B (`WithWebHostBuilder`) arranca, sobrescribe `LogProvider` con su `ResilientHangfireLogProvider(HostB.LoggerFactory)`; al cerrarse el `await using` de B, `LogProvider` queda apuntando al proveedor dispuesto de B, que absorbe `ObjectDisposedException` devolviendo `NoOpLog.Instance` (`false`) y **silencia el 100 % de los logs de Hangfire de todos los hosts sobrevivientes** (cuyo singleton `IJobFilterProvider` ya fue creado y no vuelve a llamar `SetCurrentLogProvider`). Además, no existe un test de arquitectura equivalente a `MessagingBoundaryTests` que prohíba `JobStorage.Current`, `GlobalConfiguration` y `RecurringJob.*`.
  2. **Tres huecos en `WolverineHealthTests.Idle_background_rounds_emit_zero_information_log_lines`:**
     - Corre en `[Collection(ApiTestGroup.Name)]` en paralelo con otras 31 colecciones: cualquier otro test que levante un host temporal durante sus 36 s le roba el `LogProvider` estático de Hangfire a `IdleLogCapture`, pudiendo producir un verde falso.
     - Graba durante `33 s` (`[3 s, 36 s]`, `líneas 117-121`), menos que los `60 s` de `QueuePollInterval` y `SchedulePollingInterval` de Hangfire (`JobsRegistration.cs:37, 64`), por lo que **no alcanza a medir ni un solo ciclo ocioso del scheduler/cola de Hangfire**.
     - `IsTrackedCategory` (`líneas 162-165`) exige punto final (`"Wolverine."`, `"Hangfire."`), dejando afuera las categorías exactas `"Wolverine"` / `"Hangfire"` y las consultas SQL (`Microsoft.EntityFrameworkCore.Database.Command`).
- **Propuesta:**
  1. Implementar en `ResilientHangfireLogProvider` una pila thread-safe de `ILoggerFactory` vivos registrada con el ciclo de vida de cada host (`IDisposable` al cerrar el contenedor del host la retira y vuelve al `ILoggerFactory` vivo anterior, en lugar de quedar clavado en un `NoOpLog` muerto), y agregar `JobsBoundaryTests` en `ArchitectureTests` contra `JobStorage.Current`, `GlobalJobFilters.Filters` y `RecurringJob.*`.
  2. Mover `Idle_background_rounds_emit_zero_information_log_lines` a `AloneTestGroup`, medir al menos `65 s` para cubrir tanto Wolverine (`30 s`) como Hangfire (`60 s`), incluir `"Wolverine"` y `"Hangfire"` sin punto obligatorio en `IsTrackedCategory` y prender todos los módulos por `IApiTestModule` (ver **V1**).
- **Test que lo atraparía:**
  En `HangfireJobsTests`: arrancar `hostA` con `FakeLogCollector`, arrancar y disponer un `hostB` temporal, forzar un log de Hangfire en `hostA` y comprobar que el `FakeLogCollector` de `hostA` lo recibe (hoy queda en `0` por el `NoOpLog` de `hostB`).

---

### V11 — Opciones de fondo heredadas aún validadas o ignoradas en silencio, `WolverineHealthCheck` sin timeout propio ni log al fallar, y guías locales desactualizadas

- **Gravedad:** **Baja** (MW6 y MW7 · `AB-299`, `AB-300`)
- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/BusinessFormsInfrastructureRegistration.cs:48-49, 114-115`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppMessageRetentionService.cs:29`
  - `src/ArquitecturaBase.Infrastructure/Messaging/WolverineHealthCheck.cs:48-68`
  - `tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/AGENTS.md:5` y `tests/ArquitecturaBase.ArchitectureTests/Modules/Arca/AGENTS.md:3`
- **Escenario:**
  1. `BusinessFormsInfrastructureRegistration.cs:48-49, 114-115` sigue validando al arrancar `FormCatalogFeedWorkerOptions.PollInterval > TimeSpan.Zero` y `FormDocumentRereadWorkerOptions.PollInterval > TimeSpan.Zero`, propiedades que ya nadie lee. A su vez, `IdentityRetentionOptions.RunInBackground`, `WhatsAppMessageRetentionOptions.ApplyMessageRetentionInBackground` (`_ = _options;` en `WhatsAppMessageRetentionService.cs:29`), `ArcaCertificateNoticeOptions.RunInBackground` y `AiAssistantOptions.MaintenanceIntervalMinutes` siguen ligadas pero son ignoradas por sus jobs de Hangfire (si una instalación configura `IdentityRetention:RunInBackground=false` o `WhatsApp:ApplyMessageRetentionInBackground=false` creyendo apagar ese job puntual, Hangfire lo ejecuta igual).
  2. `WolverineHealthCheck.EvaluateAsync` (`WolverineHealthCheck.cs:48-68`) ejecuta `OpenAsync(CancellationToken.None)` y `ExecuteScalarAsync(CancellationToken.None)` sin timeout acotado propio (hasta `15 s + 30 s` por defecto en Npgsql), cachea `60 s` completos también un `catch (Exception)` transitorio de red o de arranque, y no emite ningún `[LoggerMessage]` `Warning` sanitizado (`ex.GetType().Name`) que explique en logs por qué `/health` devolvió la palabra `"Degraded"`.
  3. `tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/AGENTS.md:5` y `tests/ArquitecturaBase.ArchitectureTests/Modules/Arca/AGENTS.md:3` quedaron desactualizados respecto de los `StepCoordinators`, `InMemoryChannelWorkers` y `RequestBoundWaitServices` agregados en MW5 y MW7.
- **Propuesta:**
  Limpiar `PollInterval` muerto y respetar o retirar explícitamente los flags individuales heredados; envolver la consulta SQL de `WolverineHealthCheck` en un `CancellationTokenSource(TimeSpan.FromSeconds(5))` con `[LoggerMessage]` `Warning` sanitizado y ventana corta (`5–10 s`) para errores de conexión; y poner al día las dos guías `AGENTS.md` de `ArchitectureTests/Modules/{Helpdesk,Arca}`.
- **Test que lo atraparía:**
  Unitario/integración de `WolverineHealthCheck` contra conexión caída seguido de conexión sana verificando que registra un `Warning` sólo con `ExceptionType` y se recupera al expirar la ventana corta de error.

---

## Verificación punto por punto de los focos pedidos

1. **Migración `20261208040709_AddFormDocumentProposalRereadThrows`:** el esquema (`RereadThrowIds uuid[] NULL` en `FormDocumentProposals` + snapshot) es aditivo y compatible con convivencia de dos versiones (`MigrationCoexistenceTests` en verde), pero la lógica de dominio/servicio que escribe la columna (`FormDocumentRereadService.RecordAsync` + `FormDocumentProposal.DeferReread`) no resetea el contador ante diferimientos normales, convirtiendo «tres excepciones seguidas» en «tres excepciones acumuladas», y el test de integración adelanta el reloj antes de medir la reprogramación (**V4**).
2. **`IAssistantOperationCompletionSignal`:** bien desacoplado por `ChannelId` en `AiAssistantDispatchService`, pero omitido en los cierres por lote de `AiAssistantRetentionService` y registrado con un `TryAddSingleton` innecesario de `DisabledAssistantOperationCompletionSignal` (**V8**).
3. **`FindNextDueAtAsync` en Soporte y en ARCA:** ambos tienen defectos de borde reales — Soporte vuelve al bucle de `3 s` en memoria cuando `Attempts > 0` antes de pedir clasificación (y pierde el reenvío dentro del minuto tras un reinicio), mientras en ARCA `ListDueSequencesAsync` omite los filtros de `NeedsReview` y lease activo que sí tiene `FindNextDueAtAsync`, provocando inanición de secuencias nuevas (**V7**).
4. **Versión fijada de `Newtonsoft.Json`, `13.0.4`:** **correcto**. Verificado en `Hangfire.Core 1.8.25` (`.nuspec`): declara `Newtonsoft.Json >= 11.0.1`, vulnerable a `GHSA-5crp-9r3c-p9vr` (`NU1903` bajo `TreatWarningsAsErrors`). El pin está confinado a `Directory.Packages.props` y `ArquitecturaBase.Infrastructure.csproj`; `Domain` y `Application` (`ApplicationPackagesTests`) permanecen limpios.
5. **CSP de `/hangfire` en `SecurityHeadersExtensions` y autenticación del panel:** el alcance de la CSP (`StartsWithSegments("/hangfire")` evaluado antes del `UsePathBase` interno de Hangfire, manteniendo `script-src 'self'` estricto en todo el resto de la app, incluso en `/hangfire-otro`), la exigencia explícita de la cookie `IdentityConstants.ApplicationScheme` + `Permissions.Settings.Manage`, la revocación inmediata por `SecurityStamp` y el proxy en `../ArquitecturaBaseFront/vite.config.ts` (`fc2c2c23`) están bien resueltos; **falta `AddAntiforgery()`**, lo que deja todos los `POST` de `/hangfire` abiertos a CSRF, especialmente grave entre subdominios hermanos `<cliente>.<dominio>` (**V5**).
6. **`ResilientHangfireLogProvider`:** evita la `ObjectDisposedException` pero al mutar `LogProvider.SetCurrentLogProvider` deja un `NoOpLog` global cada vez que muere un host temporal, apagando los logs de Hangfire de los hosts sobrevivientes en el mismo proceso (**V10**).
7. **`WolverineHealthCheck` y su ventana de 60 s:** bien separado de `/alive` (sin tag `"live"`), retorna `Degraded` (`200 OK` con cuerpo `"Degraded"`, sin sacar la réplica de rotación) y coalescencia thread-safe (`_freshUntil` se actualiza en `finally` antes de completarse el `Task`), compatible con los `2 s` de `CachedHealthCheckService`. Conviene acotar su timeout SQL y su cacheo negativo ante fallos transitorios (**V11**).
8. **`BackgroundPollingTests`:** hoy **no falla** si se agrega una espera fija en un `*Processor`/helper de `Infrastructure` o `Api`, en un `IHostedService` que no herede de `BackgroundService`, o usando `TimeProvider.CreateTimer` / `Timer` / `Thread.Sleep` (**V9**), además de haber dejado `HelpdeskRemovalGuideTests` en rojo en `main` (**V1**).
9. **Incertidumbre, vigencia y ausencia de datos personales en mensajes y jobs:**
   - **Lo incierto nunca se repite:** **verificado** en MW4 y MW5 (`BusinessFormPublicationOperation`, `BusinessFormActionRun`, `WhatsAppFlowProcessor` con `MarkEffectStartedAsync` → verificación, `HelpdeskDispatchService`/`HelpdeskReplyDispatchService` con búsqueda previa por etiqueta/marca, y `ArcaVoucherProcessor` con reconciliación `FECompConsultar` antes de `FECAESolicitar`).
   - **Vigencia (nada sale tarde):** **verificado** que ningún envío sale vencido (sesiones de Flow, `ContentDays` de extracciones, ventana previa al vencimiento del certificado en `ArcaCertificateNoticeJob` y purga horaria `QueuedDeliveriesRetentionJob`). El único desvío de plazo es en sentido conservador en Soporte (**V7.1**: tras un corte entre `RequestAsync` y `SubmitAsync`, vence el minuto sin clasificar).
   - **Datos personales en mensajes, jobs y tablas operativas:** todos los mensajes de Wolverine llevan sólo `Guid`s o son vacíos (`MessagingBoundaryTests`) y los 10 jobs de Hangfire reciben únicamente `CancellationToken` con `hangfire.state` sanitizado; **la brecha abierta está en `wolverine.wolverine_dead_letters.exception_message`** por los 8 `*RoundService` de MW4 y MW5 que dejan escapar excepciones crudas de terceros (**V3**), más la falta de vencimiento de `FailedState` en Hangfire (**V6**).

---

## Veredicto por corte

| Corte | Alcance | Veredicto | Motivo principal |
|---|---|---|---|
| **MW4** (`AB-297`) | Formularios y Flows en Wolverine | **ajustar antes de seguir** | Spin-loop infinito de `0 ms` en `DeferActivation` y ante fallas de reserva (**V2**), excepciones de terceros sin sanitizar hacia `wolverine_dead_letters` (**V3**), relecturas de documentos huérfanas y `RereadThrowIds` no consecutivo (**V4**), y reconciliación de respaldo de IA sin señal (**V8**). |
| **MW5** (`AB-298`) | Soporte y ARCA en Wolverine | **ajustar antes de seguir** | Excepciones de terceros sin sanitizar hacia `wolverine_dead_letters` en sus 3 rondas (**V3**), regreso del bucle de `3 s` en Soporte cuando `Attempts > 0` y riesgo de inanición en `ListDueSequencesAsync` de ARCA por secuencias en `NeedsReview` (**V7**). |
| **MW6** (`AB-299`) | Hangfire, panel `/hangfire` y proxy en front | **ajustar antes de seguir** | CSRF en todos los `POST` del panel `/hangfire` por falta de `AddAntiforgery()` con cookies `SameSite=Lax` bajo subdominios hermanos de `PR6` (**V5**), `FailedState` que nunca vence a los 7 días y jobs recurrentes huérfanos (**V6**). El pin `Newtonsoft.Json` `13.0.4`, la CSP de `/hangfire` y `vite.config.ts` están bien. |
| **MW7** (`AB-300`) | Guardia contra sondeos, `/health` y cierre | **ajustar antes de seguir** | `HelpdeskRemovalGuideTests` roto hoy en `main` y acoplamiento de tests del núcleo a módulos (**V1**), cuatro vías de bypass en `BackgroundPollingTests` (**V9**) y apagón global de logs de Hangfire entre hosts por `ResilientHangfireLogProvider` (**V10**). |

## Revalidación local del 09/12/2026

| Hallazgo | Arreglo |
| --- | --- |
| V1 | `1750f2a3` desacopló los tests del núcleo de los módulos opcionales. |
| V2 y V3 | `bdaaccc9`, `c97a03f6` y `53e99205` acotaron las reprogramaciones y sanearon los errores de terceros. |
| V4 | `c460303a` corrigió las relecturas y el conteo de excepciones consecutivas. El escenario focal avanza el reloj una vez por cada aviso programado nuevo, conservando el plazo y las aserciones. |
| V5 y V6 | `17d5de3e` agregó antifalsificación y `3170af88` ajustó la expiración y los jobs obsoletos. |
| V7 a V9 | `8ff29d6b`, `69c1f55f`, `f3606a50` y `75dbb827` corrigieron vencimientos, avisos y controles de sondeo. |
| V10 | La regresión reproduce el envío de logs al host detenido durante su disposición. Hangfire usa un enrutador global que elige un host activo. Los arneses afectados detienen Wolverine antes de borrar su base aislada. |
| V11 | `e37a0d48` acotó las fallas del chequeo de Wolverine y retiró opciones heredadas. |

Las cinco pruebas focales pasaron en una copia de `main` con los arreglos: supervivencia de logs de Hangfire, aviso al iniciar
una publicación, retiro del Flow al desactivar, señal de Flow después del commit y exclusión de un documento tras tres fallas.
El cierre operativo sigue por el [plan MW7](../plans/2026-11-27-produccion-por-cliente.md#cortes): verificación de GitHub, publicación
en dev, medición en Azure y promoción del paquete validado.
