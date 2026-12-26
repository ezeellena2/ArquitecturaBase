# Plan progresivo de limpieza, corrección y endurecimiento — `ArquitecturaBase` y `ArquitecturaBaseFront`

- **Fecha:** 2026-12-16
- **Autor:** Antigravity
- **Informe de origen:** [`docs/reviews/2026-12-16-antigravity-calidad.md`](../reviews/2026-12-16-antigravity-calidad.md) (`AG-01` a `AG-34`)
- **Estado:** Propuesto (sólo planificación; no ejecutado)

---

## Principios rectores de ejecución

1. **Separación estricta entre cambios de comportamiento y refactorizaciones:**
   - Las **Etapas 2, 3, 4 y parte de la 8** modifican comportamiento observable (corrigen defectos funcionales, brechas de seguridad/500, carreras de concurrencia o cuellos de botella medidos) y siguen **TDD estricto (test en rojo → corrección mínima → verde)**. Ningún commit de estas etapas renombra, mueve carpetas ni limpia código muerto.
   - Las **Etapas 5, 6 y 7** son **refactorizaciones y podas sin cambio de comportamiento funcional**, ejecutadas recién cuando las redes de pruebas de las Etapas 1–3 y 9 están en verde.
2. **Coordinación con el trabajo en curso (WIP) y los planes abiertos:**
   - **Precondición sobre el WIP local (`ADR 0049` / `ADR 0050`, RabbitMQ + `PassiveHangfireServer`):** antes de iniciar la Etapa 1 sobre `main`, cerrar o confirmar el WIP actual de mensajería en `ArquitecturaBase` normalizando sus **12 archivos con finales de línea mezclados (`w/mixed`)**.
   - **Reutilización de planes vigentes (sin duplicar inventarios ni crear abstracciones preventivas):**
     - Las tareas de mensajes, estados de error, `409` y SO60-A (`AG-14`, `AG-24`) se ejecutan actualizando el inventario abierto en `../ArquitecturaBaseFront/docs/plans/2026-09-30-unificacion-mensajes.md`.
     - Las optimizaciones de consultas acotadas, LOH y catálogos (`AG-21`) se integran con `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`.
     - Los ajustes de carga conversacional en WhatsApp/Formularios (`AG-18`) respetan el alcance de la carga conversacional, con E1 a E6 cerradas, en `docs/features/whatsapp.md`.
3. **Flujo de commits y validación (`docs/guides/validar-un-cambio.md`):**
   - Trabajo directo en `main` con commits chicos en español (`conventional commits`), corriendo en cada corte sólo build + tests rápidos del área (en front: `tsc -b`, `oxlint` y `vitest related --run`), pasando comandos pesados por `harnesses/carril/carril.ps1` y dejando la corrida completa diaria como cierre en la Etapa 11.

### Mapa general de etapas y naturaleza del cambio

| Etapa | Tipo de cambio | Hallazgos cubiertos | Esfuerzo estimado | Dependencias previas |
|---|---|---|---|---|
| **1. Preparación y línea base de pruebas** | Higiene Git/EOL + arnés de tests (sin tocar negocio) | `AG-04`, `AG-26`, `AG-27` (parcial) | 5–7 h | Cierre/estabilización del WIP local en `ArquitecturaBase` |
| **2. Corrección de errores funcionales** | **Cambio de comportamiento** (TDD rojo → verde) | `AG-01`, `AG-02`, `AG-05` (cupo), `AG-10`, `AG-11`, `AG-13`, `AG-18` (a, d), `AG-20` (c, d, e), `AG-23`, `AG-24`, `AG-25` (UI/a11y) | 16–22 h | Etapa 1 |
| **3. Corrección de integridad, seguridad y robustez** | **Cambio de comportamiento** (TDD rojo → verde) | `AG-03`, `AG-05` (500 Bearer), `AG-06`, `AG-07`, `AG-08`, `AG-09`, `AG-12`, `AG-14`, `AG-15`, `AG-16`, `AG-18` (c), `AG-20` (a, b), `AG-22` (`/64`), `AG-25` (`httpClient`), `AG-29` | 22–28 h | Etapa 1 (paralelizable por repo con Etapa 2) |
| **4. Optimización de rendimiento** | **Cambio técnico medido** (benchmark antes/después) | `AG-18` (b), `AG-21` | 10–14 h | Etapas 2 y 3 en los módulos afectados |
| **5. Eliminación de código muerto** | **Refactorización / poda pura** | `AG-30`, `AG-31` | 8–10 h | Etapas 2 y 3 |
| **6. Eliminación de duplicaciones** | **Refactorización pura** (extracción sin nuevas capas) | `AG-28`, `AG-33` | 8–11 h | Etapas 3 y 5 |
| **7. Simplificación de código complejo** | **Refactorización estructural pura** | `AG-25` (`VerifyDestinationDialog`), `AG-32` | 8–10 h | Etapas 2, 3, 5 y 6 |
| **8. Corrección de inconsistencias arquitectónicas** | Mixta (contrato/auditoría en `ScheduledJobs` + fronteras) | `AG-17` (desviaciones reales), `AG-19`, `AG-22` (diseño multi-réplica) | 6–9 h | Etapas 3 y 5 |
| **9. Mejora de los tests y guardias automáticas** | Endurecimiento de suites y guardias AST/IL | `AG-17` (guardias + suites `Mcp`/`ExternalDatabases`), `AG-27` (`httpCohort`) | 10–13 h | Etapas 2, 3 y 8 |
| **10. Actualización de documentación** | Documentación y auditoría documental | `AG-34` + consolidación en premisas | 2–3 h | Etapas 5, 8 y 9 |
| **11. Verificación final** | Sólo verificación integral | Todos (`AG-01`..`AG-34`) | 2–4 h | Etapas 1 a 10 |

---

## Etapa 1 — Preparación y línea base de pruebas

- **Objetivos:**
  1. Dejar `ArchitectureTests` 100 % en verde en cualquier clon limpio de Windows con `core.autocrlf=true` y eliminar los finales de línea mezclados (`w/mixed`).
  2. Reducir el tiempo de `ArchitectureTests` de `500,6 s` a `< 30 s` cacheando la lectura de IL en `CallSites` para que sea viable ejecutarlo en cada corte de las etapas siguientes.
  3. Aislar el `QueryClient` sin reintentos en `renderRouteWithProviders`/`renderInRouterWithProviders`, limpiar el estado global en `src/test/setup.ts` y sacar `testData.ts` del árbol productivo `src/features/users/`.
- **Hallazgos asociados:** `AG-04`, `AG-26`, `AG-27` (aislamiento de arnés y `testData.ts`).
- **Archivos afectados:**
  - Backend: `.gitattributes`, `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261214150721_AddScheduledJobPolicies.cs`, `tests/ArquitecturaBase.ArchitectureTests/Support/CallSites.cs`.
  - Frontend: `src/app/providers.tsx`, `src/test/utils/renderWithProviders.tsx`, `src/test/setup.ts`, `src/features/users/testData.ts` → `src/test/mocks/usersTestData.ts` (y actualización de imports en `src/features/users/**/*.test.*`).
- **Dependencias:** Confirmación o estabilización previa del WIP local de mensajería en `ArquitecturaBase` (normalizando sus 12 archivos `w/mixed`).
- **Tareas concretas (sin cambios en reglas de negocio):**
  1. Agregar `*.cs text eol=lf` en `.gitattributes` del backend y reescribir la sentencia `UPDATE` de `20261214150721_AddScheduledJobPolicies.cs:20-25` sin saltos `\r` dependientes del checkout.
  2. En `CallSites.cs`, introducir caché estático thread-safe (`ConcurrentDictionary<string, AssemblySnapshot>`) que lea cada ensamblado con `ModuleDefinition.ReadModule` una sola vez por corrida de `ArchitectureTests` y excluya `BuildTargetModel` de subclases de `Migration`/`ModelSnapshot` (preservando intactos todos los tests de `MigrationSqlPortabilityTests` y `*Controls.cs`).
  3. En `ArquitecturaBaseFront`, mover `src/features/users/testData.ts` a `src/test/mocks/usersTestData.ts`; permitir prop opcional `queryClient?: QueryClient` en `AppProviders` (`src/app/providers.tsx`) e inyectar una instancia nueva con `retry: false` en los tres helpers de `renderWithProviders.tsx`; agregar `resetLiveNoticesForTest()` en `afterEach` de `src/test/setup.ts`.
- **Esfuerzo estimado:** 5–7 h.
- **Riesgos:** Bajo. Al desactivar reintentos implícitos de red en `renderRouteWithProviders`, algún test existente mal sincronizado podría evidenciar una espera faltante (si aparece, corregir el test antes de avanzar).
- **Pruebas previas y posteriores:**
  - *Previas:* Medir tiempo base de `ArchitectureTests` (`500,6 s`, 1 fallo en `MigrationSqlPortabilityTests`) y correr `UsersPage.test.tsx`.
  - *Posteriores:* `dotnet build ArquitecturaBase.slnx`, `ArchitectureTests` completo (incluyendo todos los `*Controls.cs`), `tsc -b`, `npm run lint` y `npx vitest related --run src/app/providers.tsx src/test/setup.ts`.
- **Criterios de aceptación:** `ArchitectureTests` pasa 100 % en verde en `< 30 s` sobre checkout Windows con `core.autocrlf=true`; `git ls-files --eol` muestra `0` archivos `w/mixed`; `src/features/` no contiene ningún archivo no-test que importe `msw` ni `@/test/*`.
- **Estrategia de reversión:** `git revert` independiente por commit (3 commits atómicos: EOL/migración, caché `CallSites`, aislamiento de arnés frontend).

---

## Etapa 2 — Corrección de errores funcionales

- **Objetivos:** Corregir todos los defectos funcionales visibles al usuario en flujos de ingreso, formularios condicionales, cupo de herramientas MCP, paginación, barra lateral, limpieza de filtros, contratos de edición de usuarios, autoría/avisos WhatsApp, traducciones lazy, contrato de mensajes/SO60-A y accesibilidad de controles compartidos.
- **Hallazgos asociados:** `AG-01`, `AG-02`, `AG-05` (`CountEnabledToolsAsync`), `AG-10`, `AG-11`, `AG-13`, `AG-18` (ítems 1 y 4), `AG-20` (ítems 3, 4 y 5), `AG-23`, `AG-24`, `AG-25` (UI/accesibilidad/shells).
- **Archivos afectados:**
  - Backend:
    - `Modules/BusinessForms/Services/{BusinessFormRecordRecorder.cs, FormRecordAnswerPolicy.cs}`
    - `Modules/Mcp/{Persistence/Repositories/McpRepository.cs, Persistence/Readers/McpReader.cs, Services/McpConnectionService.cs}`
    - `Modules/WhatsApp/{Persistence/Readers/WhatsAppAssistantReader.cs, Persistence/Interceptors/WhatsAppChatLiveNoticeInterceptor.cs}`
    - `Modules/Arca/Registry/{ArcaRegistryPartySource.cs, ArcaRegistryQuota.cs}`
    - `Channels/SystemQueries/RolesSystemQuerySource.cs`, `Infrastructure/Assistant/ScopedAssistantCapabilityExecutor.cs`
    - `Services/Roles/RoleService.cs`, `Infrastructure/Persistence/Readers/RoleReader.cs`
  - Frontend:
    - `features/auth/pages/LoginCodePage.tsx`, `shared/ui/OtpInput.tsx`
    - `shared/hooks/usePagination.ts` + las 10 páginas listadas en `AG-10`
    - `layouts/components/Sidebar.tsx`
    - `features/users/{components/UserEditDialog.tsx, components/RolesField.tsx, errors.ts}`
    - `features/helpdesk/{pages/HelpdeskPage.tsx, components/RequestConversation.tsx, lib/videoUpload.ts}`
    - `features/external-databases/pages/ExternalDatabasesPage.tsx`, `features/mcp/pages/McpConnectionsPage.tsx`
    - `features/business-forms/{components/FolderFormsDialog.tsx, pages/CatalogsPage.tsx}`
    - `features/settings/pages/CleanupSettingsPage.tsx`, `features/profile/pages/ProfilePage.tsx`, `features/whatsapp/components/ChatLoad.tsx`
    - `shared/ui/{Picker.tsx, PhotoViewer.tsx, SidePanelFrame.tsx, PhoneField.tsx, VerificationBadge.tsx, IconButton.tsx, MessageHistory.tsx, PieceColors.tsx, assistant/AssistantComposer.tsx}`, `shared/hooks/useFileChoice.tsx`, `auth/{ProtectedRoute.tsx, useLanguagePreference.ts, SignOutFromOtherTabs.tsx}`, `app/{UserDataSectionShell.tsx, FormMenuShell.tsx}`.
- **Dependencias:** Etapa 1 completada.
- **Tareas concretas (todas son correcciones de comportamiento con test en rojo primero, sin refactorizar estructura):**
  1. **Ingreso y OTP (`AG-01`, `AG-11.1`):** resetear `setIsVerifying(false)` ante error operacional/cancelación en `LoginCodePage.tsx`, aplicar `retryAfterSeconds` en `handleResend`, y habilitar `Backspace`/`Delete`/sobrescritura sobre casilla ocupada en `OtpInput.tsx`.
  2. **Formularios condicionales (`AG-02`):** evaluar visibilidad `ShowWhen` antes de `FilesFit` en `BusinessFormRecordRecorder` (rechazando archivos en preguntas ocultas y no exigiendo `MinFiles` cuando `ShowWhen == false`).
  3. **Paginación, filtros y `Picker` (`AG-10`, `AG-13.2`, `AG-25.1`):** basar `waitingForDefault` en `presentation.isPending` y sanitizar `page`/`pageSize` en `usePagination.ts`; limpiar `filters` + `search` juntos en «Limpiar filtros» de `Helpdesk`, `ExternalDatabases` y `Mcp`; cambiar default `50 -> 20` en `Picker.tsx:388`.
  4. **Barra lateral y fronteras de módulos en UI (`AG-11.2`, `AG-11.3`, `AG-23`):** añadir `inert` e `invisible` al drawer móvil cerrado en `Sidebar.tsx`, exigir `installedFeatures?.includes("forms")` en `formsCounted`, formatear con `formatNumber` en `FormsOverviewLink`, y filtrar por `IPermissionCatalog` los permisos devueltos/contados en `RoleResponse` y `RoleReader.ListPagedAsync` (conservando en BD los claims de módulos apagados).
  5. **Edición de usuarios (`AG-13.1`):** validar/mapear errores de `"roles"` en `UserEditDialog`/`RolesField`/`users/errors.ts` y distinguir error de carga de `/api/roles/options` frente a lista vacía.
  6. **MCP, WhatsApp, ARCA e IA (`AG-05.2`, `AG-18.1`, `AG-18.4`, `AG-20.3-5`):** filtrar `connection.IsEnabled` en `CountEnabledToolsAsync` y validar tope al reactivar conexión; usar prefijo positivo `FORM_AUTHORING:` en `WhatsAppAssistantReader`; registrar `WhatsAppConversationalLoad` en `WhatsAppChatLiveNoticeInterceptor`; fijar `CultureInfo.CurrentUICulture` del usuario en `ScopedAssistantCapabilityExecutor`; separar estado de redescubrimiento en `McpConnectionService`; y consultar `ArcaRegistryCache` antes de `ArcaRegistryQuota`.
  7. **Contrato de mensajes, i18n lazy y accesibilidad puntual (`AG-24`, `AG-25`):** declarar namespaces lazy en `FolderFormsDialog` y `CatalogsPage`; agregar recuperación/guardas en `ProfilePage`, `CleanupSettingsPage`, `ChatLoad` y `Helpdesk` video; asegurar `kind: "error"` con `traceId` en `message` para SO60-A (actualizando el inventario de `2026-09-30-unificacion-mensajes.md`); y aplicar los fixes puntuales de ARIA/foco/`isPublicPath`/`owner` en `shared/ui`, `auth/` y `app/`.
- **Esfuerzo estimado:** 16–22 h (divididas en commits chicos independientes por módulo).
- **Riesgos:** Bajo-Medio en `RoleReader.ListPagedAsync` (asegurar que el filtro SQL de conteo/ordenamiento por permisos activos use el conjunto en memoria de `IPermissionCatalog.All` parametrizado con `ANY(@activePermissions)` para conservar el índice y el plan SQL).
- **Pruebas previas y posteriores:** En cada tarea, escribir primero el test unitario/componente que falla reproduciendo el defecto; al cerrar cada módulo, correr `Domain.UnitTests`, `Application.UnitTests`, `ArchitectureTests` y `vitest related --run` + escenas Playwright sólo si cambió apariencia visible (`Sidebar`, `Picker`).
- **Criterios de aceptación:** Todos los escenarios reproducibles de los hallazgos listados pasan sus pruebas de regresión sin regresiones en las suites existentes.
- **Estrategia de reversión:** Un commit por hallazgo/módulo; cualquier regresión puntual se revierte con `git revert <sha>` sin afectar los demás arreglos funcionales.

---

## Etapa 3 — Corrección de problemas de integridad, seguridad y robustez

- **Objetivos:** Eliminar todas las rutas que pueden responder **HTTP 500**, cerrar el bypass DNS/SSRF de Bases Externas, blindar las carreras de concurrencia en Perfil, WhatsApp, Roles y Soporte, cortar los dos bucles infinitos de 30 s en segundo plano, impedir fugas de estado/credenciales y corrupción de grabaciones MP4, y proteger el arranque/render ante `localStorage` bloqueado o zonas Windows.
- **Hallazgos asociados:** `AG-03`, `AG-05` (crash 500 `Bearer`), `AG-06`, `AG-07`, `AG-08`, `AG-09`, `AG-12`, `AG-14`, `AG-15`, `AG-16`, `AG-18` (ítem 3), `AG-20` (ítems 1 y 2), `AG-22` (`AddressPartition`), `AG-25` (`httpClient.ts`), `AG-29`.
- **Archivos afectados:**
  - Backend:
    - `Modules/ExternalDatabases/{Services/ExternalDatabaseTargetPolicy.cs, Sql/PinnedServerCertificateFile.cs, Sql/SqlClientExternalDatabaseConnector.cs}`, `Domain/Modules/ExternalDatabases/ExternalDatabaseServerCertificate.cs`, `Api/Modules/ExternalDatabases/Contracts/InspectServerCertificateHttpRequest.cs`
    - `Modules/Mcp/{Validation/McpRequestValidators.cs, Services/McpConnectionService.cs, Protocol/StreamableHttpMcpClient.cs, Protocol/McpAddressPolicy.cs}`
    - `Modules/BusinessForms/Services/{FormPublicationStatusService.cs, FormPreviewService.cs, FormPublicationAcceptanceService.cs}`
    - `Domain/ValueObjects/Email.cs`, `Application/Common/Validation/ValidationRules.cs`, validadores de `Users`/`Profile`/`Roles`, `Infrastructure/Emails/EmailDeliveryProcessor.cs`, `Application/Services/Auth/SignInCodeIssuer.cs`
    - `Application/Services/Users/ProfileEmailLinker.cs`, `Application/Services/Roles/RoleService.cs`
    - `Modules/WhatsApp/Services/{Contacts/WhatsAppContactLinker.cs, Inbound/WhatsAppWebhookPersistence.cs, Inbound/WhatsAppReceivedDocumentDispatchService.cs}`
    - `Modules/Arca/{Services/Invoicing/ArcaVoucherStore.cs, Invoicing/ArcaVoucherProcessor.cs}`
    - `Modules/Helpdesk/{HelpdeskSync.cs, Services/HelpdeskSyncQueueService.cs, Persistence/Readers/HelpdeskRequestReader.cs, Playback/HelpdeskPlaybackCookieProtector.cs, Playback/HelpdeskPlaybackAuthenticationHandler.cs}`
    - `Api/RateLimiting/RateLimitingExtensions.cs` + `*ApiRegistration.cs` de los 5 módulos; `harnesses/{git-hooks/pre-push, carril/carril.ps1, documentation/runner.mjs}`.
  - Frontend:
    - `features/artificial-intelligence/pages/AiAssistantPage.tsx`, `shared/api/liveNotices.ts`, `shared/lib/supportContext.ts`, `layouts/AppLayout.tsx`
    - `features/arca/components/{RobotZone.tsx, SetupZones.tsx, CertificateNoticeDialog.tsx}`
    - `features/settings/pages/AppearancePage.tsx`, `features/external-databases/components/ExternalDatabaseDialog.tsx`, `features/mcp/components/{McpConnectionDialog.tsx, McpToolDialog.tsx}`, `features/business-forms/pages/FormPdfDesignPage.tsx`
    - `shared/lib/screenRecording.ts`, `shared/hooks/useAudioRecorder.ts`
    - `shared/i18n/{index.ts, PublicPresentationDefaults.tsx}`, `shared/lib/dateTime.ts`, `shared/api/httpClient.ts`.
- **Dependencias:** Etapa 1 completada.
- **Tareas concretas (correcciones de integridad y seguridad con TDD):**
  1. **Red/SSRF y HTTP 500 en `ExternalDatabases` y `Mcp` (`AG-03`, `AG-05.1`, `AG-20.2`, `AG-29.3`):** validar IPs resueltas (bloqueando loopback fuera de `127.0.0.1:14330-14399`, link-local, WireServer y `Host == null`) y conectar por IP validada con `HostNameInCertificate` en `ExternalDatabaseTargetPolicy`/`SqlClientExternalDatabaseConnector`; capturar `UnauthorizedAccessException` en `PinnedServerCertificateFile.Dispose`; redactar `ToString()` en `InspectServerCertificateHttpRequest`; exigir secreto `Bearer` sin espacios (`>= '!'`) + `.Trim()` + `TryParse` dentro del `try` en `Mcp`.
  2. **Recuperación `Uncertain` en publicación de Formularios (`AG-06`):** proteger `ReadManifest` con `try/catch` en `FormPublicationStatusService`, `FormPreviewService` y `FormPublicationAcceptanceService`, usando culturas almacenadas en claro cuando el manifiesto sea ilegible.
  3. **Entradas hostiles, zonas IANA y logs (`AG-07`, `AG-16`, `AG-29.1`):** rechazar `\0`, caracteres de control y surrogates sueltos en `Email.Create` y validadores de `Users`/`Profile`/`Roles` (`RuleForEach` en `Roles`); exigir zona IANA en `UpdateProfileRequestValidator`; registrar sólo `exception.GetType().Name` en `EmailDeliveryProcessor`; consultar `ExistsDeletedByEmailAsync` en `SignInCodeIssuer`; proteger `localStorage` con `try/catch` en `i18n` y `Intl.DateTimeFormat` en `dateTime.ts`.
  4. **Carreras de concurrencia y bucles de 30 s (`AG-08`, `AG-09`, `AG-18.3`, `AG-20.1`):** releer y revalidar `user` tras `LockAsync` en `ProfileEmailLinker`; unificar lock `whatsapp-contact:wa:*` en `WhatsAppContactLinker`; capturar `UniqueConstraintViolationException -> 409` en `RoleService`; fijar `MessageId` entre `TakeAsync`/`PrepareAsync`/`GiveBackAsync` en `WhatsAppReceivedDocumentDispatchService`; llamar `PostponePdfAsync` ante versión futura en `ArcaVoucherStore.FindPdfAsync`; respetar `NextAttemptAtUtc` en `HelpdeskRequestReader.FindNextDueAtAsync`; y permitir refresh puntual `{ requestId }` en `HelpdeskSync`.
  5. **Estado entre sesiones/conversaciones, conflictos `409`, multimedia y transporte (`AG-12`, `AG-14`, `AG-15`, `AG-22`, `AG-25.4`, `AG-29.2,4`):** limpiar/bloquear adjuntos y grabadora al cambiar de chat en `AiAssistantPage`; resetear `liveNotices` y `supportContext` en logout; no pedir clave fiscal ante `isError` en `RobotZone` e invalidar revisión en `SetupZones`; aplicar merge de campos no tocados y conservación de borrador en los 6 editores con `409`; eliminar `Blob.slice` en MP4 y blindar ciclo de vida de `MediaStream` en `screenRecording.ts`/`useAudioRecorder.ts`; verificar `signal.aborted` y `try/catch` de `response.text()` en `httpClient.ts`; atar sesión en cookie `helpdesk-playback`; aplicar `AddressPartition` `/64` en los 5 `RateLimiter` de módulos; y corregir `pre-push` (tags anotados) y `runner.mjs` (`carril.ps1`).
- **Esfuerzo estimado:** 22–28 h.
- **Riesgos:** Medio en `ExternalDatabaseTargetPolicy` (verificar handshake TLS con certificados públicos y autofirmados fijados al conectar por IP + `HostNameInCertificate`) y en el merge de conflictos `409` de `AppearancePage` / `FormPdfDesignPage`.
- **Pruebas previas y posteriores:** Tests unitarios y de integración aislados reproduciendo cada `500`, carrera, bypass DNS, bucle de 30 s, corte de MP4 y conflicto `409` antes de escribir el fix; verificación posterior con `Domain.UnitTests`, `Application.UnitTests`, `ArchitectureTests`, integraciones focalizadas de los módulos tocados y `vitest related --run`.
- **Criterios de aceptación:** Cero respuestas HTTP 500 ante entradas malformadas, secretos con espacios, manifiestos corruptos, borrado de `.pem` en Windows o colisiones concurrentes; cero despertares repetidos de 30 s en `Arca`/`Helpdesk`; cero pistas de audio/pantalla huérfanas y cero pérdida silenciosa de ediciones en `409`.
- **Estrategia de reversión:** Commits aislados por subsistema (`external-databases`, `mcp`, `forms`, `auth-users-roles`, `whatsapp`, `arca-helpdesk`, `front-409`, `front-media`); reversión inmediata por SHA individual.

---

## Etapa 4 — Optimización de rendimiento

- **Objetivos:** Eliminar las hidrataciones innecesarias en LOH / `ChangeTracker`, el doble round-trip SQL + doble descifrado en carga conversacional, el N+1 HTTP secuencial en sincronización con Jira, el timeout de metadatos SQL en ERPs externos, los N+1 locks/queries bajo el lock global de presupuesto IA y la redescarga de PDFs recién generados.
- **Hallazgos asociados:** `AG-18` (ítem 2), `AG-21` (ítems 1 a 8).
- **Archivos afectados:**
  - `Infrastructure/Modules/WhatsApp/Persistence/Repositories/WhatsAppConversationRepository.cs`
  - `Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppFlowReader.cs`
  - `Infrastructure/Modules/BusinessForms/Persistence/Repositories/FormDraftRepository.cs` y `Application/Modules/BusinessForms/Services/{FormDraftRetentionService.cs, FormIssuedCatalogItemRecorder.cs, FormPdfActionService.cs}`
  - `Infrastructure/Modules/ExternalDatabases/Sql/SqlClientExternalDatabaseConnector.cs`
  - `Application/Modules/Helpdesk/Services/HelpdeskSyncService.cs`
  - `Application/Modules/ArtificialIntelligence/Services/AiAssistantRetentionService.cs`
  - `Infrastructure/Files/PrivateFileCleanupService.cs` (acotamiento por lotes/cursor o lock no bloqueante entre réplicas).
- **Dependencias:** Etapas 2 y 3 completadas en los módulos afectados; coordinado con `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`.
- **Tareas concretas:**
  1. En `WhatsAppConversationRepository.LoadAsync` y `GetOutgoingAsync`, capturar las entidades previamente rastreadas en `ChangeTracker` **antes** de `ToListAsync()` para ejecutar `ReloadAsync` sólo cuando la fila ya estaba en memoria (pasando de 2 SQL + 2 descifrados a 1 en el caso normal).
  2. En `FormDraftRepository.UpdateExpiredResultsAsync` / `FormDraftRetentionService`, limpiar `ProtectedResult` sin proyectar/hidratar la columna de hasta 1 MiB en C#, cambiar el lock global `forms:definitions` por lock por definición (o `FOR UPDATE SKIP LOCKED`) e iterar hasta vaciar vencidos con tope de rondas.
  3. En `FormIssuedCatalogItemRecorder.AddAsync`, consultar existencia puntual indexada del cliente/ítem en BD en lugar de cargar hasta 10.000 filas con tracking en cada factura; y en `FormPdfActionService.ExecuteAsync`, devolver directamente el `byte[]` recién generado cuando `store.WriteOnceAsync` devuelve `true`.
  4. En `SqlClientExternalDatabaseConnector`, desactivar el pool efímero (`Pooling = false`) y reemplazar `CROSS APPLY sys.fn_my_permissions` irrestricto por consulta filtrada a objetos ejecutables/tabulares (`U, V, P, FN, IF, TF, SN, SO`) o `sys.database_permissions`.
  5. En `HelpdeskSyncService.FetchAsync`, intersectar primero los `TicketKey` devueltos por JQL contra los pedidos existentes en la BD local y descargar comentarios con concurrencia acotada (`SemaphoreSlim(4)`), aislando errores individuales por ticket sin abortar toda la sincronización.
  6. En `AiAssistantRetentionService`, adquirir advisory locks y precargar `AiUsageMonths` en lote reduciendo el tiempo de retención de `ai-assistant-budget:installation`; agregar `.Take(BatchSize)` en `WhatsAppFlowReader.ListDeprecationScheduleAsync`; y proteger `PrivateFileCleanupService` con lock no bloqueante `pg_try_advisory_lock` para evitar corridas simultáneas duplicadas.
- **Esfuerzo estimado:** 10–14 h.
- **Riesgos:** Bajo-Medio (al evitar cargar `FormDraft` completo para anular `ProtectedResult`, verificar que `Revision` / `UpdatedAtUtc` mantengan la semántica esperada por los borradores activos).
- **Pruebas previas y posteriores:** Registrar métricas antes y después en tests/benchmarks locales: conteo de sentencias SQL en `WhatsAppConversationRepository` (`2 -> 1`) y `FormIssuedCatalogItemRecorder`, bytes alocados con `GC.GetAllocatedBytesForCurrentThread()` en retención de borradores y tiempo sobre esquema SQL Server sintético con miles de constraints.
- **Criterios de aceptación:** Reducción demostrada y verificada por aserción de conteo de queries/llamadas al `IPrivateFileStore` (`0` descargas cuando `written == true`, `1` query en `LoadAsync`, `0` cargas completas del catálogo al facturar un cliente existente).
- **Estrategia de reversión:** Cada optimización es local a un repositorio/servicio sin cambios de esquema ni contrato HTTP; reversión individual limpia con `git revert`.

---

## Etapa 5 — Eliminación de código muerto

- **Objetivos:** Retirar endpoints HTTP sin consumidores, métodos/opciones/enums muertos en el backend, consultas SQL activas sobre la funcionalidad retirada `LoginLink`, componentes/exports/claves i18n huérfanas y archivos históricos descartados o ya promovidos de `design-lab/`.
- **Hallazgos asociados:** `AG-30`, `AG-31`.
- **Archivos afectados:**
  - Backend: `FormDefinitionsController.cs` (`Facets`), `IFormDraftService.cs`/`FormDraftService.cs`/`IFormDraftReader.cs`/`FormDraftReader.cs`, `RolesController.cs` (`List`), `IRoleService.cs`/`RoleService.cs`/`IRoleReader.cs`/`RoleReader.cs`, `ScheduledJobsSettingsController.cs` (`Get`/`UpdateOne`), `ILoginAuditRepository.cs`/`LoginAuditRepository.cs`, `SystemSettings.cs` (`Set*`), `LoginLink.cs` (`Issue`, `Lifetime`, `IsActive`), `AccountAccessRevoker.cs:38`, `PhoneNumberLinker.cs:74`, `EmailQueue.cs` (canal en memoria), `WhatsAppMessageRetentionOptions.cs`, `WhatsAppMessageRetentionService.cs`, `WhatsAppChatService.cs:127`, `ArcaCertificateNoticeOptions.cs`, `ExternalDatabaseConnection.cs:10, 105`, `ExplicitRouteInventoryTests.cs` y tests unitarios que sólo probaban esas piezas muertas.
  - Frontend: `src/features/business-forms/api/forms.ts` (`fetchFormFacets`), `src/shared/api/roles.ts` (`fetchRoles`), `src/shared/ui/{TableSectionToggle.tsx, switch.tsx, table.tsx, dropdown-menu.tsx}`, `src/shared/hooks/useUnsavedChangesGuard.ts`, `src/features/business-forms/hooks/useResponseQueries.ts` (`useResponseCount`), `src/features/profile/api/whatsappChat.ts`, `src/shared/lib/screenRecording.ts` (`setScreenRecordingPreview`), `src/features/{users,roles,profile}/errors.ts`, `src/locales/{es,en}/*.json` (~124 claves huérfanas), `design-lab/**`, `src/test/visual/server.mjs`, `vite.config.ts`.
- **Dependencias:** Etapas 2 y 3 cerradas (para no provocar conflictos de merge sobre los mismos archivos).
- **Tareas concretas (poda pura sin cambiar el comportamiento de ninguna funcionalidad viva):**
  1. Eliminar en pareja sincronizada back + front los endpoints sin consumidores (`GET /api/forms/definitions/facets` + `fetchFormFacets`, `GET /api/roles` + `fetchRoles`, `GET/PUT /api/settings/jobs/{jobId}`) y actualizar `ExplicitRouteInventoryTests`.
  2. Eliminar los métodos, constructores en memoria y `Options` sin lectores (`FindLastSuccessAtUtcAsync`, `SystemSettings.Set*`, `LoginLink.Issue`/`IsActive` y llamadas a `ListPendingForUserAsync`, canal en memoria de `EmailQueue`, `WhatsAppMessageRetentionOptions`, `ArcaCertificateNoticeOptions`, más los 3 envoltorios internos confirmados sin llamadores `ApplicationUserMapper.ToAccountOrNull`, `WhatsAppSpreadsheetPreparationPolicy.CanDownloadAsync` y `FormPdfSecurity.IsEncrypted`). *Preservaciones explícitas:* conservar `ExternalDatabaseConnection.IsReadableAt` y `ReadOnlyVerificationLifetime` (regla de vigencia de 24 h para lectores del módulo privado según `docs/features/bases-externas.md:30-31`, `ADR 0041`/`ADR 0048`), conservar tipos DTO exportados de `src/features/*/api/*.ts`, y conservar la tabla `"LoginLinks"` y las columnas `CleanupMode`/`CleanupFrequency` en la base dejando agendada su migración de drop para un ciclo posterior conforme a `docs/guides/migracion.md`.
  3. Eliminar en el frontend `TableSectionToggle.tsx`, `switch.tsx`, exports muertos, las ~124 claves i18n huérfanas verificadas en `es`/`en` y los directorios históricos/promovidos de `design-lab/`, añadiendo `"design-lab/**"` a `test.exclude` en `vite.config.ts` y ajustando `src/test/visual/server.mjs`.
- **Esfuerzo estimado:** 8–10 h.
- **Riesgos:** Bajo (cuidar de **no** tocar las piezas E1–E5 de carga conversacional, que E6 encendió el 2026-12-21 (`docs/features/whatsapp.md`), ni las columnas de BD sujetas a `MigrationCoexistenceTests`).
- **Pruebas previas y posteriores:** Verificación previa con búsqueda de referencias, reflexión/DI y `ExplicitRouteInventoryTests`; verificación posterior con `dotnet build`, `Domain.UnitTests`, `Application.UnitTests`, `ArchitectureTests`, `MigrationCoexistenceTests`, `tsc -b`, `npm run lint` y `parity.test.ts`.
- **Criterios de aceptación:** Cero referencias rotas, `0` warnings de compilación/lint, `MigrationCoexistenceTests` en verde y build visual de Playwright sin compilar variantes obsoletas de `design-lab/`.
- **Estrategia de reversión:** Separar en 3 commits (rutas HTTP muertas, código interno muerto backend, código/locales/`design-lab` muerto frontend) para reversión independiente con `git revert`.

---

## Etapa 6 — Eliminación de duplicaciones

- **Objetivos:** Consolidar en primitivas técnicas agnósticas del núcleo las piezas hoy cuadruplicadas/triplicadas sin violar la independencia entre módulos opcionales: anillo criptográfico AES-GCM/HKDF con health check para los 4 módulos con secretos, clasificador único de seguridad de direcciones IP/DNS (anti-SSRF), validación de texto almacenable/zona horaria IANA/excepciones transitorias, y utilidades menores duplicadas del frontend.
- **Hallazgos asociados:** `AG-28`, `AG-33` (más consolidación DRY de las reglas introducidas en `AG-07`, `AG-16` y `AG-19`).
- **Archivos afectados:**
  - Backend: nueva primitiva técnica interna en `Infrastructure/Security/` (consumida por `AiKeyRing`, `ArcaKeyRing`, `ExternalDatabasesKeyRing`, `McpKeyRing` + registro de health check en `Arca`, `ExternalDatabases` y `Mcp`), clasificador compartido de direcciones IP en `Application/Common/` o `Infrastructure/Networking/` (consumido por `PublicDestinationHandler`, `McpAddressPolicy` y `ExternalDatabaseTargetPolicy`), `Infrastructure/Persistence/TransientExceptionDetector.cs` (reutilizado por `DatabaseInitialization`, `HangfireRecurringJobRegistrar` y `DisabledModuleMessageRelease`).
  - Frontend: `src/shared/lib/durationFormat.ts` (usado por `ScreenRecordingBar.tsx` y `FileChoice.tsx`), `src/shared/ui/SearchInput.tsx` (reutilizando `useSettledValue`), `src/shared/hooks/useMediaQuery.ts` (constantes de breakpoints), `src/app/FormOverviewShell.tsx` y `src/test/architecture/sourceFiles.ts`.
- **Dependencias:** Etapas 3 y 5 completadas.
- **Tareas concretas (refactorización pura sin crear capas ceremoniales ni acoplar módulos entre sí):**
  1. Extraer el motor AES-GCM + HKDF + rotación de claves a una clase técnica compartida del núcleo sin nombrar ningún módulo, manteniendo **exactamente los mismos strings de propósito/contexto HKDF y formato binario** de cada módulo, y registrar el health check de legibilidad de anillo también para `Arca`, `ExternalDatabases` y `Mcp`.
  2. Unificar la tabla de rangos IP prohibidos (loopback, link-local, WireServer `168.63.129.16`, CGNAT, RFC 1918, ULA, multicast e IPv4-mapped IPv6 `.MapToIPv4()`) en un único evaluador sin estado usado por los 3 conectores salientes.
  3. Unificar en el frontend `formatDurationClock`, reutilizar `useSettledValue` en `SearchInput`, centralizar constantes de media query móvil y extraer `src/test/architecture/sourceFiles.ts`.
- **Esfuerzo estimado:** 8–11 h.
- **Riesgos:** Medio en la extracción del KeyRing si cambiara un solo byte del `info`/`salt` HKDF (mitigado con tests de vectores fijos generados antes de refactorizar).
- **Pruebas previas y posteriores:** Antes de refactorizar los KeyRings, fijar tests con payloads reales cifrados por cada una de las 4 implementaciones actuales; después, comprobar que la implementación compartida los descifra bit a bit, que `ModuleBoundaryTests` sigue pasando y que `src/test/architecture` pasa completo.
- **Criterios de aceptación:** Un solo motor criptográfico de anillo con `/health` en los 4 módulos, una sola matriz de clasificación IP probada exhaustivamente y cero duplicación de helpers AST en `src/test/architecture`.
- **Estrategia de reversión:** Commits independientes para KeyRing, clasificador IP y utilidades frontend; reversión directa con `git revert`.

---

## Etapa 7 — Simplificación de código complejo

- **Objetivos:** Reducir el acoplamiento y las responsabilidades mezcladas en los módulos/componentes que originaron defectos cruzados (`Sidebar.tsx`, `liveNotices.ts`, `VerifyDestinationDialog.tsx` y `AiAssistantPage.tsx`), manteniendo intactos su diseño visual y comportamiento funcional.
- **Hallazgos asociados:** `AG-25` (acoplamiento y ubicación de `VerifyDestinationDialog.tsx`), `AG-32`.
- **Archivos afectados:**
  - `src/layouts/components/Sidebar.tsx` → extracción de `FormsSidebarPanel.tsx` y `FormsFolderTree.tsx` dentro de `src/layouts/components/`.
  - `src/shared/api/liveNotices.ts` → extracción de `sseStreamParser.ts` (parser puro sin estado React) y encapsulación de las variables de sesión dentro de una instancia creada y descartada por `useLiveNoticesConnection`.
  - `src/shared/ui/VerifyDestinationDialog.tsx` (+ eliminación del shim de 1 línea `src/features/profile/components/VerifyDestinationDialog.tsx`) → reubicación del flujo autenticado fuera de `src/shared/ui/` (hacia `src/auth/` o `src/shared/components/` con props desacopladas) y alineación al `Toaster` / `DisabledReason`.
  - `src/features/artificial-intelligence/pages/AiAssistantPage.tsx` → extracción del hook cohesivo `useAssistantComposerDraft` (texto + adjunto + grabadora + guarda de navegación).
- **Dependencias:** Etapas 2, 3, 5 y 6 completadas (los defectos funcionales de estas piezas ya deben estar corregidos y cubiertos con tests).
- **Tareas concretas (refactorización estructural pura, sin rediseñar ninguna pantalla):**
  1. Separar de `Sidebar.tsx` la rama/panel secundario de carpetas y enlaces diarios de Formularios en subcomponentes locales de `src/layouts/components/`, reduciendo `Sidebar.tsx` al caparazón general de navegación.
  2. Separar el parser de frames SSE (`\r\n`/`\n`/`\r`, `event:`, `data:`, `id:`, `retry:`) de la máquina de sesión de `liveNotices.ts`, eliminando las variables mutables sueltas a nivel módulo.
  3. Mover `VerifyDestinationDialog` fuera de `src/shared/ui/` para restaurar el invariante de `src/shared/ui/AGENTS.md:27` (*ninguna pieza de `shared/ui` conoce sesión, rutas ni features*).
  4. Extraer el manejo del compositor de `AiAssistantPage.tsx` en un hook dedicado con tests unitarios propios.
- **Esfuerzo estimado:** 8–10 h.
- **Riesgos:** Medio en `Sidebar.tsx` (cuidar foco, hover del segundo panel y transiciones CSS).
- **Pruebas previas y posteriores:** Correr antes y después `Sidebar.test.tsx`, `AppLayout.test.tsx`, `liveNotices.test.ts`, `VerifyDestinationDialog.test.tsx`, `AiAssistantPage.test.tsx` y las escenas visuales de `Sidebar` (`npx playwright test`).
- **Criterios de aceptación:** Cero cambios visuales en snapshots existentes, `src/shared/ui/` libre de imports a `src/auth/` o namespaces de features, y tests unitarios dedicados sobre `sseStreamParser.ts`.
- **Estrategia de reversión:** Un commit por archivo simplificado (`Sidebar`, `liveNotices`, `VerifyDestinationDialog`, `AiAssistantPage`); reversión directa por commit.

---

## Etapa 8 — Corrección de inconsistencias arquitectónicas

- **Objetivos:** Alinear `ScheduledJobsSettings` y `HangfireRecurringJobRegistrar` con todas las reglas del núcleo (`ADR 0008`, `OperationLog`, `RequestValidator`, auditoría administrativa, no bloqueo sincrónico anidado), exigir `ExpectedRevision` no anulable (`long`) en contratos `PUT`, eliminar las violaciones de frontera entre capas en `layouts`/`auth`/`shared` del frontend y dejar formalizado el diseño de difusión multi-réplica para `LiveNoticeHub`.
- **Hallazgos asociados:** `AG-17` (corrección de las desviaciones reales destapadas), `AG-19`, `AG-22` (coherencia multi-réplica).
- **Archivos afectados:**
  - Backend: `ScheduledJobsSettingsController.cs`, `UpdateScheduledJobsHttpRequest.cs`, nuevo `UpdateScheduledJobsRequestValidator.cs`, `ISystemSettingsReader.cs`/`SystemSettingsReader.cs`, `ScheduledJobsSettingsService.cs`, `HangfireRecurringJobRegistrar.cs`, contratos `PUT` con `long? ExpectedRevision` en `ExternalDatabases`, `Mcp` y `Helpdesk`, servicios sin `OperationLog.RunAsync` en `ExternalDatabases`, `Mcp`, `BusinessForms` y `WhatsApp`, y `FileChoice.tsx:155` (`text-[11px]` → `text-xs`).
  - Frontend: `src/layouts/HomeLayout.tsx` + `src/app/routes.tsx` (mover la composición de `WelcomePage` a `src/app/`), `src/auth/ProtectedRoute.tsx` (inyectar vista 404 desde `src/app/` o `src/shared/ui/` sin importar `@/features/errors/*`), `src/shared/ui/FileChoice.tsx`.
- **Dependencias:** Etapas 3, 5 y 7 completadas.
- **Tareas concretas:**
  1. En `ScheduledJobsSettingsService`: leer con `ISystemSettingsReader` (`AsNoTracking`), agregar `UpdateScheduledJobsRequestValidator` (validando fuera de la transacción), envolver los métodos públicos en `OperationLog.RunAsync`, registrar `AdministrativeChange` al modificar políticas de jobs y disparar las corridas manuales siempre por `RunManualAsync` evitando anidar `ReadSettingsAsync` dentro de `storage.GetConnection()`.
  2. Cambiar `long? ExpectedRevision` a `long` (validado `>= 1`) en `UpdateScheduledJobsHttpRequest` y en los contratos `PUT` de `ExternalDatabases`, `Mcp` y `Helpdesk` (ajustando en el mismo corte sus tests/ejemplos HTTP si corresponde), y agregar `OperationLog.RunAsync` en los servicios de aplicación donde faltaba (extrayendo fachada/colaborador si algún servicio alcanzaba el tope de 8 dependencias de `ServiceDependencyLimitTests`).
  3. En el frontend, mover la referencia a `WelcomePage` de `src/layouts/HomeLayout.tsx` hacia `src/app/routes.tsx`, desacoplar `src/auth/ProtectedRoute.tsx` de `src/features/errors` y reemplazar `text-[11px]` por escala aprobada en `FileChoice.tsx:155`.
  4. Documentar/especificar el canal de difusión entre réplicas de `LiveNoticeHub` (`notice` + `disconnectUsers` + `refreshRoleIds` sobre Redis Pub/Sub o RabbitMQ fanout) como compuerta obligatoria antes de configurar `minReplicas > 1`.
- **Esfuerzo estimado:** 6–9 h.
- **Riesgos:** Bajo (al pasar `ExpectedRevision` de `long?` a `long` con validación `>= 1`, el frontend ya envía `expectedRevision: number` positivo en todos esos `PUT`; verificar contratos exportados).
- **Pruebas previas y posteriores:** `ArchitectureTests`, `Application.UnitTests`, tests de integración de `ScheduledJobsSettings`, `ExternalDatabases`, `Mcp` y `Helpdesk`, más `tsc -b`, `npm run lint` y `vitest run src/test/architecture`.
- **Criterios de aceptación:** Cero servicios de escritura sin `OperationLog`, cero lecturas HTTP usando repositorios con tracking, cero imports de `shared`/`auth`/`layouts` hacia `features/*`.
- **Estrategia de reversión:** Commits separados por módulo backend y por ajuste de fronteras en frontend; reversión atómica con `git revert`.

---

## Etapa 9 — Mejora de los tests

- **Objetivos:** Cerrar los puntos ciegos de `ArchitectureTests` y `src/test/architecture`, crear las suites faltantes de `McpAddressPolicy` y `Application.UnitTests` para `Mcp` y `ExternalDatabases`, validar claves i18n huérfanas automáticamente y alinear los tests con mocks manuales al contrato exportado (`httpCohort`).
- **Hallazgos asociados:** `AG-17` (guardias y cobertura faltante), `AG-27` (`httpCohort`), `AG-31` (prevención de claves i18n huérfanas).
- **Archivos afectados:**
  - Backend:
    - Nuevo `tests/ArquitecturaBase.Application.UnitTests/Modules/Mcp/{McpConnectionServiceTests.cs, McpToolReviewServiceTests.cs}` y test directo de `McpAddressPolicy` (en suite unitaria/infraestructura sin sustituir `ConnectCallback`).
    - Nuevo `tests/ArquitecturaBase.Application.UnitTests/Modules/ExternalDatabases/{ExternalDatabaseServiceTests.cs, ExternalDatabaseTargetPolicyTests.cs}` y `tests/ArquitecturaBase.ArchitectureTests/Modules/ExternalDatabases/ExternalDatabasesArchitectureContribution.cs`.
    - `tests/ArquitecturaBase.ArchitectureTests/{BoundedReaderQueryTests.cs, RevisionContractTests.cs, ControllerInputContractTests.cs, OperationLoggingTests.cs, SynchronousPersistenceCallTests.cs}` + sus respectivos `*Controls.cs`.
    - `tests/ArquitecturaBase.Api.IntegrationTests/LiveNotices/LiveNoticesEndpointsTests.cs` (probar replay efectivo de eventos perdidos con `Last-Event-ID`).
  - Frontend:
    - `src/test/architecture/{featureDependencies.test.ts, designArchitecture.test.ts}`
    - `src/locales/parity.test.ts` (control de claves sin consumidores con allowlist explícita de prefijos dinámicos)
    - Nuevos tests unitarios de `SignOutFromOtherTabs.test.tsx` y migración a `httpCohort` en specs de `CleanupSettingsPage`, `mcp` y `external-databases`.
- **Dependencias:** Etapas 2, 3, 5 y 8 completadas (todas las violaciones reales ya deben estar corregidas para que activar las guardias estrictas dé verde limpio).
- **Tareas concretas:**
  1. Usar `ModuleNamespaces.Canonical(iface.Namespace)` en `BoundedReaderQueryTests.cs:53-55` para incluir a los 7 módulos opcionales (corrigiendo cualquier lector de módulo que requiera tope o registro justificado).
  2. Descubrir automáticamente todos los contratos de edición en `RevisionContractTests`, ampliar `PrivateDataNames` (`Secret`, `Password`, `Content`, `Certificate`, `FiscalKey`) en `ControllerInputContractTests`, verificar invocación de `OperationLog` en puntos de entrada de servicios en `OperationLoggingTests` e incluir métodos sincrónicos de `Hangfire.Storage` fuera de adaptadores permitidos en `SynchronousPersistenceCallTests`.
  3. Escribir la suite completa de `McpAddressPolicy` (IPv4/IPv6 loopback, mapped `::ffff:127.0.0.1`, link-local, RFC1918, múltiples registros DNS, DNS rebinding) y las suites `Application.UnitTests` de `Mcp` y `ExternalDatabases`.
  4. En `featureDependencies.test.ts`, quitar el `return` temprano de `layouts`, escanear `"auth"`, prohibir `shared → {features, auth, layouts, app}` y prohibir imports productivos hacia `@/test/*` o `"msw"`. En `designArchitecture.test.ts`, extender `inspectDesign` a `src/{app,auth,layouts,shared}/**` y detectar `Intl.NumberFormat`/`Intl.DateTimeFormat`/`.toLocale*` fuera de `src/shared/lib/`.
- **Esfuerzo estimado:** 10–13 h.
- **Riesgos:** Bajo (sólo modifica suites de test; cualquier fallo indica una violación real remanente).
- **Pruebas previas y posteriores:** Verificar cada nuevo guardia con un control negativo explícito (`*Controls.cs` en backend y casos AST sintéticos en Vitest) que pruebe que el test **sí falla** cuando se introduce la violación.
- **Criterios de aceptación:** `100 %` de los módulos opcionales cubiertos por `Application.UnitTests` y `ArchitectureTests`; `McpAddressPolicy` probado directamente; `featureDependencies` y `designArchitecture` cubriendo todas las carpetas de `src/`.
- **Estrategia de reversión:** `git revert` directo por archivo de test sin impacto en producción.

---

## Etapa 10 — Actualización de documentación

- **Objetivos:** Alinear la documentación arquitectónica, funcional, guías de retiro de módulos y `AGENTS.md` con el inventario y comportamiento real del código tras las Etapas 1–9, siguiendo la rutina de auditoría documental.
- **Hallazgos asociados:** `AG-34` (más actualización de los planes vigentes tocados en Etapas 2–8).
- **Archivos afectados:**
  - Backend: `docs/guides/quitar-whatsapp.md` (+ test de paridad de tablas en `ArchitectureTests/Modules/WhatsApp`), `AGENTS.md`, `docs/architecture/backend.md`, `docs/features/administracion.md`, `src/ArquitecturaBase.Application/ArquitecturaBase.Application.csproj`, `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`.
  - Frontend: `docs/guides/estandar-visual.md`, `src/features/roles/pages/RolesPage.tsx` (comentario), `src/test/AGENTS.md`, `docs/plans/2026-09-30-unificacion-mensajes.md`, `docs/mapa-de-instrucciones.md` (si se reubicó `VerifyDestinationDialog`).
- **Dependencias:** Etapas 5, 7, 8 y 9 completadas.
- **Tareas concretas:**
  1. Completar las 13 tablas reales en `docs/guides/quitar-whatsapp.md` (agregando `WhatsAppSettings` y `WhatsAppConversationalLoads`) y agregar un guardia liviano de paridad de entidades/tablas en `ArchitectureTests` para evitar que vuelva a desactualizarse.
  2. Actualizar la lista de los 7 módulos opcionales en `AGENTS.md` y `docs/architecture/backend.md:47`.
  3. Retirar las referencias a `GET /api/roles` (`administracion.md:127`, `RolesPage.tsx:32`), `TableSectionToggle` (`estandar-visual.md:34`) y `LoginLinkIssuer` (`Application.csproj:26-27`), y verificar cadenas y enlaces con `instructionChainSize.test.ts` / `InstructionChainSizeTests.cs`.
  4. Consolidar en las fuentes de premisas las decisiones cerradas y actualizar el estado de los planes existentes reutilizados (`2026-09-30-unificacion-mensajes.md` y `2026-12-08-escalabilidad-consultas-y-carga.md`).
- **Esfuerzo estimado:** 2–3 h.
- **Riesgos:** Nulo (sólo documentación y tests de enlaces/presupuesto de instrucciones).
- **Pruebas previas y posteriores:** `InstructionChainSizeTests` (backend), `instructionChainSize.test.ts` (frontend) y `node harnesses/documentation/runner.mjs`.
- **Criterios de aceptación:** Todas las cadenas de instrucciones bajo `30 KB`, cero enlaces rotos y paridad 1:1 entre entidades EF de `WhatsApp` y `quitar-whatsapp.md`.
- **Estrategia de reversión:** `git revert` del commit documental.

---

## Etapa 11 — Verificación final

- **Objetivos:** Confirmar de punta a punta la estabilidad, ausencia de regresiones, sincronización de contratos exportados y salud visual de ambos repositorios mediante una única corrida completa coordinada por el carril.
- **Hallazgos asociados:** Verificación integral de cierre (`AG-01` a `AG-34`).
- **Archivos afectados:** Ninguno (etapa exclusiva de verificación; si se regeneraron ejemplos HTTP exportados en Etapas 5 u 8, se valida que no existan diffs pendientes).
- **Dependencias:** Etapas 1 a 10 completadas y confirmadas en `main`.
- **Tareas concretas (todas las corridas pesadas a través de `pwsh -NoProfile -File harnesses/carril/carril.ps1 -- ...`):**
  1. **Backend completo:**
     - `dotnet build ArquitecturaBase.slnx` (`0` advertencias, `0` errores).
     - `dotnet test` completo (`Domain.UnitTests`, `Application.UnitTests`, `ArchitectureTests` en `< 30 s`, y `Api.IntegrationTests` con Testcontainers/Docker).
     - Exportación y verificación de ejemplos de contratos HTTP hacia `ArquitecturaBaseFront`.
  2. **Frontend completo:**
     - `npm run lint` (`oxlint` + `src/test/architecture`).
     - `npm run build` (`tsc -b && vite build`).
     - `npm run test` (suite Vitest completa).
     - `npm run test:visual` (Playwright completo verificando capturas en las piezas tocadas como `Sidebar` y `Picker`).
  3. **Higiene final de repositorios:**
     - Verificar `git status --short` limpio, `git ls-files --eol` con `0` archivos `w/mixed`, y `aspire stop` si se levantó el entorno integrado para recorrido manual.
- **Esfuerzo estimado:** 2–4 h (principalmente tiempo de máquina en carril + revisión de resultados).
- **Riesgos:** Bajo; si falla un test en la corrida completa, aplicar la regla del repositorio: corregir únicamente la causa, repetir sólo el test fallido y dejar que la siguiente corrida completa confirme el verde.
- **Pruebas previas y posteriores:** Las suites completas descritas arriba constituyen la puerta de cierre.
- **Criterios de aceptación:** `100 %` de compilación sin advertencias, suites unitarias, de arquitectura, de integración, de contratos y visuales en verde en ambos repositorios.
- **Estrategia de reversión:** Si una etapa previa revelara una incompatibilidad de integración no detectada en cortes parciales, revertir únicamente el commit causal mediante `git revert` y reejecutar sólo la suite afectada antes de cerrar.

---

## Anexo — Integración de puntos complementarios confirmados tras la comparación con Codex

Tras contrastar de forma independiente [`docs/reviews/2026-12-16-calidad-backend-frontend.md`](../reviews/2026-12-16-calidad-backend-frontend.md) y [`docs/plans/2026-12-16-limpieza-backend-frontend.md`](./2026-12-16-limpieza-backend-frontend.md) (ver §12 del informe de calidad), los hallazgos válidos adicionales de Codex se integran en nuestras 11 etapas sin abrir un segundo plan paralelo:

| Hallazgo de Codex confirmado | Etapa de este plan donde se ejecuta | Condición técnica de incorporación |
|---|---|---|
| **`Q02`** (`useAssistantSuggestion.ts`: reloj inicial obsoleto + `setInterval` de 1 s sin corte al vencer `429`) | **Etapa 2** (junto con esperas `429` y sugerencias WhatsApp) | Actualizar `setNow(Date.now())` al fijar `waitUntil` y cortar el intervalo al alcanzar `waitUntil` (o reutilizar `useCountdown`). |
| **`Q01`** (`JiraHelpdeskTicketClient.ReadCommentsAsync:361` acepta página vacía cuando `comments.Count < page.Total`) | **Etapa 3** (integridad de Soporte) | Devolver `Uncertain` cuando `page.Comments.Count == 0 && comments.Count < page.Total`, verificando previamente que comentarios internos restringidos de JSM no inflen `total`. |
| **`Q14`** (`ArcaVoucherReader.cs:34, 43` sin `.ThenBy(...)` de desempate antes de `.Take(limit)`) | **Etapa 3** (junto con `AG-09` en `ArcaVoucherReader`) | Desempatar secuencias por clave completa `(Environment, Cuit, PointOfSale, VoucherType)` y PDFs por `Id`. |
| **`Q03`, `Q04`, `Q05`, `Q06`** (consulta por dueño en purga IA, metadatos por archivo en carga conversacional, cabecera de catálogo repetida en `PreviewAsync` e indexación en `HelpdeskRequest.SyncTicket`) | **Etapa 4** (optimización de rendimiento medida) | Ejecutar después de los cuellos de botella mayores de `AG-21`, midiendo conteo SQL antes y después. |
| **`Q11` parcial** (`ToAccountOrNull`, `CanDownloadAsync`, `IsEncrypted`) y preservación de `ExternalDatabaseConnection.IsReadableAt` | **Etapa 5** (código muerto) | Incorporados en la Tarea 2 de la Etapa 5; **descartada** la eliminación por conteo léxico de los 34 tipos DTO exportados y descartado conservar `users/testData.ts` en `src/features/` o `TableSectionToggle.tsx`. |
| **`Q07`, `Q08`, `Q09`** (`LikePatterns` en `McpReader`/`ExternalDatabaseReader`, `useEntryColumns` en `FormEntryForm.tsx`, helper local de mensajes en `Helpdesk`) | **Etapa 6** (eliminación de duplicaciones) | Reutilizar las piezas ya existentes sin introducir abstracciones nuevas. |
| **`Q13`** (11 excepciones transitorias LV2–LV4 en `noPollingQueries.test.ts`) | Seguimiento existente de **`ADR 0043`** (`AB-305`, cerrado el 26/12/2026) | Quedan cinco. Siguen bajo la guardia automática `noPollingQueries.test.ts`, y cada una se retira cuando se toque su pantalla. |
