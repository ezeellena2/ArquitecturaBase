# Auditoría integral de calidad, arquitectura, rendimiento y limpieza — `ArquitecturaBase` y `ArquitecturaBaseFront`

- **Fecha:** 2026-12-16
- **Autor:** Antigravity (diagnóstico independiente previo a cualquier lectura de otros informes recientes)
- **Alcance:** repositorios hermanos `ArquitecturaBase` (backend .NET 10 + Aspire 13.6 + PostgreSQL + Redis) y `ArquitecturaBaseFront` (frontend React 19 + TypeScript 6 + Vite 8 + Tailwind CSS 4), evaluados módulo por módulo (núcleo, código compartido, 7 módulos opcionales de backend, 15 features de frontend, contratos HTTP/OpenAPI/ejemplos exportados, recursos/traducciones, arneses y suites de prueba). Excluidos repositorios multitenant y privados.
- **Modo de trabajo:** estrictamente diagnóstico y planificación sobre copias aisladas de los commits `HEAD`, sin modificar código productivo, tests, configuración, snapshots ni cambios locales en curso.

---

## 1. Resumen ejecutivo

La plantilla compuesta por **`ArquitecturaBase`** y **`ArquitecturaBaseFront`** presenta una **base arquitectónica notablemente sólida, disciplinada y superior al promedio de proyectos empresariales en .NET y React**: separación estricta de capas verificada sobre bytecode IL (`ArchitectureTests`), una sola puerta transaccional explícita (`IUnitOfWork.ExecuteInTransactionAsync`, ADR 0001), ausencia de ceremonias innecesarias (sin MediatR/CQRS artificial, AutoMapper ni Scrutor), aislamiento real de módulos opcionales mediante puertos en `Application/Interfaces/Channels`, caché compartido en Redis con scripts Lua single-flight y *fencing tokens* (ADR 0009/0032), tokens OIDC exclusivamente en memoria en el navegador, y validación cruzada de contratos JSON reales exportados entre `Api.IntegrationTests` y Vitest (`httpCohort`).

Sin embargo, el crecimiento acelerado hacia **7 módulos opcionales** (`BusinessForms` con `40.813` líneas netas en back y `22.405` en front, `WhatsApp`, `ArtificialIntelligence`, `Arca`, `Helpdesk`, `Mcp` y `ExternalDatabases`) introdujo **asimetrías de rigor entre los módulos maduros y los más recientes (`Mcp`, `ExternalDatabases`, `ScheduledJobsSettings`)**, además de defectos funcionales y de concurrencia que hoy pasan las suites en verde por puntos ciegos concretos en los tests.

### Síntesis cuantitativa de hallazgos propios (consolidados por causa raíz)

| Gravedad | Cantidad | Desglose por categoría |
|---|---:|---|
| **Crítica** | **3** | 3 Defectos demostrados (`AG-01` a `AG-03`) |
| **Alta** | **14** | 12 Defectos demostrados, 1 Riesgo condicional, 1 Deuda de mantenimiento crítica en guardias (`AG-04` a `AG-17`) |
| **Media** | **12** | 5 Defectos demostrados, 2 Riesgos condicionales, 4 Deudas de mantenimiento, 1 Oportunidad de simplificación (`AG-18` a `AG-29`) |
| **Baja** | **5** | 2 Deudas de mantenimiento, 3 Oportunidades de simplificación (`AG-30` a `AG-34`) |
| **Total** | **34** | + **8 falsos positivos investigados y descartados con contraprueba** (§9) |

### Los problemas de mayor impacto identificados

1. **Bloqueos permanentes en flujos críticos del SPA (`AG-01`, `AG-10`, `AG-11`):**
   - `LoginCodePage.tsx` queda trabada indefinidamente en «Verificando…» si `POST /account/login-code/verify` sufre un corte de red, un `5xx` o cancelación (`AG-01`), y `OtpInput.tsx` impide borrar con `Backspace` o sobrescribir cuando la casilla enfocada ya tiene un dígito (por ejemplo, al corregir el 6.º dígito del código, `AG-11`).
   - Diez pantallas paginadas pasan `true` fijo a `usePagination(..., waitingForDefault)` y quedan en carga/deshabilitadas para siempre si falla `GET /api/settings/presentation` sin `?pageSize=` en la URL (`AG-10`).
2. **Regla condicional rota en carga de archivos de Formularios (`AG-02`):**
   - `BusinessFormRecordRecorder.FilesFit` valida `MinFiles`/`MaxFiles` de preguntas `photo` y `document` **antes** de evaluar `ShowWhen` (`CO1-A`), rechazando el 100 % de los envíos cuando una foto/documento obligatorio está oculto por condición y aceptando archivos adjuntos en preguntas ocultas.
3. **Bypass por DNS de la política de red/túnel en Bases Externas y brechas HTTP 500 en MCP / Publicación de Formularios / Entradas hostiles (`AG-03`, `AG-05`, `AG-06`, `AG-07`):**
   - `ExternalDatabaseTargetPolicy` restringe el rango de puertos de túnel (`14330–14399`) comparando literalmente el string `"127.0.0.1"` antes de resolver DNS y no bloquea IPs resueltas de loopback (`127.0.0.0/8`, `::1`), link-local (`169.254.0.0/16`), WireServer (`168.63.129.16`) ni redes privadas RFC1918 (`AG-03`).
   - `Mcp` acepta espacios en secretos `Bearer` al guardar (`201`), pero lanza `FormatException` no capturada (**HTTP 500**) al descubrir herramientas o usarlas desde IA, y bloquea el cupo `MaxEnabledTools` contando herramientas de conexiones pausadas (`AG-05`).
   - `FormPublicationStatusService.GetAsync` descifra `ProtectedManifest` sin `try/catch`, devolviendo **HTTP 500** justo cuando `FormPublicationDispatchService` dejó la operación en `Uncertain` (`ManifestUnreadable`) para que el operador pueda descartarla (`AG-06`).
   - `Email.Create` y los validadores de `Users`/`Profile`/`Roles` aceptan `\u0000` (NUL) y caracteres de control, disparando `PostgresException 22021` (**HTTP 500**) en endpoints anónimos y autenticados (`AG-07`).
4. **Portabilidad CRLF rota en migraciones y carreras de concurrencia (`AG-04`, `AG-08`, `AG-09`):**
   - `20261214150721_AddScheduledJobPolicies.cs` usa un literal crudo multilínea `"""..."""` sin `*.cs text eol=lf` en `.gitattributes`: en cualquier checkout limpio en Windows con `core.autocrlf=true`, falla `MigrationSqlPortabilityTests.Migration_operations_have_portable_sql_values` (`AG-04`).
   - Tres carreras de concurrencia reales: TOCTOU sin relectura tras `LockAsync` en `ProfileEmailLinker`, colisión `DbUpdateConcurrencyException` (**HTTP 500** hacia Meta) por locks disjuntos entre `WhatsAppWebhookPersistence` y `WhatsAppContactLinker`, y `23505` -> **HTTP 500** en alta/renombre concurrente de `RoleService` (`AG-08`).
   - Bucles infinitos de despertar cada **30 s** en Wolverine en `Arca` (comprobante autorizado sin PDF con versión futura de `PayloadJson`) y `Helpdesk` (`ClassificationState == Requested` en backoff) (`AG-09`).
5. **Puntos ciegos en las guardias automáticas (`AG-17`, `AG-26`):**
   - `McpAddressPolicy` (toda la defensa anti-SSRF de MCP) tiene **0 ejecuciones en tests** porque `McpTestModule` sustituye el `PrimaryHandler`; `Mcp` y `ExternalDatabases` tienen **0 archivos en `Application.UnitTests`**; `BoundedReaderQueryTests` exime involuntariamente a los **7 módulos opcionales** por comparar el namespace exacto del núcleo sin `ModuleNamespaces.Canonical`; y `ArchitectureTests` tarda **`500,6 s`** porque `CallSites.Open<T>` reabre `ModuleDefinition` sin caché y recorre las 182 migraciones EF en cada test.

---

## 2. Estado de los repositorios, entorno, finales de línea y separación del trabajo en curso

### 2.1 Identificación exacta de los commits auditados y herramientas

| Repositorio | Rama | Commit `HEAD` auditado (copia aislada) | Estado del árbol original | Finales de línea en `HEAD` aislado |
|---|---|---|---|---|
| `ArquitecturaBase` | `main` | `fb4400e72eec4deab2b8063491075de5d8500660` (*"docs(planes): organizar el armado privado y las cinco etapas de verificación (AB-283, AB-291)"*) | **251 entradas locales sin commitear** (`199 M`, `14 D`, `38 ??`), preservadas intactas | `core.autocrlf=true`; `5.874` `i/lf w/crlf`, `7` `i/lf w/lf` (`eol=lf`: `*.sh` y `harnesses/git-hooks/*`), `23` `i/lf w/lf (-text)`, `113` binarios `-text`, `34` `none`, **`0` `w/mixed`** |
| `ArquitecturaBaseFront` | `main` | `8e59b0d7eecdbd4064a9ca0a07de3829408c579b` (*"fix(ia): limpiar marcas de Markdown en respuestas de texto plano de Inicio (AB-331)"*) | **Limpio (`0` archivos modificados o sin seguimiento)** | `core.autocrlf=true`; `1.843` `i/lf w/crlf`, `21` `i/lf w/lf (-text)`, `1.458` binarios `-text`, `771` `none` (archivos cortos/vacíos), **`0` `w/mixed`** |

- **Herramientas verificadas en el entorno:** `.NET SDK 10.0.405` (runtime `.NET 10.0.16`), `Node.js v24.14.0`, `npm 11.9.0`, `git 2.55.0.windows.3`, `Docker 29.3.1`, `Python 3`.
- **Aislamiento aplicado:** se materializaron copias limpias de ambos `HEAD` con índice Git funcional compartiendo objetos en modo solo lectura (`alternates`) fuera de los repositorios, sin ejecutar `checkout`, `stash`, `reset`, ramas ni commits sobre los directorios de trabajo originales.

### 2.2 Separación explícita del trabajo en curso (WIP) en `ArquitecturaBase`

Todo el diagnóstico, las métricas y las pruebas de este informe corresponden estrictamente a los commits confirmados (`fb4400e72` y `8e59b0d7`). De forma separada, la inspección no intrusiva (`git status --porcelain` y `git ls-files --eol`) del árbol de trabajo original de `ArquitecturaBase` muestra:

1. **Naturaleza del WIP local (248 rutas propias + documentos sin seguimiento):** migración transversal en curso desde el transporte local/durabilidad PostgreSQL de Wolverine (`ADR 0039`) hacia mensajería por **RabbitMQ** y ejecución sin sondeo periódico en Hangfire (`PassiveHangfireServer`, `ADR 0049` / `ADR 0050`), tocando `AppHost`, `Program.cs`, `IMessageOutbox`, los consumidores `*RoundService` de correo y módulos, workflows de despliegue y documentación del sitio.
2. **Advertencia de higiene de finales de línea en el WIP (no presente en `HEAD` salvo su causa raíz en `.gitattributes`):** el árbol de trabajo original tiene `2.928` archivos en `w/lf`, `2.920` en `w/crlf` y **12 archivos con finales de línea mezclados (`w/mixed`, líneas `CRLF` y `LF` dentro del mismo archivo)**:
   - `docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md`
   - `docs/plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md`
   - `src/ArquitecturaBase.Application/Models/StructuredData/StructuredRecordReadModels.cs`
   - `src/ArquitecturaBase.Application/Modules/Mcp/Services/McpConnectionService.cs`
   - `src/ArquitecturaBase.Application/Modules/Mcp/Services/McpDiscoveryPolicy.cs`
   - `src/ArquitecturaBase.Application/Modules/Mcp/Services/McpToolReviewService.cs`
   - `src/ArquitecturaBase.Domain/Files/AGENTS.md`
   - `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261214150721_AddScheduledJobPolicies.cs` *(ver Hallazgo `AG-04`)*
   - `tests/ArquitecturaBase.Api.IntegrationTests/Users/UserSoftDeleteTests.cs`
   - `tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/ArtificialIntelligence/AGENTS.md`
   - `tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/WhatsApp/WhatsAppAssistantContextFixture.cs`
   - `tests/ArquitecturaBase.ArchitectureTests/Modules/ArtificialIntelligence/AGENTS.md`

---

## 3. Inventario real de módulos y cobertura con trazas de punta a punta

### 3.1 Inventario descubierto

- **Backend (`ArquitecturaBase`):**
  - **6 proyectos en `src/`:** `Domain`, `Application`, `Infrastructure`, `Api`, `ServiceDefaults`, `AppHost`.
  - **Núcleo transversal:** Identidad y OIDC (`OpenIddict` + `ASP.NET Core Identity` + Google), Usuarios, Roles y Permisos, Perfil y verificación de destinos, Configuración e imágenes de marca (`SystemSettings`), Tareas programadas (`Hangfire`), Cola transaccional de correo (`QueuedDeliveries` + `MailKit`), Archivos privados (`Azure.Storage.Blobs` + `SkiaSharp` + `OpenMcdf`), Caché (`RedisCache` con Lua), Mensajería transaccional (`Wolverine` `IMessageOutbox`), Avisos en vivo por SSE (`LiveNoticeHub`), Límites globales y observabilidad (`OpenTelemetry`).
  - **7 módulos opcionales en `Modules/<Módulo>`** *(nota: `AGENTS.md` raíz y `docs/architecture/backend.md:47` enumeraban sólo 5, omitiendo `ExternalDatabases` y `Mcp`, ver `AG-34`)*:
    1. `Arca` (conexión WSAA/WSFEv1, certificados/robot, padrón, puntos de venta y facturación electrónica con PDF).
    2. `ArtificialIntelligence` (conexión OpenAI/compatible, información del negocio, asistente conversacional en Inicio con herramientas, archivos, audio y presupuesto mensual, más agente WhatsApp).
    3. `BusinessForms` (carpetas, borradores, publicación asíncrona, catálogos/importación/feeds, registros/respuestas, aprobaciones, PDFs, datos por persona, documentos recibidos estructurados y etapas E1–E5 de carga conversacional).
    4. `ExternalDatabases` (catálogo de bases SQL Server de solo lectura por túnel local `127.0.0.1:14330-14399` o red, certificados X.509 fijados y capacidades de consulta para IA).
    5. `Helpdesk` (pedidos de soporte con adjuntos y grabación de pantalla subida directo a Blob Storage, despacho durable a Jira Service Management, clasificación con IA y sincronización bidireccional de comentarios).
    6. `Mcp` (conexiones a servidores MCP remotos sobre Streamable HTTP, descubrimiento y revisión de herramientas escalares de solo lectura para el asistente de Inicio).
    7. `WhatsApp` (configuración Meta Cloud API, plantillas, códigos/invitaciones, webhook HMAC, bandeja de conversación humana/IA con adjuntos, Flows firmados RSA-OAEP/AES-GCM y carga conversacional).
  - **4 proyectos en `tests/` + `harnesses/`:** `Domain.UnitTests`, `Application.UnitTests`, `ArchitectureTests`, `Api.IntegrationTests`, más `harnesses/{carril,documentation,git-hooks}`.

- **Frontend (`ArquitecturaBaseFront`):**
  - **Núcleo de aplicación:** `src/app` (router, providers, shells de navegación/menú), `src/auth` (OIDC PKCE en memoria, `SessionRecovery`, `ProtectedRoute`, `SignOutFromOtherTabs`, permisos), `src/layouts` (`AppLayout`, `Sidebar`, `Topbar`, `Breadcrumbs`, `UserMenu`, `ScreenRecordingBar`), `src/shared` (`api`, `hooks`, `i18n`, `lib`, `ui`), `src/locales/{es,en}` (22 namespaces × 2 idiomas = 44 JSON).
  - **15 features en `src/features/`:** `arca`, `artificial-intelligence`, `auth`, `business-forms`, `errors`, `external-databases`, `helpdesk`, `home` *(redirección/alias mínimo de 11 líneas; Inicio real vive en `artificial-intelligence` / `WelcomePage`)*, `mcp`, `profile`, `roles`, `settings`, `usage` *(módulo transversal CO1-B de consumo IA/WhatsApp/ARCA)*, `users`, `whatsapp`.
  - **Fuera del bundle productivo:** `design-lab/` (117 archivos de exploración histórica/propuestas), `src/test/` (arnés Vitest + MSW + `httpCohort`, tests de arquitectura AST y catálogo/escenas Playwright).

### 3.2 Cobertura y trazas reales verificadas de punta a punta

En cada módulo se trazó el recorrido completo desde la pantalla o disparador externo hasta la persistencia o proveedor y de vuelta al usuario, incluyendo errores, permisos, cancelación, concurrencia y reintentos:

| Área / Módulo | Caso trazado de punta a punta (Front → API → Dominio/Persistencia/Proveedor → Front) | Hallazgos derivados en la traza |
|---|---|---|
| **Identidad, OIDC y Sesión** | `LoginPage` (PKCE en `sessionStorage`) → `POST /account/login-code` (`SignInCodeIssuer` + `EmailQuotaGuard` + `QueuedDelivery` cifrada con DataProtection) → `LoginCodePage` (`OtpInput`) → `POST /account/login-code/verify` (`CommitPolicy.OnAnyResult` + `LoginAudit` + cookie `.AspNetCore.Identity.Application` fuera de transacción) → `/connect/authorize` → `/connect/token` (tokens en `InMemoryWebStorage`) → `SessionRecovery` (`/silent-renew.html`) y `SignOutFromOtherTabs` (`BroadcastChannel`). | `AG-01`, `AG-07`, `AG-11`, `AG-25`, `AG-29` |
| **Usuarios, Roles, Permisos y Perfil** | `UsersPage`/`UserEditDialog` → `PUT /api/users/{id}` (`LockDestinations` → `UserRepository.LockAsync` → `ExpectedRevision` → `PermissionDelegationGuard` → `FOR KEY SHARE` en `AspNetRoles` → `users:admins` → `AdministrativeChange`); `RoleEditorPage` → `POST/PUT /api/roles` → `LiveNoticeOutbox.RefreshRolePermissions`; `ProfilePage`/`VerifyDestinationDialog` → `PUT /api/me/email` (`ProfileEmailLinker` con doble código N11). | `AG-07`, `AG-08`, `AG-13`, `AG-16`, `AG-23`, `AG-24`, `AG-25` |
| **Configuración, Marca y Tareas (`Hangfire`)** | `GeneralSettingsPage`/`AppearancePage` → `PATCH /api/settings` (`FOR UPDATE` en singleton `SystemSettings` + `SystemSettingsCache.InvalidateAsync` en Redis) y `POST /api/settings/brand/{logo\|icon}` (`SkiaImageInspector` + subida compensada a Blob); `CleanupSettingsPage` → `PUT /api/settings/jobs` → `ScheduledJobsChanged` → `HangfireRecurringJobRegistrar` (`AcquireDistributedLock`). | `AG-04`, `AG-10`, `AG-14`, `AG-19`, `AG-24`, `AG-30` |
| **Correo, Archivos, Redis y `LiveNotices` SSE** | `EmailDeliveryRoundService` (`FOR UPDATE SKIP LOCKED` + lease 2 min + `SmtpEmailSender` con corte pre-`DATA` retryable vs post-`DATA` `Uncertain` N8); `PrivateFileCleanupService` (lotes de 128 contra `IStoredFileRetentionSource`); `RedisCache` (Lua lease + `CacheFactoryScope`); `GET /api/live-notices` (`Last-Event-ID`, watchdog 65 s, ventana 300 ms y diferimiento en pestaña oculta). | `AG-07`, `AG-12`, `AG-21`, `AG-22`, `AG-30` |
| **`BusinessForms` (Formularios)** | `FormBuilderPage` → `PUT /api/forms/definitions/{id}` → `POST .../publications` (`FormPublicationAcceptanceService` + `ProtectedManifest` → `FormPublicationDispatchService` hacia Meta Flows) + `GET .../publications/{requestId}` (`FormPublicationStatusService`); `FormNewResponsePage` → `POST .../files` + `POST .../records` (`BusinessFormRecordRecorder` + `FormRecordSubmissionValidator`); `FormPdfDesignPage` / `FormPdfActionService`; `CatalogEditorPage` y retención de borradores. | `AG-02`, `AG-06`, `AG-14`, `AG-21`, `AG-24`, `AG-30`, `AG-32` |
| **`WhatsApp`** | `POST /webhooks/whatsapp` (firma HMAC-SHA256 en `WhatsAppWebhookSignatureVerifier` → `WhatsAppWebhookPersistence` con advisory lock → `WhatsAppInboundProcessor`: respuestas de Flows cifradas, documentos recibidos `WhatsAppReceivedDocumentDispatchService`, carga conversacional `WhatsAppConversationRepository` y asistente `WhatsAppAssistantTurnCoordinator`) → `WhatsAppChatLiveNoticeInterceptor` → `WhatsAppChatPage` (`ChatLoad`). | `AG-08`, `AG-18`, `AG-21`, `AG-24`, `AG-30`, `AG-34` |
| **`ArtificialIntelligence` + `Usage`** | `AiAssistantPage` (adjunto/grabación `useAudioRecorder` → `POST /api/ai/assistant/turns` con `AiTransactionContribution` + lock `ai-assistant-budget:installation` → `AiAssistantCoordinator` + ejecución de capacidades locales/bases externas/MCP → conciliación de presupuesto mensual `AiUsageMonth`) y `UsagePage` (`GET /api/ai/usage`, `/api/whatsapp/usage`, `/api/arca/usage`). | `AG-12`, `AG-15`, `AG-20`, `AG-21`, `AG-32` |
| **`Arca`** | `ArcaConnectionPage` (`SetupZones` + `RobotZone` + `CertificateNoticeDialog`) → `ArcaCertificateRobotProcessor`; emisión de comprobante `ArcaVoucherIssuer` → `ArcaVoucherRoundService` → `ArcaVoucherProcessor` (WSAA ticket cacheado + WSFEv1 `FECAESolicitar`, estado `Uncertain` con consulta previa `FECompConsultar` antes de reintentar, generación de PDF y registro en `FormIssuedCatalogItemRecorder`). | `AG-09`, `AG-12`, `AG-14`, `AG-20`, `AG-21`, `AG-28`, `AG-30` |
| **`Helpdesk` (Soporte)** | Toast con `traceId` W3C (SO60-A) + `ScreenRecordingBar` (`screenRecording.ts`) → `NewHelpdeskRequestPage` (`videoUpload.ts` → SAS directo a Blob → `POST /api/helpdesk/requests`) → `HelpdeskDispatchService` (clasificación IA + creación/adjuntos en Jira) y `HelpdeskPage`/`RequestConversation` (`POST /api/helpdesk/refresh` → `HelpdeskSyncService` + cookie `helpdesk-playback`). | `AG-09`, `AG-13`, `AG-15`, `AG-20`, `AG-21`, `AG-24`, `AG-29` |
| **`ExternalDatabases`** | `ExternalDatabasesPage`/`ExternalDatabaseDialog` → `POST /api/external-databases/certificate/inspect` → `POST/PUT /api/external-databases` (`ExternalDatabasesKeyRing` AES-GCM) → `POST /api/external-databases/{id}/test` (`ExternalDatabaseTargetPolicy` + `PinnedServerCertificateFile` + `SqlClientExternalDatabaseConnector` verificando solo lectura) → `ExternalDatabaseAssistantCapabilitySource`. | `AG-03`, `AG-13`, `AG-14`, `AG-17`, `AG-20`, `AG-21`, `AG-28`, `AG-29` |
| **`Mcp`** | `McpConnectionsPage`/`McpConnectionDialog` → `POST /api/mcp/connections` (`McpKeyRing`) → `POST /api/mcp/connections/{id}/discover` (`McpAddressPolicy` + `StreamableHttpMcpClient` JSON-RPC `initialize` + `tools/list`) → `McpConnectionPage`/`McpToolDialog` (`PUT .../tools/{toolName}`) → `McpAssistantCapabilitySource` (`tools/call`). | `AG-05`, `AG-13`, `AG-14`, `AG-17`, `AG-20`, `AG-28` |

---

## 4. Métricas obtenidas

### 4.1 Metodología de medición y qué NO demuestran estas métricas

- **Cómo se calcularon:** conteo determinista por script sobre las copias aisladas de `HEAD` (`fb4400e72` y `8e59b0d7`), separando estrictamente **código de producto**, **recursos/traducciones**, **migraciones manuales vs diseñadores autogenerados de EF Core**, **arneses/herramientas**, **laboratorio de diseño fuera del build**, **fixtures HTTP exportados**, **tests** y **capturas visuales**.
- **Definiciones:** «Líneas netas» excluye líneas en blanco y líneas de comentario puro (`//`, `///`, bloques `/* ... */`). «Puntos de decisión» suma ramificaciones sintácticas (`if`, `else if`, `case`, `catch`, `for`, `foreach`, `while`, operador `?` ternario, `&&`, `||`, `??`) como aproximación estática homogénea de complejidad ciclomática acumulada.
- **Qué NO demuestran:** un conteo alto de tests (`9.384` atributos `[Fact]`/`[Theory]` en back y `5.054` bloques `it`/`test` en front) **no demuestra porcentaje de cobertura de líneas/ramas** (no se ejecutó instrumentación Coverlet/V8 para no alterar ni duplicar la corrida completa diaria) ni ausencia de defectos: como prueban `AG-01`, `AG-02`, `AG-05`, `AG-11` y `AG-17`, módulos con decenas de tests pueden dejar flujos enteros sin ejercitar cuando un mock sustituye una pieza crítica (`McpAddressPolicy`) o solo prueba el camino feliz. De igual modo, el tamaño de un archivo no justifica por sí solo partirlo si es cohesivo.

### 4.2 Backend (`ArquitecturaBase` @ `fb4400e72`)

#### Separación por tipo de artefacto

| Categoría | Archivos | Líneas totales | Líneas netas de código | Clases / Records / Structs | Interfaces | Enums | Métodos aprox. |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Producto C# (`src/`, sin migraciones)** | **2.707** | **153.118** | **119.426** | **3.722** | **490** | **170** | **10.936** |
| Recursos `.resx` (`es` + `en`) | 60 | 11.499 | 2.808 claves `<data>` | — | — | — | — |
| Migraciones EF (`Migrations/*.cs` propias) | 182 | 15.106 | 12.183 | 182 | 0 | 0 | 364 |
| Código generado EF (`*.Designer.cs` + `ModelSnapshot.cs`) | 181 | 864.163 | 631.355 | 181 | 0 | 0 | 362 |
| Tests C# (`tests/`, 4 proyectos) | 1.902 | 277.752 | 235.719 | — | — | — | `9.384` `[Fact]`/`[Theory]` |
| Arneses C# (`harnesses/`) | 87 | 15.968 | 13.181 | — | — | — | — |

#### Distribución de producto por capa (`src/`, sin migraciones)

| Proyecto / Capa | Archivos | Líneas totales | Líneas netas | Tipos (`class`/`record`/`struct`) | Interfaces | Enums |
|---|---:|---:|---:|---:|---:|---:|
| `ArquitecturaBase.Domain` | 269 | 16.430 | 11.985 | 256 | 9 | 76 |
| `ArquitecturaBase.Application` | 1.596 | 80.781 | 63.424 | 2.248 | 459 | 80 |
| `ArquitecturaBase.Infrastructure` | 600 | 46.292 | 36.506 | 853 | 19 | 13 |
| `ArquitecturaBase.Api` | 239 | 9.394 | 7.336 | 363 | 3 | 1 |
| `ArquitecturaBase.ServiceDefaults` | 2 | 166 | 132 | 2 | 0 | 0 |
| `ArquitecturaBase.AppHost` | 1 | 55 | 43 | 0 | 0 | 0 |

#### Distribución de producto y tests por módulo (Backend)

| Módulo | Archivos `src/` | Líneas netas `src/` | Interfaces | Puntos de decisión | Archivos `tests/` | Atributos `[Fact]`/`[Theory]` | `Application.UnitTests` | `ArchitectureTests` |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| **Núcleo (`Core`)** | 593 | 19.337 | 125 | 2.382 | 476 | 1.747 | 495 | 152 |
| `BusinessForms` | 782 | 40.813 | 138 | 6.808 | 571 | 3.091 | 1.787 | 31 |
| `WhatsApp` | 561 | 29.392 | 109 | 4.651 | 437 | 2.448 | 1.568 | 19 |
| `ArtificialIntelligence` | 259 | 10.559 | 44 | 1.662 | 200 | 945 | 513 | 15 |
| `Arca` | 269 | 8.403 | 44 | 1.074 | 116 | 555 | 206 | 7 |
| `Helpdesk` | 165 | 7.609 | 21 | 1.080 | 85 | 546 | 183 | 3 |
| `Mcp` | 37 | 1.982 | 4 | 317 | **6** | **14** | **0** | 2 |
| `ExternalDatabases` | 41 | 1.331 | 5 | 208 | **11** | **38** | **0** | **0** |
| **Total** | **2.707** | **119.426** | **490** | **18.182** | **1.902** | **9.384** | **4.752** | **229** *(284 casos expandidos)* |

*(Completan los `9.384` atributos: `Domain.UnitTests` con `1.132` —`1.784` casos expandidos con `[InlineData]`— y `Api.IntegrationTests` con `3.271`).*

### 4.3 Frontend (`ArquitecturaBaseFront` @ `8e59b0d7`)

#### Separación por tipo de artefacto

| Categoría | Archivos | Líneas totales | Líneas netas | Funciones / Componentes aprox. | Llamadas `useEffect` | Bloques `it` / `test` |
|---|---:|---:|---:|---:|---:|---:|
| **Producto TS/TSX/CSS (`src/`, sin `test` ni `*.test.*`)** | **686** | **62.461** | **52.852** | **3.192** | **296** | — |
| Traducciones (`src/locales/{es,en}/*.json`) | 44 | 11.988 | 11.988 | — | — | — |
| Laboratorio fuera del build (`design-lab/`) | 117 | 13.790 | 11.969 | — | — | — |
| Tests unitarios/integración (`src/**/*.test.{ts,tsx}`) | 563 | 87.934 | 74.353 | — | — | 4.613 |
| Tests de arquitectura (`src/test/architecture/*`) | 8 | 1.464 | 1.234 | — | — | 67 *(105 c/paridad)* |
| Escenas y catálogo visual (`src/test/visual/*`) | 150 | 18.702 | 16.037 | — | — | 363 |
| Arnés de tests (`src/test/`, sin `visual`/`architecture`/fixtures) | 24 | 1.366 | 1.136 | — | — | 11 |
| Fixtures HTTP exportados del backend (`http-examples` / mocks) | 818 | 6.453 | 6.453 | — | — | — |
| Capturas visuales de referencia (`*.png`) | 847 | — | — | — | — | — |

#### Distribución de producto por carpeta y feature (`src/`)

| Carpeta / Feature | Archivos prod. | Líneas netas prod. | Puntos de decisión | `useEffect` | Archivos `*.test.*` |
|---|---:|---:|---:|---:|---:|
| `src/shared` (`ui`, `api`, `lib`, `hooks`, `i18n`) | 154 | 8.768 | 1.716 | 62 | 92 |
| `src/layouts` | 14 | 1.545 | 384 | 12 | 9 |
| `src/index.css` + entrypoints (`main`, `App`, `silent-renew`) | 4 | 661 | 1 | 0 | 1 |
| `src/app` | 13 | 593 | 121 | 6 | 3 |
| `src/auth` | 17 | 503 | 98 | 7 | 8 |
| `features/business-forms` | 267 | 22.405 | 4.812 | 126 | 258 |
| `features/whatsapp` | 68 | 4.711 | 989 | 26 | 63 |
| `features/artificial-intelligence` | 32 | 3.491 | 694 | 20 | 31 |
| `features/helpdesk` | 14 | 2.464 | 498 | 14 | 18 |
| `features/users` | 12 | 1.973 | 412 | 5 | 14 |
| `features/arca` | 23 | 1.410 | 287 | 5 | 18 |
| `features/mcp` | 9 | 1.098 | 219 | 3 | 8 |
| `features/settings` | 9 | 1.003 | 183 | 4 | 10 |
| `features/roles` | 7 | 948 | 176 | 2 | 8 |
| `features/external-databases` | 8 | 879 | 171 | 2 | 7 |
| `features/auth` | 11 | 837 | 164 | 1 | 7 |
| `features/profile` | 8 | 831 | 159 | 1 | 9 |
| `features/usage` | 11 | 653 | 118 | 0 | 8 |
| `features/errors` | 1 | 16 | 1 | 0 | 0 |
| `features/home` | 1 | 11 | 0 | 0 | 0 |

### 4.4 Archivos de mayor tamaño y concentración de complejidad

- **Backend (`src/`, excluyendo migraciones):**
  1. `Infrastructure/LiveNotices/LiveNoticeHub.cs` (`659` líneas totales / `521` netas, `89` decisiones)
  2. `Application/Modules/WhatsApp/Services/Inbound/WhatsAppInboundProcessor.cs` (`503` totales / `428` netas, `84` decisiones)
  3. `Application/Modules/BusinessForms/Validation/FormRecordSubmissionValidator.cs` (`455` totales / `391` netas, `112` decisiones)
  4. `Infrastructure/Modules/ArtificialIntelligence/Providers/OpenAiResponsesClient.cs` (`448` totales / `376` netas, `79` decisiones)
  5. `Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppAssistantReader.cs` (`438` totales / `372` netas, `68` decisiones)
  6. `Infrastructure/Modules/Mcp/Protocol/StreamableHttpMcpClient.cs` (`398` totales / `334` netas, `71` decisiones)
- **Frontend (`src/`):**
  1. `src/layouts/components/Sidebar.tsx` (`949` totales / `810` netas, `214` decisiones — mezcla shell, drawer móvil, segundo panel geométrico, árbol recursivo de carpetas y contadores de formularios)
  2. `src/features/business-forms/pages/CatalogEditorPage.tsx` (`742` totales / `648` netas, `149` decisiones)
  3. `src/features/business-forms/pages/FormBuilderPage.tsx` (`684` totales / `592` netas, `131` decisiones)
  4. `src/shared/ui/VerifyDestinationDialog.tsx` (`659` totales / `568` netas, `138` decisiones — ubicada en `shared/ui` pero acoplada a `auth`, `profile` y 6 endpoints)
  5. `src/shared/api/liveNotices.ts` (`638` totales / `531` netas, `119` decisiones y `14` variables mutables a nivel módulo)
  6. `src/features/business-forms/components/ResponseEditContent.tsx` (`605` totales / `524` netas, `117` decisiones)
  7. `src/features/artificial-intelligence/pages/AiAssistantPage.tsx` (`572` totales / `494` netas, `112` decisiones)

---

## 5. Evaluación de los 30 criterios de `docs/guides/revisar-arquitectura.md` en tres escenarios

Escenarios evaluados:
1. **Hoy (1 instancia):** despliegue actual por instalación con una réplica de API + PostgreSQL + Redis + Blob Storage.
2. **Varias copias (multi-instancia):** 2 o más réplicas simultáneas detrás de balanceador y durante despliegues *rolling* (`N` y `N-1`).
3. **Gran escala:** alto volumen acumulado de registros/archivos/mensajes (cientos de miles a millones) y alta concurrencia de usuarios simultáneos.

| # | Criterio | 1 instancia | Varias copias | Gran escala | Diagnóstico técnico (separando problemas comprobables, trade-offs deliberados y riesgos futuros) |
|---|---|:---:|:---:|:---:|---|
| 1 | Organización y estructura | Bien | Bien | Bien | Simetría ejemplar entre núcleo y `Modules/<M>`; frontera entre features en `src/features/*` mayormente limpia (con huecos puntuales en `layouts`/`auth`/`shared`, `AG-17`). |
| 2 | Dependencias y capas | Bien | Bien | Bien | `Domain` solo BCL; `Application` libre de EF/ASP.NET/HttpContext; `Api` solo compone `Infrastructure` en `Program.cs`. |
| 3 | Flujo y frontera HTTP | Aceptable | Aceptable | Bien | Recorrido `Controller → I*Service → *Service` uniforme, excepto `ScheduledJobsSettingsController`/`Service` (`AG-19`) y 4 rutas HTTP sin consumidores (`AG-30`). |
| 4 | Modelo de dominio y reglas | Aceptable | Aceptable | Bien | Invariantes ricos en entidades; fallan `FilesFit` con `ShowWhen` en `BusinessForms` (`AG-02`), `Email.Create` / textos sin filtro de `\0` y controles (`AG-07`), y `CountEnabledToolsAsync` en `Mcp` (`AG-05`). |
| 5 | Estado mutable y ciclo de vida | Bien | Aceptable | Aceptable | Máquinas de estado explícitas (`LoginCode`, `QueuedDelivery`, `ArcaVoucher`, `HelpdeskRequest`, `FormPublicationOperation`), con brecha al leer manifiestos ilegibles en `Uncertain` (`AG-06`). |
| 6 | Transacciones y atomicidad | Bien | Bien | Bien | `IUnitOfWork.ExecuteInTransactionAsync` único punto de guardado (`TransactionBoundaryTests`), cookies y efectos externos fuera de transacción. En front, `SetupZones` de ARCA hace un setup no atómico en 2 pasos (`AG-12`). |
| 7 | Concurrencia y carreras | Débil | Débil | Débil | Pese al buen diseño general de locks, hay defectos reales comprobados: TOCTOU en `ProfileEmailLinker`, `DbUpdateConcurrencyException` 500 en webhook WhatsApp, `23505` 500 en `RoleService` (`AG-08`), `MessageId` sin fijar en `WhatsAppReceivedDocumentDispatchService` (`AG-18`), `HelpdeskSync.TryRequest` (`AG-20`) y 6 editores del front que pisan o pierden datos en `409` (`AG-14`). |
| 8 | Idempotencia y reintentos | Bien | Bien | Bien | Excelente manejo de estado incierto externo (ADR 0018): SMTP post-`DATA` no reenvía, ARCA consulta `FECompConsultar` antes de reintentar, mutaciones HTTP del front no reintentan solas. |
| 9 | Errores y respuestas | Aceptable | Aceptable | Aceptable | RFC 9457 `ProblemDetails` con `code` y `traceId`; sin embargo, hay 5 rutas que escapan como **HTTP 500** (`AG-03`, `AG-05`, `AG-06`, `AG-07`, `AG-08`, `AG-20`) y desvíos del contrato de mensajes/SO60-A en el front (`AG-24`). |
| 10 | Persistencia y consultas | Aceptable | Aceptable | Débil | Separación Repositorios vs Lectores (`AsNoTracking`) sólida en el núcleo, pero `WhatsAppConversationRepository.LoadAsync` ejecuta doble `SELECT FOR UPDATE` (`AG-18`), `ScheduledJobsSettingsService` lee con tracking (`AG-19`), `BoundedReaderQueryTests` no audita módulos (`AG-17`) y hay cargas en memoria costosas (`AG-21`). |
| 11 | Migraciones y evolución | Débil (Win) | Aceptable | Bien | `MigrationCoexistenceTests` cuida despliegues rolling `N`/`N-1`, pero `AddScheduledJobPolicies` rompe `MigrationSqlPortabilityTests` en Windows por CRLF (`AG-04`) y `ArcaVoucherStore.FindPdfAsync` entra en bucle de 30 s ante `PayloadJson` de versión futura (`AG-09`). |
| 12 | Caché y estado compartido | Bien | Bien | Aceptable | `RedisCache` con Lua + fencing token + `CacheFactoryScope` y caída limpia a PostgreSQL (ADR 0032). En el front, fugas de estado en memoria al cambiar de cuenta o conversación (`AG-12`). |
| 13 | Trabajos de fondo y reposo | Débil | Débil | Débil | Dos bucles infinitos de 30 s comprobados en Wolverine (`Arca` y `Helpdesk`, `AG-09`), sondeo en reposo propio de Wolverine (30 s) y Hangfire (1 min) por réplica (*trade-off ADR 0039 que el WIP local migra a RabbitMQ + `PassiveHangfireServer`*), y `PrivateFileCleanupService` `O(total_blobs)` cada hora (`AG-21`). |
| 14 | Integraciones externas | Aceptable | Aceptable | Aceptable | Muy sólidas en Google, SMTP, Blob, Meta y OpenAI; **débiles en `ExternalDatabases` (bypass DNS a loopback, `AG-03`) y `Mcp` (crash 500 con espacios en `Bearer` y 0 tests sobre `McpAddressPolicy`, `AG-05`, `AG-17`)**. |
| 15 | Autenticación y sesiones | Aceptable | Bien | Aceptable | OIDC PKCE en memoria, `FixedTimeEquals`, rotación estricta de refresh tokens y revocación inmediata; lastrado en UX por el congelamiento de `LoginCodePage` (`AG-01`) y `Backspace` roto en `OtpInput` (`AG-11`). |
| 16 | Autorización y permisos | Bien | Aceptable | Aceptable | `PermissionDelegationGuard` anti-escalamiento ejemplar. En `Varias copias`, revocar permisos o desactivar cuentas no corta streams SSE abiertos en otras réplicas hasta vencer el JWT (`AG-22`). En UI, `Sidebar` muestra enlaces de `"forms"` sin el módulo (`AG-11`) y `/roles` desalinea conteos de módulos apagados (`AG-23`). |
| 17 | Privacidad y datos sensibles | Aceptable | Aceptable | Bien | Cifrado en reposo de colas, manifiestos y secretos; sanitización en Hangfire y Wolverine. Brechas puntuales: `AiAssistantPage` filtra adjunto/micrófono al cambiar de chat (`AG-12`), `supportContext`/`liveNotices` no limpian al cerrar sesión (`AG-12`), `InspectServerCertificateHttpRequest` sin `ToString()`, `EmailDeliveryProcessor` loguea `Exception` cruda y cookie `helpdesk-playback` sobrevive logout (`AG-07`, `AG-29`). |
| 18 | Límites, cuotas y abuso | Bien | Aceptable | Débil | `EmailQuotaGuard` en BD y semáforo global HTTP protegen 1 instancia; en `Varias copias` los `RateLimiter` en memoria escalan `× N` y los 5 módulos omiten partición IPv6 `/64` (`AG-22`); en `Arca`, hits de caché consumen `ArcaRegistryQuota` (`AG-20`). |
| 19 | Observabilidad y diagnóstico | Aceptable | Aceptable | Bien | OpenTelemetry, health checks con caché de 5 s y `UserLogScope`. Faltan `OperationLog` en 12 servicios (`AG-17`, `AG-19`) y health checks de anillo criptográfico en `Arca`, `ExternalDatabases` y `Mcp` (`AG-28`). |
| 20 | Configuración y despliegue | Bien | Bien | Bien | `ValidateOnStart`, certificados obligatorios fuera de Dev/Testing, CSP estricta mismo origen. `McpSettings.MaxEnabledTools` quedó fijo en `appsettings` contra ADR 0042 (`AG-20`). |
| 21 | Escala horizontal y volumen | Bien | Débil | Débil | En `Varias copias`, `LiveNoticeHub` en memoria pierde eventos y revocaciones entre réplicas (`AG-22`) y locks globales por instalación (`ai-assistant-budget:installation`, `arca-connection:installation`, `forms:definitions`) serializan operaciones (`AG-21`). En `Gran escala`, frenan el tope de 200 SSE/copia, las 2 queries SQL por request autenticado y `PrivateFileCleanupService`. |
| 22 | Simplicidad y limpieza | Aceptable | Aceptable | Aceptable | Arquitectura limpia sin sobreingeniería en el núcleo, pero acumula endpoints/opciones/componentes muertos (`AG-30`, `AG-31`), `11.969` líneas en `design-lab/` (`AG-31`), 4 key-rings duplicados (`AG-28`) y componentes de 600–949 líneas (`AG-32`). |
| 23 | Tests y verificación | Aceptable | Aceptable | Aceptable | Gran inversión en tests reales y controles de arquitectura, debilitada por los puntos ciegos de `ArchitectureTests` y 0 `Application.UnitTests` en `Mcp`/`ExternalDatabases` (`AG-17`), lentitud de `500,6 s` en `ArchitectureTests` (`AG-26`) y falta de aislamiento de `QueryClient` en `renderRouteWithProviders` (`AG-27`). |
| 24 | Documentación y alineación | Aceptable | Aceptable | Aceptable | Documentación rica y útil, con desactualizaciones concretas en `quitar-whatsapp.md` (11 vs 13 tablas), `backend.md` (5 vs 7 módulos), `administracion.md` y `estandar-visual.md` (`AG-34`). |
| 25 | Dependencias y suministro | Bien | Bien | Bien | Paquetes centralizados en `Directory.Packages.props`, `TreatWarningsAsErrors`, `BannedSymbols.txt`, pins de seguridad explícitos y `0` dependencias npm muertas en producción (ver §9). |
| 26 | Internacionalización, tiempo y formato | Aceptable | Aceptable | Bien | `TimeProvider` universal, paridad `es`/`en` verificada; fallan namespaces lazy no declarados en `FolderFormsDialog`/`CatalogsPage` (`AG-24`), zonas Windows aceptadas en `PUT /api/me` + `RangeError` en `dateTime.ts` (`AG-16`), permisos en español para inglés en `RolesSystemQuerySource` (`AG-20`) y `Sidebar` sin `formatNumber` (`AG-11`). |
| 27 | Integridad de cálculos | Bien | Bien | Bien | Conteos exactos en servidor, contraste WCAG 2.1 exacto, front sin cálculos monetarios y truncamiento/corrupción localizado en el corte de bytes MP4 de `screenRecording.ts` (`AG-15`). |
| 28 | Resiliencia y degradación | Aceptable | Aceptable | Aceptable | El backend sobrevive caídas de Redis, SMTP y Blob Storage; el frontend se bloquea si falla `GET /api/settings/presentation` en 10 pantallas (`AG-10`) o si `localStorage` lanza `SecurityError` (`AG-16`). |
| 29 | Portabilidad y salida | Aceptable | Bien | Bien | Estándares abiertos (OIDC, PostgreSQL, Redis, SMTP), con dos defectos específicos de Windows: CRLF en `AddScheduledJobPolicies` (`AG-04`) y `UnauthorizedAccessException` al borrar `.pem` temporal en `ExternalDatabases` (`AG-20`). |
| 30 | Operación en producción | Bien | Aceptable | Aceptable | Migración controlada al arranque, apagado limpio de SSE y SMTP (N8), `/hangfire` protegido con `__Host-`. |

### Mediciones que faltan realizar antes de escalar a múltiples réplicas o gran volumen

1. **Cobertura instrumentada por módulo (`dotnet test --collect:"XPlat Code Coverage"` y `vitest --coverage`)** en la corrida diaria, específicamente sobre `Mcp`, `ExternalDatabases` y ramas `catch` de páginas de autenticación/configuración.
2. **Prueba de carga autenticada concurrente (k6 / Bombardier)** midiendo latencia p95/p99 y saturación del pool Npgsql bajo las **2 consultas SQL por request** (`OpenIddictTokens` + `PermissionReader`) con 200+ conexiones SSE abiertas.
3. **Benchmark de tiempo y lecturas I/O de `PrivateFileCleanupService`** con 100.000+ blobs simulados y de `SqlClientExternalDatabaseConnector` contra una base SQL Server con 20.000+ objetos en `sys.objects`.
4. **Medición de memoria en LOH (`System.Runtime` `loh-size` / `gc-heap-size`)** durante `FormDraftRetentionService` con 100 borradores de ~1 MiB y durante `FormIssuedCatalogItemRecorder` con catálogos de 10.000 ítems.

---

## 6. Fortalezas del código existente

1. **Disciplina transaccional y de estado incierto externo poco común (`UnitOfWork`, `SmtpEmailSender`, `ArcaVoucherProcessor`):** `IUnitOfWork.ExecuteInTransactionAsync` evita guardados parciales accidentales; las cookies de sesión, invalidaciones de caché y avisos SSE ocurren estrictamente después del commit; y los efectos irreversibles hacia terceros (correo tras `DATA`, CAE en ARCA, envíos a Meta/Jira) modelan explícitamente el estado `Uncertain` para no duplicar envíos ni facturas.
2. **Seguridad de identidad y anti-escalamiento de privilegios (`PermissionDelegationGuard`, `OpenIddict`, `authConfig.ts`):** ningún administrador no-`Admin` puede crear, editar, restaurar ni asignar cuentas o roles con permisos que él mismo no posee, bloqueando `AspNetRoles` con `FOR KEY SHARE` para evitar carreras con el borrado o edición del rol; y en el SPA los tokens jamás tocan `localStorage`.
3. **`RedisCache` con scripts Lua, single-flight y `CacheFactoryScope`:** resuelve simultáneamente estampidas de caché, condiciones de carrera entre invalidación y recarga (mediante token de lease verificado en Lua antes de publicar) y contaminación accidental con `CurrentUser` o `Culture` del pedido, degradando sin error a PostgreSQL si Redis cae.
4. **Top-layer nativo de notificaciones sobre modales y rotación `AB-264` (`dialog.tsx`, `sonner.tsx`, `notifications.ts`):** el uso de `popover="manual"` dentro de `DialogContent` para elevar el `Toaster` sobre el modal activo sin romper la trampa de foco de Radix ni perder avisos en reintentos repetidos está resuelto con gran limpieza técnica.
5. **Verificación cruzada real de contratos HTTP (`httpCohort.ts` + ejemplos exportados por `Api.IntegrationTests`):** cuando se aplica, impide que los mocks de MSW mientan sobre la forma, nombres de campos o códigos de error reales del backend sin acoplar los repositorios en tiempo de compilación.

---

## 7. Hallazgos ordenados por impacto

Cada hallazgo agrupa los síntomas que comparten una misma causa raíz e incluye los 14 atributos exigidos: identificador único, módulo y capa, categoría, gravedad, nivel de confianza, archivo y número de línea, evidencia concreta, escenario reproducible, impacto real, contraprueba realizada, solución mínima recomendada, esfuerzo estimado, riesgo de la modificación y prueba de aceptación.

---

### 7.1 Gravedad Crítica (`AG-01` a `AG-03`)

#### `AG-01` — Bloqueo permanente de `LoginCodePage` en «Verificando…» ante error de red, `5xx` o cancelación, y omisión de espera `429` al reenviar

- **Identificador único:** `AG-01`
- **Módulo y capa:** Frontend · `features/auth` (Presentación / Flujo de ingreso por código)
- **Categoría:** Defecto demostrado
- **Gravedad:** Crítica
- **Nivel de confianza:** Alta (100 % verificado línea por línea y contrastado contra `LoginCodePage.test.tsx`)
- **Archivo y número de línea:** `src/features/auth/pages/LoginCodePage.tsx:85-115, 134-140`
- **Evidencia concreta:**
  - En `handleVerify()` (`LoginCodePage.tsx:85`), la línea `86` fija `setIsVerifying(true);` sin bloque `try / finally`.
  - Dentro del `catch (error)` (`lines 100-114`), la línea `101` ejecuta `if (notifyOperationalError(error, t, "verify")) return;` **antes** del `setIsVerifying(false)` de la línea `113`.
  - Cuando ocurre un corte de red (`ApiError.network`), un `500`/`502`/`503` o un `AbortError` (`kind === "cancelled"`, donde `notifyOperationalError` devuelve `true` sin siquiera emitir toast), la función retorna dejando `isVerifying === true` permanentemente, con `OtpInput` y los botones deshabilitados.
  - Adicionalmente, en `handleResend()` (`lines 134-140`), un `429` (`Auth.LoginCode.ResendTooSoon`) cae en `notifyOperationalError` sin leer `retryAfterSeconds` ni actualizar el contador `secondsLeft`.
- **Escenario reproducible:**
  1. Solicitar un código de ingreso en `/login` para navegar a `/login/codigo`.
  2. Simular pérdida momentánea de conexión o respuesta `503` en `POST /account/login-code/verify` e ingresar los 6 dígitos.
  3. Aparece el toast de error de red, pero el botón queda clavado en «Verificando…» y las 6 casillas quedan deshabilitadas sin posibilidad de reintentar salvo recargar la pestaña (`F5`, perdiendo el estado `location.state` del destino y volviendo a `/login`).
- **Impacto real:** Deja al usuario completamente bloqueado fuera del sistema ante cualquier microcorte de red móvil o error transitorio `5xx` en el paso final de autenticación, obligándolo a reiniciar el flujo desde cero.
- **Contraprueba realizada:** Se revisó `notifyOperationalError` (`src/features/auth/errors.ts`) y los 23 casos de `src/features/auth/pages/LoginCodePage.test.tsx`: `isVerifying` sólo se limpia en éxito por navegación (`globalThis.location.assign(returnUrl)`) o en errores `400`/`403`/`409`/`429` de negocio; ningún test ejercita fallo de red ni `5xx` en `verifyLoginCode`.
- **Solución mínima recomendada:** Envolver `verifyLoginCode` en `try / catch` reseteando `setIsVerifying(false)` siempre que no se haya disparado `globalThis.location.assign(returnUrl)` (es decir, antes del `return` de `notifyOperationalError`), y en `handleResend` extraer `readRetryAfterSeconds(error)` ante `429` para actualizar el temporizador `secondsLeft`.
- **Esfuerzo estimado:** Bajo (1–2 h incluyendo tests).
- **Riesgo de la modificación:** Muy bajo (evitar únicamente re-habilitar el botón en la rama exitosa donde ya se invocó `location.assign`).
- **Prueba de aceptación:** Test en `LoginCodePage.test.tsx` donde `POST /account/login-code/verify` falla una vez con error de red (`HttpResponse.error()`) y una vez con `503`, comprobando que se emite el toast, `OtpInput` y «Verificar» vuelven a habilitarse conservando los dígitos, y un segundo clic con red restablecida completa el ingreso; más un caso `429` con `Retry-After: 45` en `handleResend`.

---

#### `AG-02` — `BusinessFormRecordRecorder.FilesFit` ignora `ShowWhen` (`CO1-A`) en preguntas `photo` y `document`

- **Identificador único:** `AG-02`
- **Módulo y capa:** Backend · `Modules/BusinessForms` (`Application/Services` y `Validation`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Crítica
- **Nivel de confianza:** Alta (verificado en validador de borrador, política de publicación y grabador de respuestas)
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/BusinessFormRecordRecorder.cs:119-129, 207` y `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormRecordAnswerPolicy.cs:160-166` (contrastado con `SaveFormDraftRequestValidator.cs:195` y `FormPublicationPolicy.cs:75`)
- **Evidencia concreta:**
  - Tanto `SaveFormDraftRequestValidator.cs:195` como `FormPublicationPolicy.cs:75` permiten explícitamente publicar preguntas `photo` y `document` con condición de visibilidad `ShowWhen` (por ejemplo, en formularios `AppOnly` o con carga web).
  - Sin embargo, `BusinessFormRecordRecorder.RecordCoreAsync` ejecuta `FilesFit(questions, files)` (`lines 119-129, 207`) **antes** de evaluar `answers` y `ShowWhen`:
    - Exige `count >= question.Files.MinFiles` para **toda** pregunta de archivo definida en la versión, aunque `ShowWhen` la oculte (`MinFiles >= 1` cuando `Required == true`).
    - Permite `count <= question.Files.MaxFiles` para preguntas ocultas por `ShowWhen`, aceptando y asociando archivos huérfanos a campos que no debían responderse.
- **Escenario reproducible:**
  1. Crear y publicar un formulario `AppOnly` con una pregunta `single_choice` `¿Hubo daño?` (`Sí` / `No`) y una pregunta `photo` **obligatoria** (`Required = true`, `MinFiles = 1`) con `ShowWhen: ¿Hubo daño? == Sí`.
  2. En `FormNewResponsePage`, elegir `No` (la interfaz oculta correctamente el campo de foto) y pulsar «Guardar».
  3. El servidor rechaza el 100 % de los envíos con `400 Forms.Record.InvalidResponse`.
- **Impacto real:** Inutiliza por completo las preguntas condicionales obligatorias de foto o documento en formularios publicados y permite inyectar adjuntos en campos condicionales ocultos.
- **Contraprueba realizada:** Se verificó si `FormPublicationPolicy` prohibía `ShowWhen` sobre `photo`/`document` (solo lo restringe en Flows de WhatsApp cuando Meta no soporta el componente, pero es 100 % válido y ofrecido por el constructor en formularios `AppOnly`/web) y si el frontend enviaba marcadores vacíos que esquivaran `MinFiles` (no puede: `MinFiles` exige archivos reales cargados en `StoredFiles`).
- **Solución mínima recomendada:** Evaluar la visibilidad efectiva de cada pregunta (`FormVisibilityEvaluator` / conjunto de `visibleFieldIds` calculado con las respuestas normalizadas) antes de validar `FilesFit`, exigiendo `count == 0` cuando la pregunta de archivo está oculta por `ShowWhen` y `MinFiles <= count <= MaxFiles` únicamente cuando está visible (alineando exactamente con `FormRecordSubmissionValidator`).
- **Esfuerzo estimado:** Bajo-Medio (2–4 h).
- **Riesgo de la modificación:** Bajo (restringido a preguntas `photo`/`document` con `ShowWhen != null`; las preguntas sin `ShowWhen` conservan idéntico comportamiento).
- **Prueba de aceptación:** Dos tests unitarios en `Application.UnitTests/Modules/BusinessForms` y uno de integración en `Api.IntegrationTests`: (1) envío sin foto con `ShowWhen == false` y `Required == true` devuelve `201 Created`; (2) envío sin foto con `ShowWhen == true` devuelve `400 Forms.Record.InvalidResponse`; (3) envío con foto adjunta cuando `ShowWhen == false` devuelve `400 Forms.Record.InvalidResponse`.

---

#### `AG-03` — Bypass por DNS del aislamiento de puertos de túnel (`14330–14399`) y de destinos locales/privados (SSRF SQL) más `NullReferenceException` en `ExternalDatabaseTargetPolicy`

- **Identificador único:** `AG-03`
- **Módulo y capa:** Backend · `Modules/ExternalDatabases` (`Application/Services` — Seguridad de red / SSRF)
- **Categoría:** Defecto demostrado
- **Gravedad:** Crítica
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Modules/ExternalDatabases/Services/ExternalDatabaseTargetPolicy.cs:29, 34, 44-57, 78-80, 89`
- **Evidencia concreta:**
  - `IsAllowed(host, port)` (`lines 29, 34`) aplica la restricción de puertos de túnel (`14330–14399`, ADR 0041) **únicamente** si el texto `host` antes de resolver DNS es literalmente `"127.0.0.1"`.
  - Luego `ResolveAsync` (`lines 44-57, 78-80`) resuelve el hostname por DNS y sólo rechaza `169.254.169.254` y la coincidencia exacta `(IP/host, puerto)` de la cadena de conexión de PostgreSQL y Redis:
    1. **No bloquea** direcciones resueltas en `127.0.0.0/8` ni `::1` (loopback), ni `0.0.0.0`/`::`, ni `169.254.0.0/16` / `fe80::/10` (link-local), ni `168.63.129.16` (Azure WireServer), ni rangos privados RFC 1918 / RFC 4193 cuando la conexión no es por el túnel local.
    2. Cualquier dominio público o interno que resuelva a `127.0.0.1` (p. ej. `localhost`, `sql.lvh.me` o un registro DNS controlado por un atacante/operador) **saltea el rango `14330–14399`** y permite que `SqlClient` abra conexiones TCP contra cualquier puerto local del contenedor/host (otro servicio interno, túneles de otros clientes fuera del rango asignado, agentes locales o puertos de administración).
    3. Incluso si `SqlClient` conecta usando el hostname original en vez de la IP verificada, queda expuesto a *DNS rebinding* entre `ResolveAsync` y `SqlConnection.OpenAsync`.
    4. En `line 89`, `source.Host!.Split(',')` desreferencia `source.Host` con `!` cuando una configuración de endpoint sin host válido devuelve `null`, lanzando `NullReferenceException` (**HTTP 500**).
- **Escenario reproducible:**
  1. Con permiso `externaldatabases.manage`, crear una conexión con `host: "localhost"` (o cualquier dominio `A -> 127.0.0.1`) y `port: 1433` (o `8080`, fuera de `14330–14399`).
  2. Ejecutar `POST /api/external-databases/{id}/test`: `IsAllowed("localhost", 1433)` da `true` porque `"localhost" != "127.0.0.1"`, `ResolveAsync` obtiene `127.0.0.1` y lo aprueba, intentando conectar al puerto local no autorizado.
- **Impacto real:** Ruptura directa de la frontera de seguridad de `ADR 0041` (*"el túnel local sólo puede alcanzarse en `127.0.0.1` dentro de la ventana `14330–14399`"*), permitiendo sondeo de puertos locales/link-local/WireServer desde el servidor de aplicaciones.
- **Contraprueba realizada:** Se revisó `SaveExternalDatabaseRequestValidator.cs` y `SqlClientExternalDatabaseConnector.cs`: el validador acepta cualquier hostname DNS válido (incluido `localhost` o dominios externos) y cualquier puerto `1..65535` salvo cuando el string es exactamente `"127.0.0.1"`, y `SqlClient` recibe el `DataSource` sin volver a validar la IP resuelta.
- **Solución mínima recomendada:** Evaluar la política **después** de resolver todas las direcciones IP del hostname: (1) bloquear siempre `0.0.0.0/8`, `169.254.0.0/16`, `168.63.129.16`, `fe80::/10`, multicast y direcciones mapeadas IPv4-en-IPv6 equivalentes (reutilizando una política unificada con `PublicDestinationHandler` / `McpAddressPolicy`); (2) para cualquier IP resuelta en `127.0.0.0/8` o `::1`, exigir que el host configurado sea explícitamente `"127.0.0.1"` **y** el puerto pertenezca a `TunnelPortMin..TunnelPortMax`; (3) pasar al conector `SqlClient` la IP literal ya validada (fijando `HostNameInCertificate` para TLS) a fin de eliminar DNS rebinding; y (4) proteger `string.IsNullOrWhiteSpace(source.Host)` antes de `Split(',')`.
- **Esfuerzo estimado:** Medio (4–6 h).
- **Riesgo de la modificación:** Medio (al pasar la IP resuelta a `SqlConnectionStringBuilder.DataSource`, debe pasarse el hostname original en `HostNameInCertificate` cuando no hay certificado autofirmado fijado, para no romper la validación CN/SAN de certificados públicos).
- **Prueba de aceptación:** Suite unitaria nueva en `Application.UnitTests/Modules/ExternalDatabases/ExternalDatabaseTargetPolicyTests.cs` probando: `"localhost"` y dominio `A -> 127.0.0.1` o `AAAA -> ::1` en puerto `1433` y `14330` rechazados; `"127.0.0.1"` aceptado sólo en `14330..14399`; `::ffff:127.0.0.1`, `169.254.10.20`, `168.63.129.16` y `fe80::1` rechazados; `source.Host == null` sin NRE.

---

### 7.2 Gravedad Alta (`AG-04` a `AG-17`)

#### `AG-04` — Falla reproducible de `MigrationSqlPortabilityTests` en Windows (`core.autocrlf=true`) por literal SQL multilínea `"""..."""` sin `eol=lf` en `.gitattributes`

- **Identificador único:** `AG-04`
- **Módulo y capa:** Backend · `Núcleo` (`Infrastructure/Persistence/Migrations` + `.gitattributes` + `ArchitectureTests`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta (demostrado empíricamente al ejecutar `ArchitectureTests` sobre la copia aislada de `HEAD`)
- **Archivo y número de línea:** `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261214150721_AddScheduledJobPolicies.cs:20-25`, `.gitattributes:1-3` y `tests/ArquitecturaBase.ArchitectureTests/MigrationSqlPortabilityTests.cs:41-52, 87`
- **Evidencia concreta:**
  - En C#, un literal crudo multilínea (`""" ... """`, líneas `20-25` de `AddScheduledJobPolicies.cs`) incorpora en tiempo de compilación los saltos de línea físicos del archivo fuente en disco.
  - `.gitattributes` declara `* text=auto` y sólo fija `eol=lf` para `*.sh` y `harnesses/git-hooks/*`. En Windows con `core.autocrlf=true`, cualquier `git checkout` / `git clone` limpio extrae `20261214150721_AddScheduledJobPolicies.cs` con `CRLF`, compilando `\r\n` dentro de `SqlOperation.Sql`.
  - Al correr `ArchitectureTests`, `MigrationSqlPortabilityTests.Migration_operations_have_portable_sql_values` **falla** con `Collection: ["AddScheduledJobPolicies:SqlOperation:Sql"]`. Esto explica además por qué en el árbol de trabajo original del desarrollador ese archivo figuraba como `w/mixed` (alguien convirtió localmente esas líneas a `LF` sin actualizar `.gitattributes`, por lo que al commitearse en Git volvió a quedar expuesto para cualquier otro clon Windows).
- **Escenario reproducible:** Clonar `ArquitecturaBase` en Windows con `git config core.autocrlf true`, compilar y ejecutar `dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj -- --filter-class "ArquitecturaBase.ArchitectureTests.MigrationSqlPortabilityTests"`.
- **Impacto real:** Rompe la suite obligatoria `ArchitectureTests` en cualquier máquina Windows limpia o worktree nuevo y genera deriva de finales de línea (`w/mixed`, 12 archivos detectados en el WIP actual).
- **Contraprueba realizada:** Se inspeccionaron las otras 181 migraciones: las anteriores que tienen SQL de una línea o concatenaciones explícitas con `\n` pasan el test; sólo `AddScheduledJobPolicies` depende del EOL físico del archivo `.cs`.
- **Solución mínima recomendada:** (1) En `20261214150721_AddScheduledJobPolicies.cs:20-25`, escribir la sentencia `UPDATE` en una línea o normalizar `.ReplaceLineEndings("\n")` (sin cambiar la semántica SQL); y (2) agregar `*.cs text eol=lf` (o como mínimo `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/*.cs text eol=lf`) en `.gitattributes` y normalizar los 12 archivos `w/mixed` del WIP antes de commitearlos.
- **Esfuerzo estimado:** Bajo (30 min).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** `MigrationSqlPortabilityTests` pasa los 4 métodos en verde tras un `git checkout` limpio con `core.autocrlf=true` en Windows y `git ls-files --eol` reporta `0` archivos `w/mixed`.

---

#### `AG-05` — `Mcp`: secreto `Bearer` con espacios provoca `FormatException` (**HTTP 500**) en descubrimiento y turnos de IA, y conexiones pausadas bloquean el cupo `MaxEnabledTools`

- **Identificador único:** `AG-05`
- **Módulo y capa:** Backend · `Modules/Mcp` (`Application/Validation`, `Services`, `Persistence` e `Infrastructure/Protocol`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Modules/Mcp/Validation/McpRequestValidators.cs:39`, `src/ArquitecturaBase.Application/Modules/Mcp/Services/McpConnectionService.cs:169, 215-218`, `src/ArquitecturaBase.Infrastructure/Modules/Mcp/Protocol/StreamableHttpMcpClient.cs:235, 246`, `src/ArquitecturaBase.Infrastructure/Modules/Mcp/Persistence/Repositories/McpRepository.cs:25-26` y `Persistence/Readers/McpReader.cs:69-70` (vs `line 97`)
- **Evidencia concreta:**
  1. **Crash HTTP 500 por espacio en `Bearer`:** a diferencia de `UpdateAiConnectionRequestValidator.cs:28` (que exige ASCII imprimible sin espacios: `c is >= '!' and <= '~'`), `SaveMcpConnectionRequestValidator` (`line 39`) acepta `>= ' '` (`0x20`, espacio), y `McpConnectionService.SaveCoreAsync` (`line 169`) cifra el secreto sin `.Trim()`. Cuando se invoca `POST /api/mcp/connections/{id}/discover` o un turno del asistente llama a la herramienta, `StreamableHttpMcpClient.SendAsync` (`line 235`, **fuera** del bloque `try` de la línea `246`) ejecuta `new AuthenticationHeaderValue("Bearer", secret)`, que lanza `FormatException` no capturada → **HTTP 500 `General.Unexpected`** (por ejemplo, al pegar `"Bearer sk-123"` o un token con espacio final).
  2. **Bloqueo del cupo `MaxEnabledTools`:** `McpReader.ListEnabledToolsAsync` (`line 97`) filtra `connection.IsEnabled && tool.State == Enabled` (retirando las herramientas del asistente al pausar la conexión), pero `McpRepository.CountEnabledToolsAsync` (`lines 25-26`) y `McpReader.CountEnabledToolsAsync` (`lines 69-70`) cuentan `tool.State == Enabled` **sin filtrar `connection.IsEnabled`**. Pausar una conexión con 4 herramientas habilitadas deja 0 herramientas activas en Inicio, pero impide habilitar cualquier herramienta en otra conexión con `409 Mcp.Tool.LimitReached`.
- **Escenario reproducible:**
  - *Caso A:* `POST /api/mcp/connections` con `authKind: "Bearer"` y `secret: "token-con-espacio "` → `201 Created`; enseguida `POST /api/mcp/connections/{id}/discover` → **HTTP 500**.
  - *Caso B:* Con `MaxEnabledTools = 4`, habilitar 4 tools en Conexión A, editar Conexión A a `isEnabled: false`, e intentar habilitar 1 tool en Conexión B → **`409 Mcp.Tool.LimitReached`**.
- **Impacto real:** Error 500 ante un error habitual de copiado/pegado de credenciales (incluyendo prefijo `"Bearer ..."`) e imposibilidad de rotar entre conexiones MCP pausadas y activas.
- **Contraprueba realizada:** Se verificó en `McpConnectionDialog.tsx` que el `<Input type="password">` del frontend no hace `.trim()` del secreto antes del `POST`, y que en IA/Google Places el mismo bug **no** ocurre porque sus validadores exigen `>= '!'` (ver falso positivo descartado §9.6).
- **Solución mínima recomendada:** (1) Hacer `.Trim()` del secreto (o prohibir espacios internos/prefijo `"Bearer "` en `SaveMcpConnectionRequestValidator` exigiendo `c is >= '!' and <= '~'` para `AuthKind == Bearer`, más salvaguarda `AuthenticationHeaderValue.TryParse` dentro del `try` de `StreamableHttpMcpClient`); y (2) filtrar `connection.IsEnabled` en `CountEnabledToolsAsync` y validar bajo `LockCatalogAsync` al reactivar una conexión (`IsEnabled: false -> true`) que la suma resultante no exceda `MaxEnabledTools` (`409 Mcp.Tool.LimitReached`).
- **Esfuerzo estimado:** Bajo-Medio (3–4 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests en `Application.UnitTests/Modules/Mcp` y `Api.IntegrationTests/Modules/Mcp`: secreto con espacios rechazado con `400 Validation.Failed` (nunca `500`), conexión pausada libera cupo para otra conexión activa, y reactivar una conexión pausada cuando el cupo ya fue ocupado por otra devuelve `409 Mcp.Tool.LimitReached`.

---

#### `AG-06` — `FormPublicationStatusService.GetAsync` descifra `ProtectedManifest` sin `try/catch`, devolviendo HTTP 500 sobre operaciones `Uncertain` (`ManifestUnreadable`) y violando F27

- **Identificador único:** `AG-06`
- **Módulo y capa:** Backend · `Modules/BusinessForms` (`Application/Services` — Publicación durable F3 / F27)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormPublicationStatusService.cs:22` (y lecturas relacionadas en `FormPreviewService.cs:26` y `FormPublicationAcceptanceService.cs:37`, contrastadas con `FormPublicationDispatchService.cs:61-73`)
- **Evidencia concreta:**
  - `FormPublicationDispatchService.cs:61-73` contempla explícitamente que `protector.ReadManifest(operation.ProtectedManifest)` falle (`CryptographicException` tras pérdida/rotación de claves DataProtection o `JsonException` por corrupción), marcando la operación como `Uncertain` con `Stage = "ManifestUnreadable"` para que el operador vea la advertencia en pantalla y pueda descartarla (regla F3).
  - Sin embargo, cuando el frontend consulta el estado de esa operación mediante `GET /api/forms/definitions/{id}/publications/{requestId}`, `FormPublicationStatusService.GetAsync` (`line 22`) llama incondicionalmente a `protector.ReadManifest(stored.ProtectedManifest)` **sin `try/catch`**, sólo para leer la lista de idiomas `Cultures`!
  - Además, descifrar el manifiesto completo (hasta cientos de KB) en cada consulta de estado durante `Accepted`/`Publishing`/`Published` contradice la regla F27 (que ya guarda `PublishedCultures` en texto claro en la tabla).
- **Escenario reproducible:**
  1. Tener una `FormPublicationOperation` cuyo `ProtectedManifest` no pueda descifrarse; el worker la pasa limpiamente a `Uncertain` (`ManifestUnreadable`).
  2. Abrir el formulario en el constructor o consultar `GET /api/forms/definitions/{id}/publications/{requestId}`: el endpoint explota con **HTTP 500** (`CryptographicException`), impidiendo que la UI cargue el estado `Uncertain` y ofrezca el botón de descarte/recuperación.
- **Impacto real:** Rompe exactamente el mecanismo de recuperación manual diseñado para `ManifestUnreadable`, dejando al formulario bloqueado con una operación `Uncertain` que la pantalla no puede inspeccionar.
- **Contraprueba realizada:** Se verificó el esquema de `FormPublicationOperation`: posee `PublishedCultures`, y `FormPublicationDiscardService` no llama `ReadManifest`, pero la UI necesita primero leer el estado de la publicación para habilitar la recuperación.
- **Solución mínima recomendada:** Persistir las culturas solicitadas en claro al aceptar la operación (o reutilizar `PublishedCultures` + fallback con `try/catch` en `ReadManifest` devolviendo `[]` cuando el manifiesto sea ilegible), y envolver `ReadManifest` en `FormPreviewService` / `FormPublicationAcceptanceService` para devolver error controlado en lugar de 500.
- **Esfuerzo estimado:** Bajo (2–3 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** Test de integración/unitario donde una operación marcada `Uncertain` con bytes inválidos en `ProtectedManifest` responde `200 OK` en `GET .../publications/{requestId}` con estado `Uncertain` y puede descartarse limpiamente.

---

#### `AG-07` — `Email.Create` y validadores de Usuarios/Perfil/Roles aceptan `\u0000` (NUL), caracteres de control y `[null]`, provocando HTTP 500 (`22021`) y fugas en logs de `EmailDeliveryProcessor`

- **Identificador único:** `AG-07`
- **Módulo y capa:** Backend · `Núcleo` (`Domain/ValueObjects/Email`, `Application/Validation/{Auth,Users,Roles}` e `Infrastructure/Emails`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Domain/ValueObjects/Email.cs:19-48`, `src/ArquitecturaBase.Application/Validation/Users/{CreateUserRequestValidator.cs:15, UpdateUserRequestValidator.cs:13-16, UpdateProfileRequestValidator.cs:13}`, `Validation/Roles/{CreateRoleRequestValidator.cs:12-17, UpdateRoleRequestValidator.cs:12-17}` y `src/ArquitecturaBase.Infrastructure/Emails/EmailDeliveryProcessor.cs:108, 192, 217-221`
- **Evidencia concreta:**
  1. `Email.HasValidFormat` (`Email.cs:38-48`) sólo comprueba `!value.Any(char.IsWhiteSpace)`. En .NET, `char.IsWhiteSpace('\0')` y `char.IsWhiteSpace('\u0007')` devuelven `false`. Un `POST /account/login-code` anónimo con `{"email":"ana\u0000@example.com"}` pasa `RequestLoginCodeRequestValidator`, abre transacción y al ejecutar `pg_advisory_xact_lock` / `SELECT` en PostgreSQL UTF-8 lanza `PostgresException 22021: invalid byte sequence for encoding "UTF8": 0x00` → **HTTP 500**.
  2. Con correos que pasan `Email.Create` pero violan RFC 5322 (`"ana\u0007@example.com"`, `"ana<>@example.com"`, `"ana..b@example.com"`), `POST /account/login-code` responde `202 Accepted` y encola la entrega; luego `MimeMessageFactory.Create` lanza `MimeKit.ParseException`, que `EmailDeliveryProcessor.cs:108` pasa íntegra a `[LoggerMessage]` (`LogUnexpectedFailure`), **volcando el correo en los logs de `Error`** y reintentando con backoff hasta expirar.
  3. `DisplayName`, `Role.Name` y `Role.Description` en `CreateUser`/`UpdateUser`/`UpdateProfile`/`CreateRole`/`UpdateRole` tampoco validan `StorableText.IsStorable` ni rechazan caracteres de control (`\0` provoca `500` en PostgreSQL; `\r`/`\n`/`\t` en `DisplayName` rompen parámetros de plantillas de WhatsApp). Y `Roles` en `CreateUser`/`UpdateUser` no valida `RuleForEach` contra `null`, permitiendo `"roles": [null]` hasta adentro de la transacción.
- **Escenario reproducible:** Enviar `POST /account/login-code` con `{"email":"test\u0000@dominio.com"}` o `PUT /api/me` con `{"displayName":"Ana\u0000","culture":"es","timeZoneId":"UTC","expectedRevision":1}` → **HTTP 500 `General.Unexpected`**.
- **Impacto real:** Cualquier cliente HTTP puede provocar errores `500` (y alertas de monitoreo / ruido de logs con PII) en endpoints públicos y autenticados mediante payloads JSON triviales.
- **Contraprueba realizada:** Se verificó si ASP.NET Core `System.Text.Json` o `EmptyJsonBodyContentTypeFilter` rechazan `\u0000` al deserializar `string`: `System.Text.Json` decodifica `\u0000` válidamente a un `char` NUL en memoria; PostgreSQL lo rechaza siempre en columnas y parámetros `text`/`varchar`.
- **Solución mínima recomendada:** (1) En `Email.HasValidFormat`, exigir `StorableText.IsSingleLine(value)` (sin controles ni surrogates sueltos) y formato compatible con `MailboxAddress.TryParse` / átomos RFC 5322 básicos (sin `..`, `<>`, comillas sin cerrar); (2) agregar una regla compartida `ValidationRules.SingleLineText()` / `StorableText` en `DisplayName`, `Role.Name` y `Role.Description`, más `RuleForEach(x => x.Roles).NotEmpty()`; y (3) en `EmailDeliveryProcessor`, registrar sólo `exception.GetType().Name` (igual que `HangfireJobRunner` y `SanitizedMessageFailures`) sin pasar la instancia cruda de `Exception`.
- **Esfuerzo estimado:** Bajo-Medio (3–4 h).
- **Riesgo de la modificación:** Bajo (ningún correo ni nombre legítimo contiene bytes NUL, controles ASCII `< 0x20` ni surrogates huérfanos).
- **Prueba de aceptación:** Tests unitarios en `EmailTests`, `CreateUserRequestValidatorTests`, `UpdateProfileRequestValidatorTests` y `CreateRoleRequestValidatorTests` con `\u0000`, `\r\n`, surrogates sueltos, `"a<>@b.com"` y `"roles": [null]` devolviendo `400 Validation.Failed`, más test de `EmailDeliveryProcessor` verificando que una excepción del sender no vuelca el destinatario al logger.

---

#### `AG-08` — Tres carreras de concurrencia en escrituras críticas: TOCTOU sin relectura en `ProfileEmailLinker`, `DbUpdateConcurrencyException` (HTTP 500) en webhook de WhatsApp y `23505` (HTTP 500) en `RoleService`

- **Identificador único:** `AG-08`
- **Módulo y capa:** Backend · `Núcleo` (`ProfileEmailLinker`, `RoleService`) y `Modules/WhatsApp` (`WhatsAppWebhookPersistence` / `WhatsAppContactLinker`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `src/ArquitecturaBase.Application/Services/Users/ProfileService.cs:200-217` y `ProfileEmailLinker.cs:51-119` (contraste con `PhoneNumberLinker.cs:141-160`).
  2. `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Configurations/WhatsAppContactConfiguration.cs:25-26`, `Application/Modules/WhatsApp/Services/Inbound/WhatsAppWebhookPersistence.cs:67-70`, `Services/Contacts/WhatsAppContactLinker.cs:63-64` y `Services/Inbound/WhatsAppWebhookService.cs:34`.
  3. `src/ArquitecturaBase.Application/Services/Roles/RoleService.cs:166-174, 234-248`.
- **Evidencia concreta:**
  1. **`ProfileEmailLinker` (TOCTOU):** `ConfirmEmailCoreAsync` lee `user` sin lock (`ProfileService.cs:203`); `ProfileEmailLinker.LinkAsync` evalúa `InitialAdmin`, `!user.EmailConfirmed` y si hace falta `phoneCode` (`N11`) sobre ese snapshot viejo (`lines 51-75`), consume los códigos (`lines 99-103`), recién en `line 108` llama `await userRepository.LockAsync(user.Id)` y **jamás relee `user`** antes de `SetEmailAsync` (`line 118`). Si mientras esperaba el lock un administrador verificó/cambió el correo, se verificó un teléfono en paralelo o se eliminó la cuenta, sobrescribe un correo confirmado, saltea el segundo factor `N11` o explota con `InvalidOperationException` (**HTTP 500**).
  2. **Webhook WhatsApp vs `WhatsAppContactLinker` (HTTP 500 a Meta):** `WhatsAppContactConfiguration.cs:25-26` configura `LinkRevision` con `.IsConcurrencyToken()`. El webhook entrante toma el advisory lock `whatsapp-contact:wa:<waId>` y carga `WhatsAppContact` con `SELECT` común (`WhatsAppWebhookPersistence.cs:67-70`), mientras la vinculación administrativa (`WhatsAppContactLinker.cs:63-64`) toma `FOR NO KEY UPDATE` **sin** el advisory lock e incrementa `LinkRevision`. Cuando coinciden un mensaje entrante de ese contacto y su vinculación/desvinculación a un usuario, `SaveChangesAsync` del webhook lanza `DbUpdateConcurrencyException` (no `UniqueConstraintViolationException`), escapando de `WhatsAppWebhookService.cs:34` como **HTTP 500** hacia Meta (que reintenta el lote entero del webhook).
  3. **`RoleService` (HTTP 500 en colisión de nombre):** dos `POST /api/roles` o `PUT /api/roles/{id}` concurrentes con el mismo nombre pasan `ExistsByNameAsync` sin lock sobre el nombre y la segunda transacción lanza `UniqueConstraintViolationException` (`23505` en `RoleNameIndex`) sin capturar, devolviendo **HTTP 500** en vez de `409 Roles.Role.AlreadyExists`.
- **Escenario reproducible:**
  - *Caso 1:* Dos peticiones concurrentes a `PUT /api/me/email` o una concurrente con `DELETE /api/users/{id}`.
  - *Caso 2:* Ejecutar en paralelo `POST /webhooks/whatsapp` (mensaje de `+54911...`) y `PUT /api/users/{id}` vinculando ese mismo teléfono al usuario.
  - *Caso 3:* Dos `POST /api/roles` simultáneos con `{"name":"Supervisor","permissions":[]}`.
- **Impacto real:** Violación de la regla de seguridad N11 en perfil, respuestas HTTP 500 a Meta Cloud API y errores 500 no controlados en administración de roles.
- **Contraprueba realizada:** Se comprobó en `PhoneNumberLinker.cs:141-160` que el flujo hermano de teléfono **sí** relee `FindByIdAsync` tras tomar `LockAsync` y revalida todas las invariantes; y en `UnitOfWork.cs:90-93` que `DbUpdateConcurrencyException` no se envuelve en `UniqueConstraintViolationException`.
- **Solución mínima recomendada:**
  1. En `ProfileEmailLinker.LinkAsync`, tras `userRepository.LockAsync(user.Id)` (`line 108`), releer `current = await users.FindByIdAsync(user.Id, ct)` y revalidar `current is not null` (`404`), `InitialAdmin`, `EmailConfirmed` y `VerifiedPhoneOf(current)` antes de `SetEmailAsync`.
  2. En `WhatsAppContactLinker`, adquirir el mismo advisory lock `whatsapp-contact:wa:<waId>` en orden canónico antes de mutar `WhatsAppContact` (o leer con `FOR NO KEY UPDATE` en `WhatsAppWebhookPersistence` / reintentar ante `DbUpdateConcurrencyException` igual que ante `UniqueConstraintViolationException`).
  3. En `RoleService.CreateAsync` y `UpdateAsync`, capturar `UniqueConstraintViolationException` fuera de `ExecuteInTransactionAsync` devolviendo `RoleErrors.AlreadyExists` (`409`).
- **Esfuerzo estimado:** Medio (4–6 h).
- **Riesgo de la modificación:** Bajo (respeta estrictamente el orden global de locks existente en `AdvisoryLockKeys`).
- **Prueba de aceptación:** Tres tests de concurrencia en `Api.IntegrationTests` (con barrera `TaskCompletionSource` o dos requests paralelos) verificando: `409`/`404` limpio sin `500` ni sobrescritura en `PUT /api/me/email`, `200 OK` en webhook concurrente con vinculación de contacto, y `201` + `409 Roles.Role.AlreadyExists` en alta paralela de roles con igual nombre.

---

#### `AG-09` — Bucles infinitos de despertar cada 30 s en Wolverine (`Arca` y `Helpdesk`) que rompen la regla de trabajo en reposo

- **Identificador único:** `AG-09`
- **Módulo y capa:** Backend · `Modules/Arca` y `Modules/Helpdesk` (`Application/Services` e `Infrastructure/Persistence/Readers`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `Arca`: `src/ArquitecturaBase.Application/Modules/Arca/Services/Invoicing/ArcaVoucherStore.cs:43-47`, `Infrastructure/Modules/Arca/Invoicing/ArcaVoucherProcessor.cs:56, 82, 102-103`, `Persistence/Readers/Invoicing/ArcaVoucherReader.cs:40-46, 74-78` y `Services/Invoicing/ArcaVoucherRoundService.cs:29-39`.
  2. `Helpdesk`: `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Readers/HelpdeskRequestReader.cs:140-156` y `Application/Modules/Helpdesk/Services/HelpdeskDispatchRoundService.cs:27-36`.
- **Evidencia concreta:**
  1. **`Arca`:** Cuando un comprobante ya está `Authorized` (tiene CAE) pero aún no tiene PDF y una réplica con código anterior (`N-1` en rolling deploy H2) intenta procesarlo, `ArcaVoucherStore.FindPdfAsync` detecta una versión futura de `PayloadJson` y devuelve `null` **sin llamar a `PostponePdfAsync`** (a diferencia de la fase de emisión CAE, que sí pospone). Como `NextAttemptAtUtc` queda `<= nowUtc`, `FindNextDueAtAsync` devuelve una fecha vencida y `ArcaVoucherRoundService` reprograma `FallbackRetryDelay` (**30 s**) indefinidamente (2.880 rondas/día). El mismo bucle ocurre si `ProcessAsync` o `ProcessPdfAsync` caen en su `catch` general (`lines 56, 82`) sin adelantar `NextAttemptAtUtc`.
  2. **`Helpdesk`:** `HelpdeskRequestReader.FindNextDueAtAsync` (`lines 140-156`) excluye `ClassificationState == Requested` de `dueRequest` y calcula `dueClassification = ClassificationRequestedAtUtc + 1 min` **ignorando `NextAttemptAtUtc`**. Si al vencer el minuto falla `MarkUnclassifiedAsync` o el despacho posterior y `RecordFailure`/`RecordUncertain` mueve `NextAttemptAtUtc` a `+5m..+1h` manteniendo `ClassificationState == Requested`, `ListDueIdsAsync` devuelve vacío pero `FindNextDueAtAsync` devuelve `T0 + 1m <= nowUtc`, despertando Wolverine cada **30 s** durante toda la ventana de backoff.
- **Escenario reproducible:**
  - *Arca:* Insertar un `ArcaVoucher` en `Authorized` sin PDF con `PayloadVersion = 99` y `NextAttemptAtUtc = now`; observar cómo `ArcaVoucherRoundService.RunAsync` devuelve continuamente `Delay(30s)` sin modificar la fila.
  - *Helpdesk:* Pedido con `ClassificationState == Requested`, `ClassificationRequestedAtUtc = now - 2m` y `NextAttemptAtUtc = now + 30m`; `HelpdeskDispatchRoundService` no reclama filas pero reprograma despertar a 30 s en bucle.
- **Impacto real:** Rompe la regla innegociable de trabajo en reposo (`AGENTS.md`), generando miles de transacciones y lecturas SQL por día e impidiendo que la base de datos quede inactiva. *(Nota: este defecto de cálculo de `NextDueAt` persiste incluso bajo RabbitMQ/Hangfire si no se corrige el `NextAttemptAtUtc` de la fila).*
- **Contraprueba realizada:** Se revisó `ArcaVoucherQueueTests.cs:629-646`: existe test de versión futura para emisión CAE, pero **no** para la fase de generación de PDF (`FindPdfAsync`).
- **Solución mínima recomendada:** (1) En `ArcaVoucherStore.FindPdfAsync`, llamar a `PostponePdfAsync` con la espera de versión desconocida cuando `PayloadJson` tenga versión superior, y asegurar en los `catch` de `ArcaVoucherProcessor` un backoff mínimo sobre `NextAttemptAtUtc`; (2) en `HelpdeskRequestReader.FindNextDueAtAsync`, calcular para filas `Requested` el máximo entre `ClassificationRequestedAtUtc + classificationWait` y `NextAttemptAtUtc`.
- **Esfuerzo estimado:** Bajo (2–3 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** Tests unitarios/integración en `ArcaVoucherQueueTests` y `HelpdeskDispatchTests` comprobando que en ambos escenarios `NextDueAt` queda en el futuro (`>= now + backoff`) y no devuelve `FallbackRetryDelay` de 30 s.

---

#### `AG-10` — Deadlock permanente de paginación en 10 pantallas del frontend cuando falla `GET /api/settings/presentation` y propagación de `NaN`/`0` desde la URL

- **Identificador único:** `AG-10`
- **Módulo y capa:** Frontend · `shared/hooks/usePagination.ts` + 10 pantallas de `roles`, `business-forms` y `helpdesk`
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/shared/hooks/usePagination.ts:14-16` y llamadas con `true` fijo en: `src/features/roles/pages/RolesPage.tsx:42`, `src/features/business-forms/pages/{FormsPage.tsx:53, FormOverviewPage.tsx:35, CatalogsPage.tsx:45, CatalogEditorPage.tsx:181, MissingFormsPage.tsx:42, PersonDataPage.tsx:58, ReceivedDocumentsPage.tsx:78}`, `src/features/business-forms/hooks/useResponseRouteQuery.ts:40` y `src/features/helpdesk/pages/HelpdeskPage.tsx:126` (contraste positivo en `src/features/users/pages/UsersPage.tsx:55-59`)
- **Evidencia concreta:**
  - `usePagination(defaultPageSize, waitingForDefault)` (`usePagination.ts:16`) define `const ready = rawSize !== null || !waitingForDefault;`.
  - Mientras `UsersPage.tsx:55-59` pasa correctamente `presentation.isPending` (que pasa a `false` tanto en éxito como en error, cayendo al fallback `defaultPageSize = 20`), **las otras 10 pantallas pasan `presentation.data === undefined` o `true` literal cuando no llegó `data`**.
  - Si `GET /api/settings/presentation` falla al entrar (corte transitorio o `503`) y la URL no trae `?pageSize=`, `ready` queda en `false` **para siempre**: la query principal del listado tiene `enabled: pagination.ready` (`false`), por lo que jamás se ejecuta ni muestra estado de error con «Reintentar» en la pantalla.
  - Además, `lines 14-15` hacen `Number(params.get("page") ?? 1)` y `Number(rawSize)` sin validar enteros positivos: `?page=abc` o `?page=0` propaga `NaN` o `0` a la API (`400` permanente).
- **Escenario reproducible:** Navegar a `/roles`, `/formularios` o `/soporte` sin `?pageSize=` en la URL cuando `GET /api/settings/presentation` responde `503`: la tabla queda perpetuamente bloqueada/en esqueleto sin forma de cargar con el tamaño por defecto (`20`).
- **Impacto real:** Deja 10 pantallas principales de la aplicación inutilizables ante una falla del endpoint auxiliar de presentación, contradiciendo el diseño resiliente ya implementado en `UsersPage`.
- **Contraprueba realizada:** Se comprobó `useSystemPresentation()`: cuando la query agota sus reintentos, `isPending` pasa a `false` y `isError` a `true`, pero `data` permanece `undefined`, por lo que `presentation.data === undefined` sigue valiendo `true` indefinidamente.
- **Solución mínima recomendada:** Encapsular `useSystemPresentation()` dentro de un hook o sobrecarga por defecto en `usePagination` usando `presentation.isPending` (nunca `data === undefined`) con fallback a `20` cuando `isError === true`, y sanitizar `page` (`>= 1` entero) y `pageSize` (`{10, 20, 50, 100}` o fallback al default) en `usePagination.ts`.
- **Esfuerzo estimado:** Bajo (2 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** Test unitario de `usePagination` con `?page=abc&pageSize=-5` y test de `RolesPage` / `HelpdeskPage` donde `GET /api/settings/presentation` devuelve `500`, comprobando que la tabla carga igualmente su primera página con `pageSize=20`.

---

#### `AG-11` — Tres defectos de UX/accesibilidad y frontera modular en piezas centrales del frontend (`OtpInput` y `Sidebar`)

- **Identificador único:** `AG-11`
- **Módulo y capa:** Frontend · `shared/ui/OtpInput.tsx` y `layouts/components/Sidebar.tsx`
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `src/shared/ui/OtpInput.tsx:43-60, 88`
  2. `src/layouts/components/Sidebar.tsx:558-566, 614-631`
  3. `src/layouts/components/Sidebar.tsx:599, 730, 811, 913-948`
- **Evidencia concreta:**
  1. **`OtpInput` bloquea `Backspace` y sobrescritura en casillas con dígito:** `handleKeyDown` (`line 55`) sólo borra si `!digits[index]?.trim()`. Si la casilla enfocada **tiene** un dígito (como ocurre siempre en la 6.ª casilla tras escribir los 6 dígitos, porque `focusBox(6)` hace clamp a `5`), el navegador vacía el input disparando `handleChange` con `""`, `handleChange` (`lines 43-47`) hace `if (!digit) return;` sin actualizar `value`, React restaura el dígito viejo y `maxLength={1}` (`line 88`) impide tipear otro dígito encima.
  2. **Drawer móvil de `Sidebar` en el orden de `Tab` estando cerrado:** en `< 768px` con `mobileOpen === false`, el `<aside>` (`lines 620-631`) sólo aplica `-translate-x-full` sin `inert` ni `invisible`, dejando ~10–25 enlaces invisibles antes de `<Topbar>` y `<main>` en la navegación por teclado; al abrirse tampoco aplica `inert` al fondo ni devuelve el foco al botón `☰`.
  3. **`Sidebar` ignora `installedFeatures` en `formsCounted` y omite `formatNumber`:** `Sidebar.tsx:599` calcula `formsCounted = has([...])` sin verificar `installedFeatures?.includes("forms") === true` (a diferencia de `allows` en `line 580` y `FormOverviewShell.tsx:16`). En una instalación sin `"forms"` donde el rol `Admin` conserva permisos `formtemplates.*`, el menú muestra «Gestión de formularios» → «Formularios» y «Documentos recibidos», cuyos enlaces navegan directo a `NotFoundPage` (404). Además, `FormsOverviewLink` (`line 931`) concatena `" (" + count + ")"` sin `formatNumber(count, i18n.language)` (violando `AGENTS.md`, a diferencia de `line 946`).
- **Escenario reproducible:**
  - *`OtpInput`:* Escribir `123456` en `/login/codigo` y pulsar `Backspace` o `7` para corregir el último dígito: el `6` no cambia ni se borra.
  - *`Sidebar` móvil:* En `390×844` con menú cerrado, pulsar `Tab`: el foco recorre todo el menú oculto fuera de pantalla.
  - *`Sidebar` sin `"forms"`:* `installedFeatures: ["whatsapp"]` + usuario `Admin` → clic en «Formularios» del menú → página 404.
- **Impacto real:** Fricción severa de teclado en todos los códigos OTP del sistema, accesibilidad móvil rota en todas las pantallas privadas y navegación rota a 404 cuando el módulo opcional de Formularios está apagado.
- **Contraprueba realizada:** Se verificó `OtpInput.test.tsx:29-39`: el test existente escribe sólo 2 dígitos (`"48"`) dejando el foco en la 3.ª casilla **vacía**, por eso nunca detectó el fallo sobre casilla ocupada.
- **Solución mínima recomendada:** (1) En `OtpInput.tsx`, manejar `Backspace`/`Delete` también cuando `digits[index]?.trim()` no es vacío (limpiando el índice actual) y permitir sobrescribir quitando `maxLength={1}` dado que `slice(-1)` ya toma un único dígito; (2) en `Sidebar.tsx`, agregar `inert={(isMobile && !mobileOpen) || undefined}` e `invisible` al `<aside>` cerrado en móvil (o montarlo sobre `Dialog` compartido); y (3) exigir `installedFeatures?.includes("forms") === true` en `formsCounted` / `FormsDailyLinks` y usar `formatNumber(count, i18n.language)` en `line 931`.
- **Esfuerzo estimado:** Bajo-Medio (3–4 h).
- **Riesgo de la modificación:** Bajo (ejecutar escenas visuales de `Sidebar` para verificar que `invisible` sólo actúe tras/con el estado cerrado móvil sin afectar escritorio).
- **Prueba de aceptación:** Tests en `OtpInput.test.tsx` (corregir el 6.º dígito con `Backspace` y sobrescribir con otro número) y `Sidebar.test.tsx` (`inert` activo en móvil cerrado, ausencia de «Gestión de formularios» cuando `installedFeatures` no incluye `"forms"`, y `" (1.210)"` en español para `count = 1210`).

---

#### `AG-12` — Fugas de estado en memoria entre conversaciones y cuentas (`AiAssistantPage`, `liveNotices`, `supportContext`) y falso pedido de clave fiscal en `ARCA`

- **Identificador único:** `AG-12`
- **Módulo y capa:** Frontend · `features/artificial-intelligence`, `features/arca`, `shared/api/liveNotices.ts` y `shared/lib/supportContext.ts`
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `src/features/artificial-intelligence/pages/AiAssistantPage.tsx:285, 359-381`
  2. `src/shared/api/liveNotices.ts:81-94, 544-549` y `src/shared/lib/supportContext.ts:18-41` (`src/layouts/AppLayout.tsx:41-43`)
  3. `src/features/arca/components/RobotZone.tsx:55-57, 85` y `src/features/arca/components/SetupZones.tsx:197-201`
- **Evidencia concreta:**
  1. **`AiAssistantPage`:** Al cambiar de conversación en la barra lateral, `choose(id)` (`line 361`) sólo abre el diálogo de cambios sin enviar si `draft.trim() || data.active`, ignorando `attachment !== null` y `recorder.state !== "idle"`. Peor aún, `go(id)` (`lines 365-381`) limpia `setDraft("")`, **pero no limpia `attachment` ni detiene `recorder`**, transfiriendo silenciosamente un archivo privado adjunto o una grabación de micrófono en curso hacia otra conversación.
  2. **`liveNotices.ts` y `supportContext.ts` tras logout:** Al pasar `auth.isAuthenticated` a `false`, el cleanup de `useLiveNoticesConnection` (`liveNotices.ts:544-549`) no limpia `deferredNotices`, `windowNotices`, `lastEventId` ni `streamEpoch`; y `supportContext.ts:18-21` jamás limpia `current`, `previous`, `address` ni `lastTraceId`. En un navegador compartido, la siguiente cuenta que inicia sesión en esa pestaña puede recibir en sus suscriptores los IDs diferidos de la cuenta anterior y ver precargados en `/soporte/nuevo` el nombre/ruta de pantalla y `traceId` del usuario previo.
  3. **`ARCA` (`RobotZone` y `SetupZones`):** En `RobotZone.tsx:55-57, 85`, si `GET /api/arca/connection/robot-runs/current` falla (`isError`), la vista cae al estado `"form"` y **vuelve a pedirle al administrador su clave fiscal de ARCA** como si no hubiera corrida activa, en lugar de mostrar estado de error con «Reintentar». Y en `SetupZones.tsx:197-201`, guardar el inicio de configuración ejecuta dos escrituras secuenciales (`startArcaCertificateRequest` y luego `chooseArcaServices`); si la segunda falla, el `QueryCache` conserva la `revision` vieja provocando un `409` innecesario en el reintento.
- **Escenario reproducible:**
  - *IA:* En Conversación A adjuntar un PDF sin escribir texto y hacer clic en Conversación B: sin aviso, el PDF queda listo para enviarse en Conversación B.
  - *ARCA:* Con `GET .../robot-runs/current` respondiendo `503`, abrir `/configuracion/arca`: se renderiza el formulario pidiendo CUIT/clave fiscal.
- **Impacto real:** Riesgo directo de envío accidental de archivos/audio a la conversación equivocada, contaminación de metadatos entre sesiones en un mismo navegador y solicitud indebida de credenciales fiscales sensibles ante un simple fallo de lectura.
- **Contraprueba realizada:** Se verificó `AppLayout.tsx:41-43`: limpia explícitamente `resetScreenRecording()` al perder autenticación, confirmando que la limpieza de singletons de memoria al cerrar sesión es requisito deliberado del diseño y se omitió en `liveNotices` y `supportContext`.
- **Solución mínima recomendada:** (1) En `AiAssistantPage`, considerar `attachment !== null || recorder.state !== "idle"` como borrador pendiente en `choose(id)` y la guarda de ruta, y llamar `discardAttachment()` + `recorder.discard()` dentro de `go(id)`; (2) resetear todo el estado de sesión en el cleanup de `useLiveNoticesConnection` y exportar `resetSupportContext()` invocándolo en `AppLayout` al desautenticar y en `src/test/setup.ts`; (3) en `RobotZone.tsx`, renderizar estado de error con «Reintentar» cuando `currentRun.isError` sin mostrar el formulario de clave fiscal, e invalidar la query de conexión en `SetupZones` incluso si falla el paso 2.
- **Esfuerzo estimado:** Medio (4 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests en `AiAssistantPage.test.tsx` (adjunto sin texto pide confirmación al cambiar de chat y se limpia al descartar), `liveNotices.test.ts` / `AppLayout.test.tsx` (estado limpio tras logout) y `ArcaConnectionPage.test.tsx` (`503` en `robot-runs/current` no renderiza el campo de clave fiscal).

---

#### `AG-13` — Desalineación de contrato al editar usuarios sin roles (`400` sin mapear) y acción «Limpiar filtros» rota ante `?search=` en tres módulos

- **Identificador único:** `AG-13`
- **Módulo y capa:** Backend + Frontend · `Users` (`UpdateUserRequestValidator` vs `UserEditDialog`/`RolesField`) y Frontend `Helpdesk`, `ExternalDatabases`, `Mcp` (`useFilters`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `src/ArquitecturaBase.Application/Validation/Users/UpdateUserRequestValidator.cs:14` vs `CreateUserRequestValidator.cs:35-42`, `src/features/users/components/UserEditDialog.tsx:502`, `src/features/users/components/RolesField.tsx:18-62` y `src/features/users/errors.ts:37, 58`.
  2. `src/shared/hooks/useFilters.ts:39-47`, `src/features/helpdesk/pages/HelpdeskPage.tsx:183-184, 210-211`, `src/features/external-databases/components/ExternalDatabaseList.tsx:53-55` (`ExternalDatabasesPage.tsx:209`) y `src/features/mcp/pages/McpConnectionsPage.tsx:114, 138, 161`.
- **Evidencia concreta:**
  1. **Contrato de roles en edición de usuario:** `CreateUserRequestValidator` permite crear un usuario con `Roles = []` (el backend garantiza o asigna según política), pero `UpdateUserRequestValidator.cs:14` exige `.Required()` (no vacío) en `Roles`. En cambio, `UserEditDialog.tsx:502` permite desmarcar todos los roles y habilitar «Guardar», `RolesField.tsx` no acepta prop `error` (y como consulta `/api/roles/options` con `silent: true`, si esa llamada falla muestra engañosamente «No hay roles creados»), y `features/users/errors.ts` sólo mapea errores de campo para `displayName`, `email` y `phoneNumber`, nunca `roles`. Al guardar con `roles: []`, el servidor devuelve `400 Validation.Failed` en `roles` y el diálogo no muestra el error junto al campo.
  2. **«Limpiar filtros» no limpia `search`:** En `HelpdeskPage`, `ExternalDatabasesPage` y `McpConnectionsPage`, el estado vacío filtrado se activa cuando `hasFilters || search !== ""` y muestra el botón «Limpiar filtros», pero su `onClick` sólo invoca `filters.clear()` (`useFilters.ts:39-47`), que borra únicamente las claves declaradas en el esquema de `filters` y **no** borra `?search=` (gestionado por `usePagination`). Si el usuario llegó al estado vacío buscando un término sin resultados, pulsar «Limpiar filtros» **no hace absolutamente nada**.
- **Escenario reproducible:**
  - *Usuarios:* Editar un usuario no-Admin, desmarcar su único rol y pulsar «Guardar» → petición `PUT /api/users/{id}` rechazada con `400` sin error bajo «Roles».
  - *Búsqueda:* En `/soporte`, `/configuracion/bases-externas` o `/configuracion/mcp`, buscar `"inexistente123"` → aparece «No hay resultados» con botón «Limpiar filtros» → hacer clic en «Limpiar filtros» → el buscador y la URL conservan `?search=inexistente123` y la pantalla no se recupera.
- **Impacto real:** Controles visibles en pantalla que fallan o no producen ningún efecto al ser accionados por el usuario.
- **Contraprueba realizada:** Se comparó con `UsersPage.tsx` y `FormsPage.tsx`: esas pantallas sí llaman explícitamente tanto a `filters.clear()` como a `pagination.setSearch("")` (en una misma actualización de query params), confirmando que en `Helpdesk`, `ExternalDatabases` y `Mcp` se omitió limpiar `search`.
- **Solución mínima recomendada:** (1) Mapear el campo `"roles"` en `features/users/errors.ts` hacia una prop `error` de `RolesField` (exigiendo además al menos un rol en cliente para coincidir con `UpdateUserRequestValidator`, y mostrando estado de error con «Reintentar» en `RolesField` cuando `rolesQuery.isError` en lugar de «No hay roles creados»); y (2) hacer que la acción de limpiar filtros en `HelpdeskPage`, `ExternalDatabasesPage` y `McpConnectionsPage` limpie atómicamente `filters` y `search` en una sola transición de `URLSearchParams`.
- **Esfuerzo estimado:** Bajo-Medio (3 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests en `UsersPage.test.tsx` (error en `RolesField` al intentar guardar sin roles y estado de reintento si falla `/api/roles/options`) y en `HelpdeskPage.test.tsx`, `ExternalDatabasesPage.test.tsx` y `McpConnectionsPage.test.tsx` verificando que «Limpiar filtros» con `?search=foo` limpia la búsqueda y restaura el listado.

---

#### `AG-14` — Conflictos `409` mal resueltos en 6 editores del frontend: sobrescritura silenciosa de cambios ajenos en 4 pantallas y destrucción del borrador propio en 2

- **Identificador único:** `AG-14`
- **Módulo y capa:** Frontend · `features/settings`, `features/external-databases`, `features/mcp`, `features/business-forms` y `features/arca`
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  - Sobrescritura silenciosa de campos ajenos al reintentar tras `409`: `src/features/settings/pages/AppearancePage.tsx:194-198`, `src/features/external-databases/components/ExternalDatabaseDialog.tsx:195-209`, `src/features/mcp/components/McpConnectionDialog.tsx:76-84` y `src/features/mcp/components/McpToolDialog.tsx:109-119`.
  - Pérdida/destrucción del borrador propio en `409`: `src/features/business-forms/pages/FormPdfDesignPage.tsx:162` y `src/features/arca/components/CertificateNoticeDialog.tsx:29`.
- **Evidencia concreta:**
  - El contrato único (`docs/guides/mensajes-y-estados.md` y `AGENTS.md`) exige conservar el borrador del usuario en `409 RevisionConflict` y no pisar a ciegas los campos modificados por otro administrador (patrón de referencia ya implementado con merge por campo o `ComparisonTable` en `CleanupSettingsPage` y `GeneralSettingsPage`).
  - En `AppearancePage`, `ExternalDatabaseDialog`, `McpConnectionDialog` y `McpToolDialog`, ante un `409` se recarga la entidad del servidor para tomar únicamente el nuevo `revision` y se deja listo el botón «Guardar» con **todos los valores viejos del formulario local** (incluidos los campos que el usuario actual no tocó pero otro administrador acaba de cambiar), sin mostrar qué cambió del otro lado: el segundo clic en «Guardar» sobrescribe silenciosamente el cambio ajeno.
  - En sentido opuesto, `FormPdfDesignPage.tsx:162` ante un `409` sólo ofrece «Usar diseño actual» (descartando sin alternativa todo el diseño PDF editado por el usuario), y `CertificateNoticeDialog.tsx:29` cierra el diálogo destruyendo el borrador.
- **Escenario reproducible:** Admin A cambia la tipografía en `/configuracion/apariencia` y guarda (`revision: 2`); Admin B, que tenía la página abierta en `revision: 1`, cambia sólo el nombre corto de marca, pulsa «Guardar» (recibe `409`, la página actualiza `expectedRevision = 2` en segundo plano sin fusionar la nueva tipografía) y vuelve a pulsar «Guardar»: revierte silenciosamente la tipografía de Admin A.
- **Impacto real:** Pérdida silenciosa de configuraciones administrativas concurrentes o pérdida irremediable del trabajo en edición de plantillas PDF.
- **Contraprueba realizada:** Se comparó con `CleanupSettingsPage.test.tsx` (*"retains the draft on a revision conflict and preserves fields changed by someone else"*): allí sí se rastrean los campos sucios (`dirtyFields`) para fusionar los campos no tocados con la versión fresca del servidor.
- **Solución mínima recomendada:** Reutilizar el patrón de merge de campos no tocados + comparación explícita cuando el mismo campo chocó en `AppearancePage`, `ExternalDatabaseDialog`, `McpConnectionDialog` y `McpToolDialog`; mantener abierto `CertificateNoticeDialog` en `409` conservando el valor editado; y ofrecer en `FormPdfDesignPage` conservar el borrador sobre la nueva revisión además de «Usar diseño actual».
- **Esfuerzo estimado:** Medio (5–7 h).
- **Riesgo de la modificación:** Bajo-Medio (requiere rastrear con precisión qué campos tocó el usuario respecto de la base cargada).
- **Prueba de aceptación:** Un test de conflicto `409` en cada uno de los 6 componentes verificando conservación del borrador propio y no regresión de campos no editados modificados por un tercero.

---

#### `AG-15` — Corrupción de contenedor MP4 al cortar bytes en `screenRecording.ts` y fugas de `MediaStream` (micrófono/pantalla) en carreras de inicio/descarte

- **Identificador único:** `AG-15`
- **Módulo y capa:** Frontend · `shared/lib/screenRecording.ts` y `shared/hooks/useAudioRecorder.ts`
- **Categoría:** Defecto demostrado
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/shared/lib/screenRecording.ts:44-46, 70-120, 166-175, 192-218` y `src/shared/hooks/useAudioRecorder.ts:41-89`
- **Evidencia concreta:**
  1. **Corrupción de MP4 y condición contradictoria en `screenRecording.ts`:**
     - `pickMimeType` (`lines 44-46`) prioriza `"video/mp4;codecs=avc1"` / `"video/mp4"` (default en Safari y soportado en Chromium moderno).
     - En `ondataavailable` (`lines 166-175`), al alcanzar `maxBytes` (25 MiB): primero aparece una condición muerta/contradictoria `if (accumulatedBytes + data.size >= maxBytes) { if (accumulatedBytes + data.size <= maxBytes) ... }` (sólo verdadera en igualdad exacta al byte), y cuando la supera ejecuta `chunks.push(data.slice(0, remaining))` y descarta el chunk final emitido por `recorder.stop()`! En contenedores ISOBMFF/MP4 fragmentados de `MediaRecorder`, truncar un chunk a mitad de caja `moof`/`mdat` y descartar el chunk de cierre deja un archivo MP4 corrupto e irreproducible en `<video>` y en Jira.
  2. **Fugas de hardware `MediaStream` (`getUserMedia` / `getDisplayMedia`):**
     - En `useAudioRecorder.ts:42, 73-75, 84-88`, `recorder.current` recién se asigna **después** de `await getUserMedia(...)`. Si `start()` se dispara dos veces mientras el prompt de permisos está abierto, el primer `MediaStream` pierde referencia y el micrófono queda encendido hasta cerrar la pestaña; si `discard()` se llama durante el prompt, al aceptar el permiso `line 73` pisa `discarded.current = false` y graba igual; y si `new MediaRecorder` o `media.start(1000)` lanzan excepción, `stream.getTracks()` jamás se detienen (además de clasificar `NotFoundError` sin micrófono como permiso denegado).
     - En `screenRecording.ts:75-120, 192-200`, existe la misma ventana durante `await getDisplayMedia(...)`: si la sesión expira o se cierra (`resetScreenRecording()`) mientras el selector nativo de pantalla está abierto y luego se acepta, la captura arranca encima de `/login` donde `ScreenRecordingBar` no está montada para detenerla.
- **Escenario reproducible:**
  - *MP4:* En un navegador donde `MediaRecorder.isTypeSupported("video/mp4")` es `true`, grabar pantalla hasta superar el tope de tamaño: el `Blob` resultante queda truncado con `Blob.slice` y falla al reproducirse.
  - *Micrófono:* En `AiAssistantPage`, pulsar grabar audio, cambiar/descartar antes de resolver la promesa de `getUserMedia` y luego aceptar el diálogo del navegador: el micrófono queda grabando en estado inconsistente.
- **Impacto real:** Capturas de video de soporte ilegibles justo en grabaciones largas y retención indebida de micrófono/captura de pantalla del usuario.
- **Contraprueba realizada:** Se verificó el límite de subida en backend (`Helpdesk` acepta videos de hasta el tope configurado con holgura si se frena antes con margen): detener `recorder.stop()` al acercarse a un umbral seguro (p. ej. `90–95 %` de `maxBytes` o usando `videoBitsPerSecond` acotado por duración máxima) y conservar íntegro el último chunk de finalización produce siempre un contenedor MP4/WebM válido.
- **Solución mínima recomendada:** (1) Eliminar `data.slice(...)` en `screenRecording.ts`: fijar `videoBitsPerSecond` acorde a la duración máxima y disparar `recorder.stop()` al alcanzar un umbral preventivo (`maxBytes - safetyMargin`) aceptando el chunk final de cierre completo (y rechazando limpiamente si aun así excediera `maxBytes`, o priorizando `video/webm` donde esté disponible); y (2) proteger `useAudioRecorder` y `screenRecording` con un flag `starting` + contador `generation` invalidado en `discard()`/`resetScreenRecording()`/`unmount`, deteniendo `stream.getTracks()` inmediatamente en `catch` o si cambió `generation`.
- **Esfuerzo estimado:** Medio (4–5 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests unitarios en `screenRecording.test.ts` y `useAudioRecorder.test.ts` simulando: (a) corte por límite de tamaño conservando el chunk final de `stop()` sin `Blob.slice`, (b) doble `start()` y `discard()`/`resetScreenRecording()` mientras `getUserMedia`/`getDisplayMedia` está pendiente verificando `track.stop()` llamado en todas las pistas, y (c) distinción entre `NotAllowedError` y `NotFoundError`.

---

#### `AG-16` — Caída total al arranque ante `localStorage` bloqueado (`SecurityError`) y crash de renderizado (`RangeError`) por zonas horarias Windows/IANA no reconocidas

- **Identificador único:** `AG-16`
- **Módulo y capa:** Frontend · `shared/i18n/index.ts`, `PublicPresentationDefaults.tsx`, `shared/lib/dateTime.ts` y Backend `Validation/Users/UpdateProfileRequestValidator.cs`
- **Categoría:** Riesgo condicional
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/shared/i18n/index.ts:19-23, 46-58, 64-73`, `src/shared/i18n/PublicPresentationDefaults.tsx:12`, `src/shared/lib/dateTime.ts:64-69` (vs `timeZones.ts:18-24`) y `src/ArquitecturaBase.Application/Validation/Users/UpdateProfileRequestValidator.cs:29-30` (vs `UpdateSystemSettingsSectionRequestValidator.cs:95-97`)
- **Evidencia concreta:**
  1. **Pantalla blanca antes de montar React:** `src/shared/i18n/index.ts:20` accede a `globalThis.localStorage?.getItem(...)` en el `await i18n.init(...)` de nivel superior del módulo. En navegadores con cookies/datos de sitio bloqueados o ciertos WebViews in-app, el *getter* `globalThis.localStorage` lanza `SecurityError` (que `?.` **no** captura), abortando la carga de `main.tsx` antes de que exista `RouteErrorPage`. (`useLocalStorage.ts:12-18` sí usa `try/catch`).
  2. **Zonas horarias Windows en `PUT /api/me` + `RangeError` en `dateTime.ts`:** Mientras `UpdateSystemSettingsSectionRequestValidator.cs:95-97` valida estrictamente identificadores IANA (`zone == "UTC" || TryConvertIanaIdToWindowsId`), `UpdateProfileRequestValidator.cs:29-30` sólo usa `TimeZoneInfo.TryFindSystemTimeZoneById`, aceptando nombres Windows como `"Argentina Standard Time"`. Y en el frontend, mientras `timeZones.ts:18-24` envuelve `Intl.DateTimeFormat` en `try/catch`, `dateTime.ts:67` ejecuta `new Intl.DateTimeFormat(locale, { ...options, timeZone })` **sin `try/catch`**, lanzando `RangeError` durante el render de cualquier pantalla con fechas ante una zona Windows o un IANA nuevo no conocido por el motor JS del cliente.
- **Escenario reproducible:**
  - *Caso A:* Abrir `/login` en Chromium con bloqueo de datos de sitio (`Block third-party/all site data` donde `window.localStorage` lanza `SecurityError`) → pantalla blanca total.
  - *Caso B:* Enviar `PUT /api/me` con `"timeZoneId": "Argentina Standard Time"` → `200 OK`; recargar el SPA → `RangeError: Invalid time zone specified` al renderizar fechas.
- **Impacto real:** Denegación completa de acceso o caída de pantallas principales para usuarios en navegadores restringidos o con identificador de zona incompatible.
- **Contraprueba realizada:** Se comprobó que en .NET 10 (Windows y Linux con ICU) `TimeZoneInfo.TryFindSystemTimeZoneById("Argentina Standard Time", out _)` devuelve `true`, mientras que V8/SpiderMonkey/JavaScriptCore rechazan `"Argentina Standard Time"` con `RangeError`.
- **Solución mínima recomendada:** (1) Centralizar un helper `safeLocalStorageGet` / `safeLocalStorageSet` con `try/catch` en `src/shared/i18n/` y `PublicPresentationDefaults.tsx`; (2) unificar `ValidationRules.IanaTimeZoneId()` entre `UpdateSystemSettingsSectionRequestValidator` y `UpdateProfileRequestValidator`; y (3) envolver `new Intl.DateTimeFormat(..., { timeZone })` en `dateTime.ts:67` con `try/catch` y fallback a zona local/UTC sin romper el render.
- **Esfuerzo estimado:** Bajo (2 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** Tests en `i18n` con getter `localStorage` que lanza `SecurityError`, en `dateTime.test.ts` con `timeZone = "Invalid/Zone"`, y en `UpdateProfileRequestValidatorTests` rechazando `"Argentina Standard Time"` con `400 Validation.Failed`.

---

#### `AG-17` — Puntos ciegos críticos en `ArchitectureTests`, tests de arquitectura del frontend y ausencia total de pruebas sobre `McpAddressPolicy` y `Application.UnitTests` de `Mcp` y `ExternalDatabases`

- **Identificador único:** `AG-17`
- **Módulo y capa:** Backend (`tests/ArquitecturaBase.ArchitectureTests`, `Api.IntegrationTests/Modules/Mcp`, `Application.UnitTests`) y Frontend (`src/test/architecture`)
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Alta
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/Mcp/McpTestModule.cs:34-35` (anula `McpAddressPolicy.cs`).
  2. `tests/ArquitecturaBase.ArchitectureTests/BoundedReaderQueryTests.cs:53-55`.
  3. `tests/ArquitecturaBase.ArchitectureTests/RevisionContractTests.cs:17-23`.
  4. `tests/ArquitecturaBase.ArchitectureTests/ControllerInputContractTests.cs:27`.
  5. `tests/ArquitecturaBase.ArchitectureTests/OperationLoggingTests.cs:28-42` y `SynchronousPersistenceCallTests.cs:118-148`.
  6. Frontend: `src/test/architecture/featureDependencies.test.ts:28-32, 82` y `src/test/architecture/designArchitecture.test.ts:37, 58`.
- **Evidencia concreta:**
  1. **0 % de ejecución en tests sobre `McpAddressPolicy`:** `McpTestModule.cs:34-35` reemplaza `PrimaryHandler = MockServer` en el `HttpClient` de MCP, puenteando `SocketsHttpHandler.ConnectCallback = McpAddressPolicy.ConnectAsync`. Como `Mcp` tiene **0 archivos en `Application.UnitTests`** y no hay test unitario de `McpAddressPolicy`, **toda la defensa anti-SSRF del módulo MCP jamás se ejecuta en toda la suite** (y tiene defectos reales como rechazar o no desmapear `IsIPv4MappedToIPv6` y probar sólo `addresses[0]`, ver `AG-20`/`AG-28`). `ExternalDatabases` tampoco tiene ningún archivo en `Application.UnitTests` ni en `ArchitectureTests/Modules`.
  2. **`BoundedReaderQueryTests.cs:53-55` exime a los 7 módulos opcionales:** filtra interfaces con `iface.Namespace == "ArquitecturaBase.Application.Interfaces.Persistence"` (comparación exacta sin `ModuleNamespaces.Canonical(iface.Namespace)`), dejando fuera a todos los lectores `ArquitecturaBase.Application.Modules.<M>.Interfaces.Persistence`!
  3. **`RevisionContractTests.cs:17-23` cubre sólo 4 controllers fijos:** omite `ScheduledJobsSettingsController` y los controllers `PUT` de `ExternalDatabases`, `Mcp` y `Helpdesk`, donde `ExpectedRevision` quedó declarado `long?` en vez de `long`.
  4. **`ControllerInputContractTests.cs:27` omite nombres de credenciales/certificados:** `PrivateDataNames` no incluye `Secret`, `Password`, `Content`, `Certificate` ni `FiscalKey`, permitiendo que `InspectServerCertificateHttpRequest(string Content)` carezca de `ToString()` redactado (`AG-29`).
  5. **`OperationLoggingTests.cs:28-42` sólo busca literales `"Handling "`:** no verifica que las implementaciones de `Interfaces/Services` llamen a `OperationLog.RunAsync` (ausente en `ScheduledJobsSettingsService`, `ExternalDatabaseService`, `McpConnectionService`, `McpToolReviewService`, 8 servicios de `BusinessForms` y 3 métodos de `WhatsApp`); y `SynchronousPersistenceCallTests` no detecta las llamadas SQL sincrónicas de Hangfire (`storage.GetConnection()`, `AcquireDistributedLock`) en `HangfireRecurringJobRegistrar` (`AG-19`).
  6. **Huecos equivalentes en `src/test/architecture/` del frontend:** `featureDependencies.test.ts:28-32` hace `if (owner[0] === "layouts") return;` antes de evaluar `target` y no escanea `"auth"` ni prohíbe `shared → {auth, layouts, app}` (dejando pasar `HomeLayout.tsx:7 → features/auth`, `ProtectedRoute.tsx:7 → features/errors` y `VerifyDestinationDialog.tsx:15 → auth/useCurrentUser`); y `designArchitecture.test.ts:37` sólo inspecciona `src/features/**` (dejando pasar `text-[11px]` en `src/shared/ui/FileChoice.tsx:155`) y no audita `Intl.DateTimeFormat` ni `.toLocale*`.
- **Escenario reproducible:** Introducir una consulta sin `.Take(...)` en cualquier `Reader` de un módulo opcional o un `import` desde `src/layouts/` hacia internals de `src/features/*`: tanto `ArchitectureTests` como `npm run lint` pasan en verde.
- **Impacto real:** Erosión silenciosa de las garantías arquitectónicas precisamente en los módulos nuevos donde más valor aportan los guardias automáticos.
- **Contraprueba realizada:** Se comparó `BoundedReaderQueryTests.cs:53` con `PersistenceNamingTests.cs` y `ReaderOutputNamingTests.cs`, los cuales **sí** usan `ModuleNamespaces.Canonical(...)`, confirmando que la omisión en `BoundedReaderQueryTests` es un bug involuntario del guardia.
- **Solución mínima recomendada:** Crear suites unitarias dedicadas para `McpAddressPolicy`, `McpConnectionService`/`McpToolReviewService` y `ExternalDatabaseService`; aplicar `ModuleNamespaces.Canonical` en `BoundedReaderQueryTests`; descubrir dinámicamente contratos con `ExpectedRevision` en `RevisionContractTests`; ampliar `PrivateDataNames`; verificar llamadas a `OperationLog` en servicios de escritura; y cerrar los huecos de `featureDependencies.test.ts` y `designArchitecture.test.ts` en el frontend.
- **Esfuerzo estimado:** Medio-Alto (8–12 h, incluyendo corrección de las desviaciones que esos tests destapen).
- **Riesgo de la modificación:** Bajo (cambios concentrados en tests y contratos de entrada).
- **Prueba de aceptación:** Controles negativos (`*Controls.cs` / tests unitarios del detector AST) que demuestren que cada guardia falla ante una violación en un módulo opcional o en `layouts`/`auth`/`shared`, y pasa en verde tras corregir las desviaciones existentes.

---

### 7.3 Gravedad Media (`AG-18` a `AG-29`)

#### `AG-18` — Cuatro defectos de consulta, concurrencia y avisos SSE en `Modules/WhatsApp` (autoría IA, doble `SELECT FOR UPDATE`, carrera en documentos recibidos e interceptor SSE)

- **Identificador único:** `AG-18`
- **Módulo y capa:** Backend · `Modules/WhatsApp` (`Infrastructure/Persistence/{Readers,Repositories,Interceptors}` y `Application/Services`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppAssistantReader.cs:410-423`, `Persistence/Repositories/WhatsAppConversationRepository.cs:39-45, 54-61`, `Application/Modules/WhatsApp/Services/Inbound/WhatsAppReceivedDocumentDispatchService.cs:29-75` (`WhatsAppInboundProcessor.cs:273-285`) y `Infrastructure/Modules/WhatsApp/Persistence/Interceptors/WhatsAppChatLiveNoticeInterceptor.cs:96-124`
- **Evidencia concreta:**
  1. **Filtro negativo obsoleto en `FindLatestAuthoringRequestAsync` (`WhatsAppAssistantReader.cs:410-423`):** busca pedidos de autoría filtrando mensajes salientes que *no* contengan prefijos antiguos en lugar de exigir el prefijo positivo `FORM_AUTHORING:`. Cualquier mensaje saliente de carga conversacional (`FORM_CONVERSATION:` / `FORM_LOAD_ANSWER:`) o con `QuickRepliesJson == null` entra en el filtro e invalida falsamente el resumen activo de autoría de formularios.
  2. **100 % de doble `SELECT ... FOR NO KEY UPDATE` y doble descifrado en `WhatsAppConversationRepository.LoadAsync` (`lines 39-45`):** verifica `entry.State == EntityState.Unchanged` *después* de `await query.ToListAsync()`, cuando EF Core acaba de adjuntar la entidad como `Unchanged`! Por eso ejecuta `await entry.ReloadAsync()` y descifra DataProtection **dos veces en cada lectura**. En cambio, `GetOutgoingAsync` (`lines 54-61`) omite chequear si la fila ya estaba en `ChangeTracker`, pudiendo devolver estado obsoleto.
  3. **Carrera en guardia anti-crash F6 (`WhatsAppReceivedDocumentDispatchService.cs:29-75`):** `TakeAsync`, `PrepareAsync` y `GiveBackAsync` llaman por separado a `FindPendingAsync(contactId)` sin fijar el `MessageId` reclamado en `TakeAsync`, pudiendo operar sobre un segundo documento entrante distinto del que se reclamó.
  4. **Omisión de `WhatsAppConversationalLoad` en `WhatsAppChatLiveNoticeInterceptor.cs:96-124`:** el interceptor sólo observa cambios en `WhatsAppContact`, `WhatsAppMessage` y `WhatsAppFlowSession`, omitiendo `WhatsAppConversationalLoad`; cuando un operador descarta una carga conversacional o vence por retención sin insertar mensaje, no emite `whatsapp.thread` por SSE.
- **Escenario reproducible:** Ejecutar cualquier paso de carga conversacional y observar en SQL dos `SELECT ... FOR NO KEY UPDATE` consecutivos sobre `WhatsAppConversationalLoads`; o descartar una carga desde bandeja con otra pestaña abierta y comprobar que la segunda pestaña no refresca la tarjeta `ChatLoad`.
- **Impacto real:** Latencia y carga criptográfica duplicadas en conversaciones activas, invalidación espuria de borradores de autoría por WhatsApp, carrera entre dos documentos seguidos y desactualización en vivo de la bandeja.
- **Contraprueba realizada:** Se verificó el modelo EF de `WhatsAppConversationalLoad`: usa tracking estándar y `ValueConverter` con DataProtection, por lo que `ReloadAsync` efectivamente vuelve a ir a PostgreSQL y vuelve a descifrar.
- **Solución mínima recomendada:** (1) Filtrar positivamente por `FORM_AUTHORING:` en `FindLatestAuthoringRequestAsync`; (2) capturar el conjunto `alreadyTracked` **antes** de `query.ToListAsync()` (tanto en `LoadAsync` como en `GetOutgoingAsync`) y recargar sólo las entidades que ya estaban en el `ChangeTracker`; (3) pasar el `Guid messageId` devuelto por `TakeAsync` a `PrepareAsync` y `GiveBackAsync`; y (4) incluir `WhatsAppConversationalLoad` en `WhatsAppChatLiveNoticeInterceptor`.
- **Esfuerzo estimado:** Medio (4 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests unitarios/integración verificando 1 sola consulta SQL en `LoadAsync` sobre contexto limpio, preservación del resumen `FORM_AUTHORING:` tras un mensaje `FORM_CONVERSATION:`, fijación por `messageId` en documentos recibidos y emisión de `whatsapp.thread` al mutar `WhatsAppConversationalLoad`.

---

#### `AG-19` — Desviaciones arquitectónicas, lectura con tracking, bloqueo sincrónico de hilos HTTP y carrera manual/automática en `ScheduledJobsSettings` y `HangfireRecurringJobRegistrar`

- **Identificador único:** `AG-19`
- **Módulo y capa:** Backend · `Núcleo` (`Api/Controllers/ScheduledJobsSettingsController`, `Application/Services/Settings/ScheduledJobsSettingsService` e `Infrastructure/Jobs/HangfireRecurringJobRegistrar`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Api/Controllers/ScheduledJobsSettingsController.cs:31-57`, `Api/Contracts/Settings/UpdateScheduledJobsHttpRequest.cs:6-18`, `Application/Services/Settings/ScheduledJobsSettingsService.cs:11-67` y `Infrastructure/Jobs/HangfireRecurringJobRegistrar.cs:48-86, 131-132`
- **Evidencia concreta:**
  1. `ScheduledJobsSettingsService` usa `ISystemSettingsRepository.GetAsync` (entidad con tracking, violando ADR 0008) en `GET /api/settings/jobs`, no llama `OperationLog.RunAsync`, no tiene `RequestValidator<T>` (valida dentro de la transacción tras tomar `FOR UPDATE` sobre `SystemSettings`, mientras `[Required]` devuelve `Request.Invalid` sin `errors` por campo y `ExpectedRevision` es `long?`), no registra `AdministrativeChange` al desactivar tareas de retención/seguridad y repite `settings.Revision` en cada fila de `jobs[]`.
  2. `HangfireRecurringJobRegistrar` ejecuta operaciones SQL y locks distribuidos **sincrónicos** de Hangfire (`storage.GetConnection()`, `GetRecurringJobs()`, `AcquireDistributedLock("recurring-jobs:schedule", 5 min)`) sobre hilos async de Kestrel, manteniendo abierta la conexión de Hangfire mientras pide una **segunda** conexión Npgsql en `await ReadSettingsAsync(ct)` (`lines 48-50, 77-79`).
  3. En `TryRunAsync` (`lines 83-85`), pulsar «Ejecutar ahora» cuando una tarea está en `Automatic` llama `manager.Trigger(jobId)` (`manual: false`); si durante el minuto de `QueuePollInterval` el usuario cambia la tarea a `Manual`, `ConfigurableHangfireJob` descarta la corrida manual aceptada con `202`.
  4. `IsTransient` (`lines 131-132`, repetido en `DisabledModuleMessageRelease.cs:126-127`) no inspecciona `InnerException` ni `SocketException`/`IOException`, pudiendo abortar definitivamente el registro inicial dejando `/health` en `Degraded` permanente.
- **Escenario reproducible:** Enviar `PUT /api/settings/jobs` con `changes: []` o `expectedRevision: 0` (toma `SELECT ... FOR UPDATE` en PostgreSQL antes de rechazar); o disparar `POST /api/settings/jobs/private-file-cleanup/run` en modo `Automatic` e inmediatamente pasarla a `Manual`: el job nunca corre.
- **Impacto real:** Único punto del núcleo que rompe las convenciones de borde/lectura/auditoría y arriesga agotamiento de hilos/conexiones si la base de Hangfire responde lento.
- **Contraprueba realizada:** Se revisó `ConfigurableHangfireJob.cs:26-41`: ya posee un punto de entrada explícito `RunManualAsync` (`manual: true`), que hoy sólo se usa cuando la política ya estaba en `Manual` al momento del clic.
- **Solución mínima recomendada:** Leer políticas desde `ISystemSettingsReader` (`AsNoTracking`) **antes** de abrir `storage.GetConnection()`; agregar `UpdateScheduledJobsRequestValidator`, `OperationLog.RunAsync` y auditoría `AdministrativeChange`; encolar toda ejecución manual («Ejecutar ahora») directamente por `IBackgroundJobClient.Enqueue(() => job.RunManualAsync(...))`; y unificar el detector `IsTransient` recursivo con `DatabaseInitialization`.
- **Esfuerzo estimado:** Medio (5 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests unitarios y de integración de `ScheduledJobsSettingsService` verificando `400 Validation.Failed` con errores por campo sin abrir transacción, registro de `AdministrativeChange`, y ejecución efectiva de «Ejecutar ahora» aunque la tarea pase a `Manual` enseguida.

---

#### `AG-20` — Cinco defectos funcionales puntuales en `Helpdesk`, `ExternalDatabases`, `Core/Assistant`, `Mcp` y `Arca`

- **Identificador único:** `AG-20`
- **Módulo y capa:** Backend · `Modules/{Helpdesk,ExternalDatabases,Mcp,Arca}` y `Application/Channels/SystemQueries`
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskSync.cs:54-61` y `HelpdeskSyncQueueService.cs:23-40`.
  2. `src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/Sql/PinnedServerCertificateFile.cs:22-32`.
  3. `src/ArquitecturaBase.Application/Channels/SystemQueries/RolesSystemQuerySource.cs:73` y `Infrastructure/Assistant/ScopedAssistantCapabilityExecutor.cs:19-28`.
  4. `src/ArquitecturaBase.Application/Modules/Mcp/Services/McpConnectionService.cs:102, 178`, `McpSettings.cs:7` (vs `ADR 0042:48-49, 89`) y `McpAddressPolicy.cs:31, 63`.
  5. `src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryQuota.cs:14-35` y `ArcaRegistryPartySource.cs:25-28`.
- **Evidencia concreta:**
  1. **`Helpdesk` pierde chequeo puntual de ticket borrado:** `HelpdeskSync.TryRequest` rechaza encolar `POST /api/helpdesk/refresh` con `{ requestId }` cuando ya hay un sync global `IsPending`; como JQL `ListChangedAsync` no devuelve tickets eliminados (`404` en Jira, detectados sólo por `CheckOpenedTicketAsync(requestId)`), abrir un pedido eliminado durante un sync global lo deja falsamente activo.
  2. **HTTP 500 en Windows al borrar `.pem` temporal (`ExternalDatabases`):** `PinnedServerCertificateFile.Dispose` captura sólo `IOException` al llamar `File.Delete(Path)` (`line 28`); en Windows, un candado momentáneo de antivirus o SNI nativo lanza `UnauthorizedAccessException` → **HTTP 500** tras haber completado el test SQL.
  3. **Permisos en español dentro de respuestas IA en inglés:** `RolesSystemQuerySource.cs:73` llama `catalog.Name(code)` leyendo `CultureInfo.CurrentUICulture` del worker (español) en lugar de `request.Context.Culture`.
  4. **`Mcp` etiqueta falsamente `NonScalarSchema` y contradice ADR 0042:** cambiar URL/secreto o que una tool desaparezca en `DiscoverAsync` marca `McpCompatibility.NonScalarSchema` (mostrando «esquema no escalar incompatible»); `MaxEnabledTools` quedó fijo en `appsettings` contra `ADR 0042`; y `McpAddressPolicy` rechaza `IsIPv4MappedToIPv6` en vez de `.MapToIPv4()`, prueba sólo `addresses[0]` y no fija `PooledConnectionLifetime`.
  5. **`ArcaRegistryQuota` penaliza hits de caché:** corre **antes** de `ArcaRegistryCache` y actualiza `lookups[cuit] = now` en cada hit repetido, deslizando la ventana de 60 s y bloqueando consultas a CUITs nuevos sin haber llamado a ARCA.
- **Escenario reproducible:** Consultar 10 CUITs cacheados en `Arca` dentro de 60 s y luego intentar 1 CUIT nuevo (rechazado por cuota sin tráfico externo); o preguntar en inglés (`Culture = "en"`) al asistente por los permisos de un rol (encabezados en inglés y permisos en español).
- **Impacto real:** Fallos 500 intermitentes en Windows, diagnósticos engañosos en MCP/Soporte, bloqueo artificial del padrón ARCA y mezcla de idiomas en el asistente.
- **Contraprueba realizada:** Se verificó que `CheckOpenedTicketAsync` ya posee su propio rate-limit por pedido (`TicketCheckedAtUtc` de 1 min con `FOR UPDATE`), por lo que permitir `{ requestId }` independiente del `IsPending` global no habilita abuso contra Jira.
- **Solución mínima recomendada:** (1) Encolar `{ requestId }` sin bloquearlo por `IsPending` global; (2) capturar `IOException or UnauthorizedAccessException` en `PinnedServerCertificateFile.Dispose`; (3) fijar `CultureInfo.CurrentUICulture` en `ScopedAssistantCapabilityExecutor` (o pasar `CultureInfo` a `catalog.Name`); (4) separar estado `RediscoveryRequired`/`MissingOnServer` de `NonScalarSchema` y alinear `McpAddressPolicy` con `PublicDestinationHandler`; y (5) consultar `ArcaRegistryCache` **antes** de descontar `ArcaRegistryQuota`.
- **Esfuerzo estimado:** Medio (5–6 h en conjunto).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Un test focalizado por cada uno de los 5 ítems verificando el comportamiento corregido.

---

#### `AG-21` — Ocho cuellos de botella medibles de memoria (LOH), contención de locks globales y consultas SQL/HTTP en procesos de fondo y módulos

- **Identificador único:** `AG-21`
- **Módulo y capa:** Backend · `Modules/{BusinessForms,ArtificialIntelligence,Helpdesk,ExternalDatabases,WhatsApp}` y `Core/Files`
- **Categoría:** Riesgo condicional
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. `FormDraftRepository.cs:110-118` y `FormDraftRetentionService.cs:12-20`
  2. `FormIssuedCatalogItemRecorder.cs:35-43, 62-71`
  3. `PrivateFileCleanupService.cs:13-38` (`AzureBlobFileStore.cs:117-122`)
  4. `SqlClientExternalDatabaseConnector.cs:32-35, 106-117, 203, 221`
  5. `HelpdeskSyncService.cs:156-178`
  6. `AiAssistantRetentionService.cs:69-152` y `AiAssistantCoordinator.cs:171-196`
  7. `WhatsAppFlowReader.cs:31-66`
  8. `FormPdfActionService.cs:55-57` y `EmailQueue.cs:25-44`
- **Evidencia concreta:**
  1. **LOH + lock global en `FormDraftRetentionService`:** `UpdateExpiredResultsAsync` carga con tracking hasta 100 entidades `FormDraft` completas —hidratando hasta **`100 × 1 MiB = 100 MiB`** de `ProtectedResult` en el Large Object Heap— sólo para asignar `ProtectedResult = null`, mientras retiene el lock global `forms:definitions` y purga apenas 1 lote de 100 cada 15 min.
  2. **Carga completa `O(N)` bajo lock en cada factura (`FormIssuedCatalogItemRecorder.AddAsync`):** materializa con tracking todos los ítems del catálogo destino (hasta 10.000) y del catálogo fuente en el `ChangeTracker` en cada comprobante emitido antes de comprobar si el cliente ya existe por CUIT/código.
  3. **Escaneo `O(total_blobs)` cada hora en `PrivateFileCleanupService`:** lista la totalidad histórica del contenedor Blob y consulta `StoredFiles` en lotes de 128 cada hora para todos los archivos antiguos válidos.
  4. **Timeout sobre `sys.objects` en ERPs (`SqlClientExternalDatabaseConnector`):** ejecuta `CROSS APPLY sys.fn_my_permissions(..., 'OBJECT')` sobre todos los objetos `is_ms_shipped = 0` (incluyendo miles de constraints y triggers) con `Pooling = true` seguido de `ClearPool` inmediato.
  5. **N+1 HTTP secuencial a Jira (`HelpdeskSyncService.FetchAsync`):** pide comentarios ticket por ticket en serie, incluso de tickets `cliente-*` ajenos a la base local, y aborta toda la ronda si falla uno solo.
  6. **Serialización global en IA (`ai-assistant-budget:installation`):** `AiAssistantRetentionService` ejecuta `foreach` secuenciales de locks y `GetUsageMonthAsync` mientras retiene el lock global de presupuesto de toda la instalación, y `AiAssistantCoordinator` hace polling SQL cada `500 ms` por turno activo.
  7. **`WhatsAppFlowReader.ListDeprecationScheduleAsync` sin `LIMIT`** (escanea todos los bindings `Published` con subconsultas correlacionadas) y **redescarga innecesaria de Blob en `FormPdfActionService.ExecuteAsync:55-57`** cuando `WriteOnceAsync` acaba de subir los bytes en memoria (`written == true`), más alocación inútil de `BoundedChannel(1000)` por scope en `EmailQueue.cs:25-44`.
- **Escenario reproducible y cómo medir la mejora:**
  - Medir bytes alocados en LOH (`GC.GetAllocatedBytesForCurrentThread()` / `loh-size`) en `UpdateExpiredResultsAsync` con 100 borradores de 512 KiB y en `FormIssuedCatalogItemRecorder` con 10.000 ítems; medir duración SQL de `SqlClientExternalDatabaseConnector` en una base con 20.000 objetos y tiempo total de `HelpdeskSyncService` con 50 tickets cambiados.
- **Impacto real:** Picos de memoria GC Gen2/LOH, timeouts falsos al probar bases ERP reales, bloqueos entre usuarios del asistente durante purgas y degradación progresiva a medida que crece el almacenamiento.
- **Contraprueba realizada:** Se verificó si `FormDraft` implementa `ISoftDeletable` / interceptores que impidan proyectar o actualizar sin traer `ProtectedResult`: limpiar `ProtectedResult` o consultar existencia puntual por clave normalizada en `FormCatalogItems` no requiere cargar los payloads completos en memoria.
- **Solución mínima recomendada:** (1) Evitar cargar `ProtectedResult` al vencer resultados de borrador (o usar lock por definición y bucle de lotes acotados); (2) consultar existencia puntual indexada del ítem en `FormIssuedCatalogItemRecorder` antes de hidratar el catálogo entero; (3) filtrar `TicketKey` locales existentes antes de pedir comentarios a Jira con concurrencia acotada (`SemaphoreSlim(4)`) y tolerancia por ticket; (4) usar `Pooling = false` y consultar `sys.database_permissions` / filtrar `type IN ('U','V','P','FN','IF','TF','SN','SO')` en `ExternalDatabases`; (5) agrupar locks/meses en `AiAssistantRetentionService`; (6) devolver el buffer recién generado cuando `written == true` en `FormPdfActionService` y retirar el `Channel` muerto de `EmailQueue`.
- **Esfuerzo estimado:** Alto (10–14 h repartidas por módulo).
- **Riesgo de la modificación:** Bajo-Medio (validar planes SQL e interceptores de auditoría en `FormDraft`).
- **Prueba de aceptación:** Benchmarks/tests unitarios y de integración verificando ausencia de carga completa en `FormIssuedCatalogItemRecorder`, tolerancia a fallo individual en `HelpdeskSyncService`, 0 descargas redundantes en `FormPdfActionService` con `written == true` y consulta SQL acotada en `ExternalDatabases`.

---

#### `AG-22` — Limitaciones en despliegue multi-réplica: `LiveNoticeHub` no propaga eventos ni revocaciones SSE entre instancias, y `RateLimiter` de módulos ignora `/64` IPv6

- **Identificador único:** `AG-22`
- **Módulo y capa:** Backend · `Infrastructure/LiveNotices/LiveNoticeHub.cs` y `*ApiRegistration.cs` de 5 módulos
- **Categoría:** Riesgo condicional
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Infrastructure/LiveNotices/LiveNoticeHub.cs:14-45, 54-110`, `Infrastructure/Identity/SignInService.cs:67`, `Infrastructure/LiveNotices/LiveNoticeOutbox.cs:75` y `*ApiRegistration.cs` en `Arca`, `ArtificialIntelligence`, `Helpdesk`, `ExternalDatabases` y `Mcp` (vs `AddressPartition.cs:15-38`)
- **Evidencia concreta:**
  - `ADR 0043` eligió deliberadamente mantener `LiveNoticeHub` en memoria para despliegues de una instancia, eliminando a la vez el polling (`refetchInterval`) del SPA. Sin embargo, al correr **2 o más réplicas**:
    1. **Brecha de seguridad/autorización en vivo:** cuando en la Réplica B se desactiva o elimina una cuenta (`DisconnectUsers`) o se quitan permisos a un rol (`RefreshRolePermissions`), los streams SSE abiertos en la Réplica A **no se cierran ni actualizan su filtro de permisos**, siguiendo conectados y recibiendo avisos de eventos ocurridos en A hasta que expire el JWT (hasta 15 minutos).
    2. Los avisos confirmados en B nunca llegan a clientes conectados a A, y reconectar sin *sticky sessions* cambia de `_epoch`, disparando `resumed: false` y tormentas de `invalidateQueries` en todas las pestañas.
    3. `MaxConnectionsTotal = 200` por réplica rechaza con `429` al usuario #201.
  - En paralelo, los 5 registros `RateLimiter` de módulos opcionales usan la IP cruda como fallback sin `AddressPartition` (`/64` en IPv6, exigido por `docs/architecture/backend.md:81`) y corren antes de `UseAuthorization()` pese a comentarios en contrario (`HelpdeskApiRegistration.cs:54`).
- **Escenario reproducible:** Con 2 réplicas locales, abrir stream SSE de Usuario X en Réplica A, desactivar Usuario X contra Réplica B y publicar un aviso en Réplica A: Usuario X lo sigue recibiendo por SSE.
- **Impacto real:** Nulo para avisos perdidos en instalaciones de 1 réplica (caso objetivo actual), pero brecha concreta de revocación y coherencia apenas una instalación escale a 2 réplicas, más bypass trivial de rate-limit por rotación de direcciones dentro de una subred IPv6 `/64` incluso en 1 réplica.
- **Contraprueba realizada:** Se verificó si Redis Pub/Sub se usa hoy en `LiveNoticeHub`: no tiene ninguna referencia a Redis; y se confirmó en `Program.cs:152-153` el orden `UseRateLimiter` respecto del pipeline.
- **Solución mínima recomendada:** (1) Reutilizar `AddressPartition` en un helper compartido de `RateLimitingExtensions` para los 5 módulos ya mismo (beneficia también a 1 instancia); y (2) documentar como requisito bloqueante antes de habilitar >1 réplica en Container Apps la difusión liviana por Redis Pub/Sub (o RabbitMQ fanout, aprovechando el WIP actual) de `{ notice, disconnectUsers, refreshRoleIds }`.
- **Esfuerzo estimado:** Bajo para `AddressPartition` (1–2 h); Medio para fanout multi-réplica cuando se active >1 instancia (6–8 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Test unitario/arquitectura verificando que todo `RateLimiter` por IP pase por `AddressPartition` (`/64` IPv6 colapsa en la misma partición).

---

#### `AG-23` — Desalineación entre listado `/roles` y editor `/roles/{id}` cuando hay permisos almacenados de módulos opcionales apagados

- **Identificador único:** `AG-23`
- **Módulo y capa:** Backend + Frontend · `Roles` (`RoleService`, `RoleReader`, `RolesPage`, `RoleEditorPage`)
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Services/Roles/RoleService.cs:240-245, 281`, `Infrastructure/Persistence/Readers/RoleReader.cs:154` y `src/features/roles/pages/RolesPage.tsx:76`
- **Evidencia concreta:**
  - `RoleService.UpdateCoreAsync` (`lines 240-245`) preserva deliberadamente en `AspNetRoleClaims` los permisos de módulos opcionales apagados para no destruir configuraciones si un módulo se apaga temporalmente.
  - Sin embargo, `RoleReader` cuenta y ordena por **todos** los `AspNetRoleClaims` crudos en base de datos y `RoleService.ToResponse` (`line 281`) devuelve todos esos strings crudos en `RoleResponse.Permissions` sin filtrarlos por `IPermissionCatalog.Contains` / `Effective`.
  - En consecuencia, `/roles` (`RolesPage.tsx:76`) muestra y ordena por `role.permissions.length` crudo (p. ej. «30 permisos», o «5 permisos» para un rol exclusivo de un módulo apagado), pero al entrar a `/roles/{id}` (`RoleEditorPage`), la grilla se construye con `GET /api/permissions` (que sólo expone el catálogo activo) y muestra **25** o **0 permisos marcados**.
- **Escenario reproducible:** Crear un rol con 4 permisos de `Mcp`, apagar `Modules:Mcp:Enabled = false` y abrir `/roles`: la tabla dice «4 permisos», pero al abrir «Editar» aparecen 0 permisos seleccionados.
- **Impacto real:** Contradicción visual directa entre tabla y detalle en cualquier instalación donde se deshabilite un módulo opcional después de haber corrido el seed o creado roles.
- **Contraprueba realizada:** Se verificó que `RoleService.UpdateCoreAsync` lee `role.Permissions` desde `roles.FindByIdAsync` (interno a Application, no desde el DTO HTTP `RoleResponse`), por lo que filtrar `ToResponse` y la proyección de listado/conteo a permisos vigentes del catálogo **no** impide seguir preservando en BD los claims inactivos al guardar.
- **Solución mínima recomendada:** Filtrar los permisos expuestos en `RoleResponse` y contabilizados/ordenados en `RoleReader.ListPagedAsync` contra las claves activas de `IPermissionCatalog` (manteniendo intacta en `RoleReader.FindByIdAsync` / `RoleService.UpdateCoreAsync` la preservación interna de claims inactivos en `AspNetRoleClaims`).
- **Esfuerzo estimado:** Bajo (2–3 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Test de integración con un claim de módulo inactivo en `AspNetRoleClaims`: `GET /api/roles/paged` y `GET /api/roles/{id}` coinciden en cantidad de permisos activos con `GET /api/permissions`, y `PUT /api/roles/{id}` conserva el claim inactivo en base de datos.

---

#### `AG-24` — Incumplimientos funcionales del contrato único de mensajes, namespaces i18n lazy no cargados y pérdida del botón SO60-A «Reportar el problema»

- **Identificador único:** `AG-24`
- **Módulo y capa:** Frontend · `features/{business-forms,settings,profile,helpdesk,whatsapp}` y manejo transversal de `notify()`
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:**
  1. Namespaces lazy faltantes: `src/features/business-forms/components/FolderFormsDialog.tsx:30, 93` y `src/features/business-forms/pages/CatalogsPage.tsx:41, 88` *(además de deuda de convención con namespaces precargados en `UserEditDialog`, `HelpdeskSettingsPage`, `UserDataSectionShell` y `arca/*`)*.
  2. Estados de error mudos o vacíos: `src/features/settings/pages/CleanupSettingsPage.tsx:33, 51, 66` y `src/features/profile/pages/ProfilePage.tsx:262-265`.
  3. Doble aviso / `404` espurio / `403` sin relectura: `src/features/whatsapp/components/ChatLoad.tsx:57-97`.
  4. Video de soporte: `src/features/helpdesk/components/RequestConversation.tsx:178-189` y `src/features/helpdesk/lib/videoUpload.ts:127-134`.
  5. Ruptura de SO60-A (`notifications.ts:48-52`): avisos de error incierto emitidos con `kind: "warning"` o `traceId` en `description` en lugar de `message`.
- **Evidencia concreta:**
  1. `FolderFormsDialog` se abre desde el `Sidebar` en cualquier ruta (p. ej. `/` o `/usuarios`), pide sólo `useTranslation("formFolders")` y ante un `429` ejecuta `t("forms:wait", ...)`: como `"forms"` es lazy y no está cargado fuera de `/formularios`, renderiza la clave cruda `"wait"`. Análogamente, `CatalogsPage` pide sólo `"forms"` mientras `catalogListColumns` traduce claves de `"formFolders"`.
  2. `CleanupSettingsPage` declara `meta: { errorOwner: "local" }` sin emitir `notify()`; si falla un refetch en segundo plano, deshabilita todos los botones «Editar» sin explicación ni «Reintentar». `ProfilePage` ante fallo de carga inicial renderiza `<Page>{null}</Page>` completamente en blanco (sin `EmptyState` ni botón «Reintentar») y carece de `useUnsavedChangesGuard`.
  3. `ChatLoad` no declara `errorOwner: "local"` (disparando toast global cuando `GET` devuelve `404` esperado al terminar la carga y duplicando toast + `<Banner tone="danger">` en fallos reales) y no cierra/relee permisos al recibir `403` (regla SP1-B).
  4. En `Helpdesk`, descargar una captura de video no tiene `onError` (falla en silencio), el grant de reproducción cuya cookie dura 10 min se cachea con `staleTime: Infinity` (fallando al reproducir pasados 10 min), y un `409`/`5xx` en `POST /api/helpdesk/videos` se informa como corte de subida reanudable.
  5. `notifications.ts:48-52` sólo inyecta el botón «Reportar el problema» cuando `kind === "error"` y el `traceId` W3C aparece en `message`; varias pantallas emiten fallos `5xx`/inciertos con `kind: "warning"` o ponen el código en `description`, suprimiendo involuntariamente SO60-A.
- **Escenario reproducible:** Desde `/usuarios`, abrir `FolderFormsDialog` en el `Sidebar` y provocar `429`: el aviso muestra `"wait"` literal; o entrar a `/perfil` con `GET /api/me` respondiendo `500`: pantalla vacía sin acción de reintento.
- **Impacto real:** Claves sin traducir visibles al usuario, pantallas mudas sin recuperación ante errores de red y pérdida del flujo de soporte asistido con `traceId`.
- **Contraprueba realizada:** Se verificó `src/shared/i18n/index.ts:54`: precarga únicamente `["common", "auth", "profile", "users", "roles", "settings"]`, confirmando que `"forms"` y `"formFolders"` **no** están precargados y fallan en runtime si no se declaran en `useTranslation([...])`.
- **Solución mínima recomendada:** Declarar `useTranslation(["formFolders", "forms"])` en `FolderFormsDialog` y `CatalogsPage`; agregar `EmptyState` de error + `useUnsavedChangesGuard` en `ProfilePage` y feedback/reintento en `CleanupSettingsPage`; ajustar `errorOwner: "local"` y manejo de `404`/`403` en `ChatLoad`; corregir `staleTime` (< 9 min) y `onError` en videos de `Helpdesk`; y unificar la emisión de `5xx` vía `operationalErrorMessage` (`kind: "error"`, `traceId` en `message`).
- **Esfuerzo estimado:** Medio (6–8 h, alineado con el plan abierto `docs/plans/2026-09-30-unificacion-mensajes.md`).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests focalizados en cada una de las pantallas afectadas verificando traducción real cargada, presencia de botón «Reintentar», ausencia de toast duplicado y aparición del botón «Reportar el problema» ante `500` con `traceId`.

---

#### `AG-25` — Defectos de accesibilidad, texto engañoso en `Picker`, acoplamiento de `VerifyDestinationDialog` y casos borde de transporte HTTP y caparazón

- **Identificador único:** `AG-25`
- **Módulo y capa:** Frontend · `shared/ui`, `shared/api/httpClient.ts`, `auth/` y `app/`
- **Categoría:** Defecto demostrado
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/shared/ui/Picker.tsx:388`, `PhotoViewer.tsx:73, 93`, `SidePanelFrame.tsx:118`, `PhoneField.tsx:65-75`, `VerificationBadge.tsx:47`, `IconButton.tsx:25`, `MessageHistory.tsx:10`, `PieceColors.tsx:67`, `assistant/AssistantComposer.tsx:65`, `VerifyDestinationDialog.tsx:1-659`, `src/auth/ProtectedRoute.tsx:72-89`, `useLanguagePreference.ts:96-111`, `SignOutFromOtherTabs.tsx:10-12`, `src/shared/api/httpClient.ts:97, 161`, `SearchInput.tsx:36-44`, `useFileChoice.tsx:81-83` y `src/app/{UserDataSectionShell.tsx:48-61, FormMenuShell.tsx:25-58}`
- **Evidencia concreta:**
  1. **`Picker.tsx:388`:** muestra «Mostrar 50 más» (`props.pageSize ?? 50`) cuando `pickerPagination.test.ts:30` exige páginas de `20` (R5).
  2. **Accesibilidad en `shared/ui`:** `PhotoViewer.tsx:73` pone `aria-hidden={!loading}`, ocultando al lector de pantalla el mensaje de error cuando `loading === false` y omite `pending` al descargar; `SidePanelFrame.tsx:118` pierde el foco a `document.body` al cerrar en móvil; `PhoneField.tsx:65` no propaga `disabled` al `Picker` de país; `VerificationBadge.tsx:47` omite `informative` impidiendo abrir el tooltip en pantallas táctiles; `IconButton.tsx:25` y `MessageHistory.tsx:10` ponen `aria-label` sobre `<span>`/`<div>` sin rol; `PieceColors.tsx:67` y `AssistantComposer.tsx:65` omiten `role="alert"`.
  3. **`auth/` y `VerifyDestinationDialog`:** `VerifyDestinationDialog.tsx` (659 líneas en `shared/ui`) importa `useCurrentUser`, `profile` y 6 endpoints HTTP y usa `<p role="alert">` para errores generales en vez del `Toaster`; `ProtectedRoute.tsx:72-89` duplica el toast global y expone `"HTTP 502"` crudo; `useLanguagePreference.ts:104` notifica en el idioma viejo sin `traceId` ni filtro de `401`; `SignOutFromOtherTabs.tsx:10-12` omite `/registro`, `/terminos` y `/privacidad` en `isPublicPath`, expulsando al usuario de páginas públicas al cerrar sesión en otra pestaña.
  4. **Transporte y shells:** `httpClient.ts:97` no verifica `init.signal?.aborted` antes de `xhr.send(...)` y `line 161` no envuelve `await response.text()` en `try/catch` para mapear cortes de cuerpo a `ApiError.network`; `SearchInput.tsx:36-44` reinicia el debounce de 300 ms en cada re-render por depender de `[onChange]`; `useFileChoice.tsx:81-83` activa drag estando `disabled` y parpadea en hijos; `UserDataSectionShell` y `FormMenuShell` incluyen `i18n.language` en `owner`, ocultando y reabriendo diálogos fantasma al alternar idioma.
- **Escenario reproducible:** Abrir cualquier `Picker` con >20 opciones (dice «20 de 100 — Mostrar 50 más» y carga 20); tener `/privacidad` abierta en Pestaña 2 y cerrar sesión en Pestaña 1 (Pestaña 2 es redirigida a `/login`).
- **Impacto real:** Degradación acumulada de accesibilidad (teclado/lector/táctil), inconsistencias visibles en selectores y fallos sutiles ante cortes de red o cambios de idioma.
- **Contraprueba realizada:** Se verificó cada componente y su test unitario asociado (`Picker.test.tsx:306` incluso fijaba el texto incorrecto `"Mostrar 50 más"`).
- **Solución mínima recomendada:** Cambiar el default de `Picker.tsx:388` a `20`; aplicar los fixes puntuales de ARIA/foco/`disabled` en las 7 piezas de `shared/ui`; reubicar la lógica de `VerifyDestinationDialog` fuera de `shared/ui`, unificar `isPublicPath` en `src/auth/`, limpiar `ProtectedRoute`/`useLanguagePreference`; y blindar `httpClient.ts`, `SearchInput` (usando `useSettledValue`), `useFileChoice` y `owner` en los shells de `app/`.
- **Esfuerzo estimado:** Medio-Alto (8–10 h en bloque).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests unitarios por pieza (`Picker`, `PhotoViewer`, `PhoneField`, `SignOutFromOtherTabs`, `httpClient`, `UserDataSectionShell`) verificando cada caso borde.

---

#### `AG-26` — `ArchitectureTests` tarda 500,6 s (8 min 21 s) por reapertura repetida de ensamblados en `CallSites.Open<T>` e inspección IL de 182 migraciones EF

- **Identificador único:** `AG-26`
- **Módulo y capa:** Backend · `tests/ArquitecturaBase.ArchitectureTests/Support/CallSites.cs`
- **Categoría:** Oportunidad de simplificación
- **Gravedad:** Media
- **Nivel de confianza:** Alta (medido empíricamente con `-longRunning 20` sobre 16 hilos: `500,638 s`)
- **Archivo y número de línea:** `tests/ArquitecturaBase.ArchitectureTests/Support/CallSites.cs:340-362, 700-703`
- **Evidencia concreta:**
  - `AGENTS.md` exige correr `ArchitectureTests` **en cada corte y al terminar cada tarea**.
  - En la medición real, `Domain.UnitTests` (1.784 tests) tardó **`1,79 s`** y `Application.UnitTests` (7.629 tests) tardó **`14,01 s`**, pero `ArchitectureTests` (284 casos en proceso) tardó **`500,64 s`**, con tests individuales como `TransactionBoundaryTests` (`6 min 22 s`), `IdentityBoundaryTests` (`5 min 15 s`), `BackgroundPollingTests` (`4 min 23 s`) y `SynchronousPersistenceCallTests` (`4 min 05 s`).
  - Causa raíz doble en `CallSites.cs`:
    1. `Open<T>` (`lines 353-362`) instancia un `DefaultAssemblyResolver` nuevo y parsea desde disco `ModuleDefinition.ReadModule(assembly.Location)` **en cada invocación** de `Calls`, `ExecutedCalls`, `ExecutedCallsThatCanReach`, `Literals`, `TypeUses`, etc. (decenas de veces por corrida).
    2. `IsEmittedByGenerator` (`lines 700-703`) sólo filtra `[GeneratedCodeAttribute]`, atributo que las 182 migraciones EF (`631.355` líneas netas en `Migrations/*.Designer.cs` + `ApplicationDbContextModelSnapshot`, 5× más grandes que todo `src/`!) **no llevan** (usan `[Migration]` y `[DbContext]`). Por ello, Mono.Cecil recorre y resuelve millones de instrucciones IL de `BuildTargetModel` una y otra vez.
- **Escenario reproducible:** Ejecutar `ArquitecturaBase.ArchitectureTests.exe -longRunning 20` y observar los tiempos por método.
- **Impacto real:** Penaliza severamente el ciclo TDD y satura los 16 hilos de CPU durante >8 minutos en el carril compartido por varias sesiones.
- **Contraprueba realizada:** Las migraciones ya tienen su propio guardia dedicado (`MigrationSqlPortabilityTests` y `MigrationCoexistenceTests`); ningún guardia de `OperationLog`, `UnitOfWork`, `RedisCache` o `IdentityBoundary` busca violaciones dentro de los `BuildTargetModel` autogenerados de `Migrations/*.Designer.cs`.
- **Solución mínima recomendada:** Cachear en memoria por `Assembly` una representación inmutable pre-indexada de tipos, métodos e instrucciones IL en `CallSites` (leída una sola vez por ensamblado durante la corrida del proceso de tests) y excluir los métodos `BuildTargetModel` de subclases de `Migration` / `ModelSnapshot` en `CallSites` (manteniéndolos intactos en `MigrationSqlPortabilityTests`). Cómo medir la mejora: comparar el tiempo total de `ArchitectureTests` antes (`500,6 s`) y después (objetivo `< 15–25 s`).
- **Esfuerzo estimado:** Medio (3–5 h).
- **Riesgo de la modificación:** Bajo (verificar con los `*Controls.cs` existentes que todos los controles negativos sigan fallando exactamente igual).
- **Prueba de aceptación:** Todos los `*Controls.cs` y los `284+` tests de `ArchitectureTests` pasan con idéntica cobertura semántica en menos de `30 s`.

---

#### `AG-27` — Contaminación de código de test en `src/features/users/testData.ts`, falta de aislamiento de `QueryClient` en `renderRouteWithProviders` y mocks sin `httpCohort`

- **Identificador único:** `AG-27`
- **Módulo y capa:** Frontend · `features/users/testData.ts`, `src/test/utils/renderWithProviders.tsx`, `src/test/setup.ts` y tests de features recientes
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/features/users/testData.ts:1-60`, `src/test/utils/renderWithProviders.tsx:12-58`, `src/test/setup.ts:34-40` (vs `src/test/AGENTS.md:8`)
- **Evidencia concreta:**
  1. `src/features/users/testData.ts` está dentro de la carpeta productiva `src/features/users/` sin sufijo `.test.ts` (incluido en `tsconfig.app.json`) e importa `msw` (`devDependency`) y `@/test/mocks/handlers` (sólo `tree-shaking` de Rollup evita que termine en el bundle de producción, pero cualquier import accidental desde una página lo arrastraría).
  2. Contrario a lo que afirma `src/test/AGENTS.md:8` (*"cada render aísla su QueryClient y no reintenta"*), `renderRouteWithProviders` (`lines 39-58`) y `renderInRouterWithProviders` (`lines 31-35`) montan `<AppProviders>` directo usando el **`queryClient` singleton global**, que sí reintenta 3 veces con backoff ante errores de red; e incluso en `renderWithProviders` (`lines 18-22`), `<AppAuthProvider>` y `<SystemTheme>` quedan fuera del `QueryClientProvider` de prueba. Además, `setup.ts` no resetea `resetLiveNoticesForTest()` ni `supportContext`.
  3. Varios tests de módulos recientes (`CleanupSettingsPage.test.tsx`, specs de `mcp`, `external-databases` y `helpdesk`) arman respuestas JSON a mano con `vi.spyOn(globalThis, "fetch")` en lugar de MSW + `httpCohort` (`readExportedJson`), lo que permitió derivas como `Revision` duplicado o errores de campo no mapeados.
- **Escenario reproducible:** Simular un `HttpResponse.error()` en un test que usa `renderRouteWithProviders`: TanStack Query ejecuta 3 intentos con esperas reales de segundos en lugar de fallar en el acto.
- **Impacto real:** Tests más lentos y acoplados por estado global compartido, riesgo de arrastrar `msw` al build y menor detección temprana de cambios de contrato DTO.
- **Contraprueba realizada:** Se leyó `src/app/providers.tsx` y `src/test/utils/renderWithProviders.tsx:1-58` completos confirmando el uso del singleton `queryClient`.
- **Solución mínima recomendada:** Mover `src/features/users/testData.ts` a `src/test/mocks/` (o renombrar como helper bajo `src/test/`); permitir inyectar `client?: QueryClient` en `AppProviders` y crear un `QueryClient` con `retry: false` en los tres helpers de `renderWithProviders.tsx`; agregar `resetLiveNoticesForTest()` y `resetSupportContext()` en `src/test/setup.ts`; y migrar gradualmente los mocks manuales de `fetch` a `httpCohort`.
- **Esfuerzo estimado:** Medio (4–5 h).
- **Riesgo de la modificación:** Bajo (al desactivar `retry` en `renderRouteWithProviders`, revisar si algún test existente dependía implícitamente del reintento automático de red).
- **Prueba de aceptación:** `tsconfig.app.json` compila con prohibición en `featureDependencies.test.ts` de que archivos productivos importen `@/test/*` o `"msw"`, y un test con `renderRouteWithProviders` ante `HttpResponse.error()` realiza exactamente 1 petición sin reintentos.

---

#### `AG-28` — Duplicación transversal en backend: 4 anillos criptográficos AES-GCM/HKDF (3 sin health check), 3 filtros anti-SSRF divergentes y boilerplate de rondas durables

- **Identificador único:** `AG-28`
- **Módulo y capa:** Backend · `Infrastructure` y `Application` transversal en `ArtificialIntelligence`, `Arca`, `ExternalDatabases`, `Mcp`, `Emails`, `BusinessForms`, `WhatsApp` y `Helpdesk`
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `AiKeyRing.cs` / `AiKeyRingControls.cs`, `ArcaKeyRing.cs`, `ExternalDatabasesKeyRing.cs`, `McpKeyRing.cs`; `PublicDestinationHandler.cs`, `McpAddressPolicy.cs`, `ExternalDatabaseTargetPolicy.cs`; `*RoundService.cs` en `Emails`, `Arca`, `BusinessForms`, `Helpdesk` y `WhatsApp`
- **Evidencia concreta:**
  1. **4 KeyRings AES-GCM/HKDF casi idénticos:** `ExternalDatabasesSecretProtectionOptions` y `McpSecretProtectionOptions` son clones literales, pero **únicamente `ArtificialIntelligence` registra `AiKeyRingControls` / `AiKeyRingHealthCheck`**. Si una instancia arranca con clave inválida o faltante para `Arca`, `ExternalDatabases` o `Mcp`, `/health` responde `Healthy` y el fallo recién estalla al descifrar en caliente.
  2. **3 políticas anti-SSRF divergentes:** `PublicDestinationHandler` (IA, madura y probada), `McpAddressPolicy` (MCP, sin `.MapToIPv4()`, sin `PooledConnectionLifetime` y con 0 tests) y `ExternalDatabaseTargetPolicy` (SQL, con el bypass crítico de `AG-03`).
  3. **Coordinadores de rondas con lease/reprogramación repetidos:** la mecánica de drenar pendientes + calcular `nextDueAt - now` (con umbral de 2 s vs `FallbackRetryDelay` de 30 s) se copió entre módulos sin pieza técnica común, propiciando que `Arca` y `Helpdesk` introdujeran cada uno su propio bucle infinito de 30 s (`AG-09`).
- **Escenario reproducible:** Comparar `ExternalDatabasesKeyRing.cs` con `McpKeyRing.cs` y verificar en `/health` que sólo IA reporta estado del anillo de secretos.
- **Impacto real:** Cada mejora de seguridad (como desmapear IPv4-en-IPv6, validar claves al arranque/health o evitar busy-loops de 30 s) se aplicó en un módulo y quedó ausente en sus hermanos.
- **Contraprueba realizada:** Se respetó la regla de independencia de módulos (`Modules/<A>` no puede referenciar `Modules/<B>`): estas primitivas técnicas genéricas (cifrado de secretos con rotación de keyring y clasificación de IPs públicas/privadas/loopback) no contienen conceptos de ningún módulo opcional y pertenecen naturalmente a componentes técnicos del núcleo (`Infrastructure/Security` o `Infrastructure/Networking`), consumidos opcionalmente por cada módulo sin que el núcleo nombre a ningún módulo.
- **Solución mínima recomendada:** Extraer al núcleo técnico: (1) una primitiva genérica `SecretKeyRing` + `KeyRingHealthCheck` parametrizada por propósito HKDF y sección de opciones (conservando propósitos criptográficos idénticos para compatibilidad 100 % con datos ya cifrados); y (2) un clasificador único `NetworkAddressSafety` reutilizado por HTTP saliente (IA/MCP) y SQL saliente (Bases Externas). *(Para las rondas durables, coordinar con el WIP de RabbitMQ/`PassiveHangfireServer` sin crear abstracciones paralelas).*
- **Esfuerzo estimado:** Medio-Alto (6–8 h).
- **Riesgo de la modificación:** Medio en KeyRing si se alterara el string de contexto HKDF (debe mantenerse **exactamente igual** por módulo, verificado con vectores de cifrado fijos preexistentes).
- **Prueba de aceptación:** Tests con ciphertexts generados por las 4 clases actuales descifrados exitosamente por la primitiva unificada, `/health` degradando ante anillo ilegible en los 4 módulos y suite única exhaustiva de `NetworkAddressSafety`.

---

#### `AG-29` — Brechas de defensa en profundidad y defectos en arneses (`SignInCodeIssuer` con cuentas borradas, cookie `helpdesk-playback`, `InspectServerCertificateHttpRequest`, `pre-push`, `carril.ps1` y `runner.mjs`)

- **Identificador único:** `AG-29`
- **Módulo y capa:** Backend · `Application/Services/Auth`, `Modules/{Helpdesk,ExternalDatabases}` y `harnesses/{git-hooks,carril,documentation}`
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Media
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/ArquitecturaBase.Application/Services/Auth/SignInCodeIssuer.cs:37-41, 58-69`, `Infrastructure/Modules/Helpdesk/Playback/HelpdeskPlaybackCookieProtector.cs:15-36` (`HelpdeskPlaybackAuthenticationHandler.cs:34-38`), `Api/Modules/ExternalDatabases/Contracts/InspectServerCertificateHttpRequest.cs:4`, `Domain/Modules/ExternalDatabases/ExternalDatabaseServerCertificate.cs:65`, `harnesses/git-hooks/pre-push:68-102`, `harnesses/carril/carril.ps1:51-65` y `harnesses/documentation/runner.mjs:90-91`
- **Evidencia concreta:**
  1. `SignInCodeIssuer.cs:37-41` no consulta `users.ExistsDeletedByEmailAsync(email)`: en modo `RegistrationMode.Open` (o para `Seed:AdminEmail` borrado en `InviteOnly`), envía el correo real con los 6 dígitos y gasta cuota diaria para luego rechazar recién en `POST /account/login-code/verify` con `403 Auth.Account.Disabled`.
  2. La cookie `helpdesk-playback` (`10 min`) no ata un identificador de sesión/usuario revocable al cerrar sesión: en un navegador compartido, tras logout la URL directa de captura sigue autorizando la reproducción hasta vencer los 10 minutos.
  3. `InspectServerCertificateHttpRequest(string Content)` no sobrescribe `ToString()` (si alguien pega por error un PEM con clave privada, un log del contrato volcaría el contenido), y `ExternalDatabaseServerCertificate.Read` (`line 65`) asume que `file[0] == 0x30` es siempre ASN.1 DER aunque `0x30` es el carácter ASCII `'0'`.
  4. En `harnesses/`: `git-hooks/pre-push:68-102` no inspecciona el mensaje de objetos de tags anotados sobre commits ya remotos (filtrando términos prohibidos); `carril.ps1:51-65` sólo suma CPU de hijos vivos en el instante del muestreo de 60 s (pudiendo matar con código `125` esperas legítimas en `dockerd`); y `documentation/runner.mjs:90-91` con `-Checks full` lanza `dotnet test` / `npm test` sin pasar por `carril.ps1`.
- **Escenario reproducible:** Borrar lógicamente un usuario, poner `RegistrationMode = Open`, pedir código en `POST /account/login-code`: sale el correo y al verificarlo da `403`; o pushear un tag anotado con un término prohibido sobre `HEAD` ya pusheado.
- **Impacto real:** Consumo innecesario de cuota y confusión al usuario borrado, ventana residual de 10 min en reproducción de capturas tras logout y huecos operativos en los arneses del repositorio.
- **Contraprueba realizada:** Se comprobó que en `SignInCodeIssuer` cortar o silenciar cuentas borradas en `Open` (devolviendo `403 Auth.Account.Disabled` igual que para `IsActive == false` en `line 40`) es consistente con la política ya expuesta para cuentas desactivadas.
- **Solución mínima recomendada:** Chequear `ExistsDeletedByEmailAsync` en `SignInCodeIssuer`; ligar `SessionId`/`SecurityStamp` o limpiar cookies `helpdesk-playback` en `/connect/logout`; sobrescribir `ToString()` en `InspectServerCertificateHttpRequest` y buscar `-----BEGIN` antes de asumir DER; inspeccionar objetos `tag` en `pre-push` y enrutar `runner.mjs -Checks full` por `carril.ps1`.
- **Esfuerzo estimado:** Medio (4–5 h).
- **Riesgo de la modificación:** Bajo.
- **Prueba de aceptación:** Tests unitarios para `SignInCodeIssuer` (cuenta borrada no encola email), `HelpdeskPlayback`, `ExternalDatabaseServerCertificate` (PEM con preámbulo `'0'`) y `ClientTermsPrePushHookTests` (tag anotado bloqueado).

---

### 7.4 Gravedad Baja (`AG-30` a `AG-34`)

#### `AG-30` — Endpoints HTTP y código productivo muerto confirmado en el backend (con su contraparte en clientes API del frontend)

- **Identificador único:** `AG-30`
- **Módulo y capa:** Backend (`Api`, `Application`, `Domain`, `Infrastructure` en Núcleo, `BusinessForms`, `WhatsApp`, `Arca`, `ExternalDatabases`) y clientes HTTP asociados del Frontend
- **Categoría:** Oportunidad de simplificación
- **Gravedad:** Baja
- **Nivel de confianza:** Alta (verificado contrastando DI, reflexión, tests, contratos exportados y consumidores en `ArquitecturaBaseFront`)
- **Archivo y número de línea:**
  1. `GET /api/forms/definitions/facets`: `FormDefinitionsController.cs` (`Facets`), `IFormDraftService.GetFacetsAsync`, `IFormDraftReader.CountFacetsAsync` + `src/features/business-forms/api/forms.ts:23-25` (`fetchFormFacets`) — `0` llamadores desde que FO1-A quitó conteos en filtros (2026-11-22).
  2. `GET /api/roles`: `RolesController.cs` (`List`), `IRoleService.GetRolesAsync`, `IRoleReader.ListAllRolesAsync` + `src/shared/api/roles.ts:40-42` (`fetchRoles`) — `0` llamadores desde que EC-2 migró selectores a `GET /api/roles/options` y la tabla a `/api/roles/paged`.
  3. `GET /api/settings/jobs/{jobId}` y `PUT /api/settings/jobs/{jobId}`: `ScheduledJobsSettingsController.cs:41-57` — `0` consumidores en el frontend (que usa `GET/PUT /api/settings/jobs` y `POST .../run`).
  4. `ILoginAuditRepository.FindLastSuccessAtUtcAsync` / `LoginAuditRepository.cs:11-16` — `0` llamadores desde EC-1 (`UserReader.FindProfileProjectionAsync`).
  5. `SystemSettings.SetRegistrationMode`, `SetDefaultCulture`, `SetDefaultPageSize`, `SetDefaultTimeZoneId` (`SystemSettings.cs:107-142`) y propiedades/enums legados `CleanupMode`/`CleanupFrequency` (`SystemSettings.cs:72-73`, `PrivateFileCleanupMode.cs`, `PrivateFileCleanupFrequency.cs`).
  6. Remanentes de `LoginLink` post-B4 (`2026-11-16`): `LoginLink.Issue`, `Lifetime`, `IsActive` (`LoginLink.cs:14, 22-28, 38-54`) y consultas SQL en vivo `LoginLinkRepository.ListPendingForUserAsync` invocadas en cada baja/cambio de teléfono (`AccountAccessRevoker.cs:38`, `PhoneNumberLinker.cs:74`) sobre una funcionalidad retirada hace meses *(conservando tabla, purga de retención, `LoginMethod.WhatsAppLink` para auditoría histórica y el lock `AdvisoryLockKeys.LoginLink` renombrado semánticamente en código)*.
  7. Constructor en memoria y `ReadAllAsync` de `EmailQueue.cs:18-23, 75-76`; `WhatsAppMessageRetentionOptions.cs` + registro DI (`WhatsAppInfrastructureRegistration.cs:259`) + constructor secundario e `IDisposable` vacío en `WhatsAppMessageRetentionService.cs:16, 32-39, 98-100` + `WhatsAppChatService.ToResponse` (`:127-128`); `ArcaCertificateNoticeOptions.cs:7-13` (`ArcaInfrastructureRegistration.cs:68-69`); y `ExternalDatabaseConnection.ReadOnlyVerificationLifetime` / `IsReadableAt` (`ExternalDatabaseConnection.cs:10, 105-107`).
- **Escenario reproducible:** Buscar referencias en ambos repositorios y en `ExplicitRouteInventoryTests` / reflexión: las piezas listadas sólo son referenciadas por sus propios tests unitarios o registros DI sin consumidores.
- **Impacto real:** Superficie HTTP expuesta innecesariamente (4 rutas autenticadas con sus queries SQL, validadores y tests), consultas SQL superfluas a `"LoginLinks"` en operaciones de usuarios y opciones `ValidateOnStart` que engañan al operador haciéndole creer que configuran intervalos reales (`ArcaCertificateNoticeOptions`, `WhatsAppMessageRetentionOptions`).
- **Contraprueba realizada:** Se descartó explícitamente borrar piezas con uso indirecto o de etapas planificadas (`IFormReceivedDocumentChannelService` exigida por `TransactionBoundaryTests`, etapas E1–E5 de carga conversacional de `docs/plans/formularios/README.md`, y columnas `CleanupMode`/`CleanupFrequency` en BD hasta cumplir ventana de convivencia N/N-1 de `MigrationCoexistenceTests`).
- **Solución mínima recomendada:** Retirar las 4 rutas HTTP sin consumidores (aplicando ADR 0005, ya que el único consumidor es este SPA hermano) junto con sus métodos de servicio/lector y funciones `fetchFormFacets`/`fetchRoles`, eliminar los métodos/opciones muertos confirmados y retirar las lecturas activas a `LoginLinkRepository.ListPendingForUserAsync` (agendando en migración posterior el drop de columnas/tabla legadas respetando convivencia de 2 versiones).
- **Esfuerzo estimado:** Medio (4–6 h).
- **Riesgo de la modificación:** Bajo (respetar `MigrationCoexistenceTests` no eliminando columnas de BD en el mismo despliegue en que dejan de mapearse).
- **Prueba de aceptación:** Compilación limpia (`0` warnings), `ArchitectureTests`, `UnitTests`, `Api.IntegrationTests` y `tsc`/`vitest` del frontend en verde con el inventario de rutas actualizado.

---

#### `AG-31` — Componentes, exports y ~124 claves i18n huérfanas en el frontend, más retención de `11.969` líneas en `design-lab/` contraria a `AGENTS.md`

- **Identificador único:** `AG-31`
- **Módulo y capa:** Frontend · `src/shared/ui`, `src/features/*`, `src/locales/{es,en}` y `design-lab/`
- **Categoría:** Oportunidad de simplificación
- **Gravedad:** Baja
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/shared/ui/TableSectionToggle.tsx:1-58`, `src/shared/ui/switch.tsx:1-31`, `src/shared/ui/table.tsx:31, 79, 108-115`, `src/shared/ui/dropdown-menu.tsx:76-256`, `src/shared/hooks/useUnsavedChangesGuard.ts:86`, `src/features/business-forms/hooks/useResponseQueries.ts:207-219` (`useResponseCount`), `src/features/profile/api/whatsappChat.ts:19` (`whatsAppChatQueryKeyRoot`), `src/shared/lib/screenRecording.ts:220` (`setScreenRecordingPreview`), `src/features/{users,roles,profile}/errors.ts` (rama `if (error.isNetworkError)` duplicada), `src/locales/{es,en}/*.json` y `design-lab/**` (`src/test/visual/server.mjs:23`, `vite.config.ts:56`)
- **Evidencia concreta:**
  1. `TableSectionToggle.tsx` y `switch.tsx` tienen **`0` imports** en todo `src/` y tests (ni siquiera en `Catalog.tsx`). `useResponseCount`, `whatsAppChatQueryKeyRoot`, `setScreenRecordingPreview`, `UnsavedChangesBlocker`, `TableFooter`/`TableCaption` y 8 subcomponentes de `dropdown-menu.tsx` tampoco tienen ningún consumidor.
  2. Existen ~124 claves hoja en `src/locales/{es,en}/*.json` sin referencias estáticas ni dinámicas en `src/` (por ejemplo `common:treeList.*` de un componente eliminado, `common:navigation.settings{Language,TimeZone,Lists,Registration}` previas a `settingsGeneral` y claves legadas de mapa en `businessInformation.json`).
  3. `design-lab/` acumula `117` archivos (`11.969` líneas netas) de comparativas cerradas de octubre de 2026 (`history/home-assistant-*`), variantes descartadas (`home-assistant/`, `whatsapp-chat/libraries/` con Syncfusion/Chatscope) y propuestas ya promovidas a producción (`AiConnectionProposal.tsx` con namespace inexistente `"llmProposal"`, `BusinessInformationProposal.tsx`), mutando `navigationLinks.push(...)` y **recompilándose en cada corrida de Playwright** (`server.mjs:23`), en contradicción directa con `AGENTS.md:32` (*"Al promover una variante, integrá solo la elegida y eliminá el selector, el arnés y las descartadas"*).
- **Escenario reproducible:** Ejecutar `npm run test:visual` y observar cómo `server.mjs:23` compila `design-lab/whatsapp-chat/index.html`; o buscar consumidores de `TableSectionToggle` y `switch.tsx`.
- **Impacto real:** Ruido de mantenimiento, sobrecosto en builds visuales y traducciones muertas que hay que seguir manteniendo en paridad `es`/`en`.
- **Contraprueba realizada:** Se descartó borrar `NativeSelect.tsx`, `Can.tsx`, `formErrors.ts`, `App.tsx` y los paquetes `@fontsource-variable/*` porque todos tienen consumidores reales verificados (§9). Para las claves i18n, se contrastaron prefijos dinámicos (`t(\`...\${var}\`)`) antes de clasificar cualquier clave como huérfana.
- **Solución mínima recomendada:** Eliminar `TableSectionToggle.tsx`, `switch.tsx` y los exports muertos; depurar las claves i18n huérfanas confirmadas (añadiendo un test de claves sin uso con lista explícita de prefijos dinámicos en `parity.test.ts`); y retirar de `design-lab/` todo el historial cerrado y las variantes ya promovidas o descartadas, agregando `"design-lab/**"` a `test.exclude` en `vite.config.ts:56`.
- **Esfuerzo estimado:** Medio (4–5 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** `tsc -b`, `npm run lint`, `vitest run` y el build de `npm run test:visual` pasan limpios y en menor tiempo.

---

#### `AG-32` — Archivos y componentes sobredimensionados con múltiples responsabilidades acopladas en frontend y backend

- **Identificador único:** `AG-32`
- **Módulo y capa:** Frontend (`Sidebar.tsx`, `liveNotices.ts`, `CatalogEditorPage.tsx`, `FormBuilderPage.tsx`, `ResponseEditContent.tsx`, `AiAssistantPage.tsx`) y Backend (`WhatsAppInboundProcessor.cs`, `FormRecordSubmissionValidator.cs`)
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Baja
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/layouts/components/Sidebar.tsx:1-949`, `src/shared/api/liveNotices.ts:1-638`, `src/features/business-forms/pages/CatalogEditorPage.tsx:1-742`, `FormBuilderPage.tsx:1-684`, `ResponseEditContent.tsx:1-605`, `src/features/artificial-intelligence/pages/AiAssistantPage.tsx:1-572`, `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/Inbound/WhatsAppInboundProcessor.cs:1-503` y `Modules/BusinessForms/Validation/FormRecordSubmissionValidator.cs:1-455`
- **Evidencia concreta:**
  - `Sidebar.tsx` (`949` líneas, `214` decisiones) mezcla el caparazón general de navegación con lógica de dominio exclusiva de Formularios (árbol de carpetas/subcarpetas, menús contextuales, posicionamiento geométrico del segundo panel y contadores diarios), acoplamiento que causó directamente los defectos de `AG-11`.
  - `liveNotices.ts` (`638` líneas) mantiene `14` variables mutables globales a nivel módulo mezclando parser SSE, transporte HTTP con refresh `401`/backoff `429`, diferimiento por visibilidad y hooks React, lo que originó la fuga de estado tras logout de `AG-12`.
  - `AiAssistantPage.tsx`, `CatalogEditorPage.tsx` y `FormBuilderPage.tsx` combinan orquestación de rutas/guardas, múltiples diálogos, mutaciones con manejo `409`/`429` y renderizado detallado en un solo archivo.
- **Escenario reproducible:** Tocar cualquier regla de carpetas o contadores de Formularios exige editar el componente global `Sidebar.tsx` compartido por toda la aplicación.
- **Impacto real:** Mayor probabilidad de regresiones cruzadas (como `AG-11` y `AG-12`) y dificultad para probar piezas en aislamiento sin montar toda la pantalla.
- **Contraprueba realizada:** No se propone partir archivos por métricas arbitrarias de líneas (por ejemplo, `OpenAiResponsesClient.cs` de 448 líneas es cohesivo en un único protocolo externo y no conviene fragmentarlo); sólo se señalan los archivos donde conviven responsabilidades con distintos motivos de cambio (SRP).
- **Solución mínima recomendada:** Extraer de `Sidebar.tsx` el panel secundario y árbol de carpetas de Formularios (`FormsSidebarPanel.tsx` / `FolderTree.tsx`); separar en `liveNotices.ts` el parser puro de framing SSE (`sseParser.ts`) de una clase/instancia `LiveNoticeSession` ligada al ciclo de vida de la sesión autenticada; y extraer hooks de estado de borrador/adjuntos en `AiAssistantPage` (`useAssistantComposerState`).
- **Esfuerzo estimado:** Medio-Alto (8–10 h, exclusivamente después de cubrir con tests los bugs funcionales).
- **Riesgo de la modificación:** Medio si se mezcla con cambios de comportamiento (debe ejecutarse como refactorización pura en etapa separada).
- **Prueba de aceptación:** Suite unitaria y escenas visuales de `Sidebar`, `liveNotices` y `AiAssistantPage` intactas en verde sin cambios de comportamiento observable.

---

#### `AG-33` — Duplicación local evitable en utilidades de UI, selectores responsive, mapeo de errores de módulos y tests de arquitectura del frontend

- **Identificador único:** `AG-33`
- **Módulo y capa:** Frontend · `src/shared`, `src/layouts`, `src/features/{mcp,external-databases}` y `src/test/architecture`
- **Categoría:** Oportunidad de simplificación
- **Gravedad:** Baja
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `src/layouts/components/ScreenRecordingBar.tsx:8-13` vs `src/shared/ui/FileChoice.tsx:63-68`; `src/shared/ui/SearchInput.tsx:36-44` vs `src/shared/hooks/useSettledValue.ts:5-11`; `src/app/FormOverviewCount.tsx:1-14` vs `src/app/ReceivedDocumentsCount.tsx:1-16`; `src/features/mcp/*` vs `src/features/external-databases/*` (`saveProblem`); media queries en `Picker.tsx:167`, `SidePanelFrame.tsx:66`, `FormLocationContactZone.tsx:26`, `Sidebar.tsx:491`; y helpers de escaneo en `src/test/architecture/{featureDependencies,designArchitecture,noPollingQueries,pickerPagination}.test.ts`
- **Evidencia concreta:**
  - Dos formateadores `m:ss` de duración con distinto redondeo (`Math.floor` en `ScreenRecordingBar` vs `Math.round` en `FileChoice`, que en `59.6 s` produce `"0:60"`!).
  - `SearchInput` reimplementa manualmente con bug de dependencias (`AG-25`) el debounce que ya resuelve `useSettledValue`.
  - Tres sintaxis distintas para los mismos breakpoints móviles (`"(width < 640px)"`, `"(max-width: 639px)"`, `"(max-width: 767px)"`).
  - Cuatro copias de `sourceFiles` / `productionFiles` en `src/test/architecture/*.test.ts` (divergencia que facilitó que cada test escaneara un subconjunto distinto de carpetas en `AG-17`).
- **Escenario reproducible:** Pasar `duration = 59.6` segundos a `FileChoice`: `Math.round(59.6) = 60` segundos si se calcula sobre el resto o cambio de minuto inconsistente respecto de `ScreenRecordingBar`.
- **Impacto real:** Pequeñas inconsistencias de comportamiento y divergencia entre reglas de arquitectura.
- **Contraprueba realizada:** Se mantuvo separado lo que pertenece a dominios independientes (`Mcp` vs `ExternalDatabases` no deben importarse entre sí, pero sí pueden usar un helper genérico de errores `ProblemDetails` en `src/shared/api/errorFeedback.ts`).
- **Solución mínima recomendada:** Unificar `formatDurationClock` (`Math.floor`) en `src/shared/lib/`, reutilizar `useSettledValue` en `SearchInput`, exportar constantes `MOBILE_SM_QUERY` / `MOBILE_MD_QUERY` desde `useMediaQuery.ts`, y extraer `src/test/architecture/sourceFiles.ts`.
- **Esfuerzo estimado:** Bajo (2–3 h).
- **Riesgo de la modificación:** Muy bajo.
- **Prueba de aceptación:** Tests unitarios de `formatDurationClock` (incluyendo `59.6 s -> "0:59"` y `60 s -> "1:00"`), `SearchInput` y `src/test/architecture` en verde.

---

#### `AG-34` — Desactualizaciones puntuales en documentación arquitectónica, funcional y guía de retiro de WhatsApp

- **Identificador único:** `AG-34`
- **Módulo y capa:** Backend y Frontend · `docs/` y comentarios de código
- **Categoría:** Deuda de mantenimiento
- **Gravedad:** Baja
- **Nivel de confianza:** Alta
- **Archivo y número de línea:** `docs/guides/quitar-whatsapp.md`, `AGENTS.md:5`, `docs/architecture/backend.md:47`, `docs/features/administracion.md:127`, `src/ArquitecturaBase.Application/ArquitecturaBase.Application.csproj:26-27`, `../ArquitecturaBaseFront/docs/guides/estandar-visual.md:34`, `../ArquitecturaBaseFront/src/features/roles/pages/RolesPage.tsx:32` y `../ArquitecturaBaseFront/src/test/AGENTS.md:8`
- **Evidencia concreta:**
  1. `docs/guides/quitar-whatsapp.md` enumera **11 tablas** de WhatsApp en lugar de las **13 reales** (faltan `WhatsAppSettings` y `WhatsAppConversationalLoads`) y no tiene un test automático equivalente a `FormRemovalGuideTests` ni `HelpdeskRemovalGuideTests`: seguir la guía al pie de la letra dejaría 2 tablas huérfanas o fallaría al retirar el módulo.
  2. `AGENTS.md:5` y `docs/architecture/backend.md:47` enumeran sólo 5 módulos opcionales (`WhatsApp, BusinessForms, IA, ARCA y Helpdesk`), omitiendo `ExternalDatabases` y `Mcp`.
  3. `docs/features/administracion.md:127` y el comentario de `RolesPage.tsx:32` siguen describiendo `GET /api/roles` como vigente para selectores; `estandar-visual.md:34` lista `TableSectionToggle` (huérfano); `ArquitecturaBase.Application.csproj:26-27` justifica `InternalsVisibleTo` nombrando `LoginLinkIssuer` (ya eliminado); y `src/test/AGENTS.md:8` afirma que `renderRouteWithProviders` aísla `QueryClient` sin reintentos cuando hoy no lo hace (`AG-27`).
- **Escenario reproducible:** Contrastar la lista de tablas en `Infrastructure/Modules/WhatsApp/Persistence/Configurations/*.cs` (13 entidades) contra `docs/guides/quitar-whatsapp.md` (11 tablas).
- **Impacto real:** Instrucciones incompletas para retirar `WhatsApp` en instalaciones derivadas y desorientación para desarrolladores y agentes que leen los documentos canónicos.
- **Contraprueba realizada:** Se verificó que `FormRemovalGuideTests` y `HelpdeskRemovalGuideTests` sí existen en `ArchitectureTests/Modules/`, confirmando la brecha específica en `WhatsApp`, `Arca`, `ArtificialIntelligence`, `ExternalDatabases` y `Mcp`.
- **Solución mínima recomendada:** Actualizar `quitar-whatsapp.md` con las 13 tablas reales (y añadir verificación de paridad de tablas del módulo en `ArchitectureTests`), incluir `ExternalDatabases` y `Mcp` en `AGENTS.md` y `backend.md`, y alinear las 4 referencias obsoletas restantes.
- **Esfuerzo estimado:** Bajo (2 h).
- **Riesgo de la modificación:** Nulo.
- **Prueba de aceptación:** El auditor documental (`harnesses/documentation/runner.mjs`) y un test de paridad de tablas en `quitar-whatsapp.md` pasan en verde.

---

## 8. Problemas transversales

Más allá de los módulos individuales, nueve patrones transversales explican la mayoría de los hallazgos:

1. **Brecha de madurez en los módulos e integraciones más recientes (`Mcp`, `ExternalDatabases`, `ScheduledJobsSettings`):** mientras el núcleo histórico, `ArtificialIntelligence`, `BusinessForms` y `WhatsApp` pasaron por rondas intensas de endurecimiento, `Mcp` y `ExternalDatabases` entraron con `0` archivos en `Application.UnitTests`, sin `OperationLog`, sin health check de KeyRing y con políticas anti-SSRF incompletas o no ejecutadas en tests (`AG-03`, `AG-05`, `AG-17`, `AG-19`, `AG-28`).
2. **Puntos ciegos en guardias automáticas (`ArchitectureTests` y `src/test/architecture`):** cuando una regla automática tiene un filtro de namespace o carpeta demasiado estrecho (`BoundedReaderQueryTests` sin `ModuleNamespaces.Canonical`, `designArchitecture` sólo en `src/features/**`, `featureDependencies` con `return` en `layouts`), las violaciones se acumulan justo fuera del foco del detector (`AG-17`).
3. **Resolución heterogénea de conflictos `409 RevisionConflict` en el frontend:** coexistencia de tres comportamientos incompatibles en una misma aplicación —merge limpio de campos no tocados (`CleanupSettingsPage`), sobrescritura silenciosa de cambios ajenos (`AppearancePage`, `Mcp*`, `ExternalDatabaseDialog`) y destrucción del borrador (`FormPdfDesignPage`, `CertificateNoticeDialog`) (`AG-14`).
4. **Adopción incompleta del contrato único de mensajes y SO60-A (`2026-09-30-unificacion-mensajes.md`):** pantallas con `errorOwner: "local"` que olvidan notificar o ofrecer recuperación, y errores `5xx` emitidos como `warning` o con `traceId` en `description` que desactivan accidentalmente el botón «Reportar el problema» (`AG-24`).
5. **Dependencia frágil de estado inicial auxiliar en hooks de listado:** acoplar `usePagination(..., waitingForDefault)` a `presentation.data === undefined` en vez de `presentation.isPending` multiplicó un mismo deadlock potencial en 10 pantallas (`AG-10`), igual que separar `search` de `useFilters.clear()` rompió «Limpiar filtros» en 3 pantallas (`AG-13`).
6. **Singletons mutables de módulo en el frontend sin gancho unificado de cierre de sesión:** `queryClient.clear()` y `resetScreenRecording()` se limpian al salir, pero `liveNotices` y `supportContext` quedaron con estado mutable a nivel módulo sin reset en logout (`AG-12`, `AG-32`).
7. **Validación asimétrica de cadenas y caracteres de control en el backend:** `StorableText` existe, pero no se aplica de forma uniforme en `Email` ni en todos los validadores FluentValidation del núcleo, dejando pasar `\u0000` hacia PostgreSQL (`AG-07`), del mismo modo que la validación IANA de zona horaria se aplicó en `SystemSettings` pero no en `Profile` (`AG-16`).
8. **Primitivas técnicas copiadas por módulo en lugar de vivir como infraestructura agnóstica en el núcleo:** anillos AES-GCM/HKDF, filtros anti-SSRF, registros de `RateLimiter` (sin `AddressPartition` IPv6 `/64`) y bucles de rondas con `NextDueAt` (`AG-09`, `AG-22`, `AG-28`).
9. **Locks globales por instalación en procesos de retención y facturación:** `forms:definitions`, `ai-assistant-budget:installation` y `arca-connection:installation` simplifican el razonamiento en baja carga, pero combinados con hidratación de blobs grandes o bucles N+1 dentro de la transacción crean cuellos de botella evitables (`AG-21`).

---

## 9. Falsos positivos descartados y decisiones arquitectónicas deliberadas

Antes de registrar cada hallazgo se siguió la cadena completa de llamadores, validadores, transacciones, índices, configuración DI y ADRs. Se dejaron fuera del listado de defectos los siguientes candidatos investigados y refutados con evidencia:

1. **Supuesta pérdida de avisos SSE en `LiveNoticeHub.Resume` por enviar `ready.last = _nextEventId` antes de drenar `_recent` — DESCARTADO:**
   - *Hipótesis inicial:* al reconectar con `Last-Event-ID: <epoch>.95` habiendo eventos `97` y `99` pendientes y `_nextEventId = 100`, emitir primero `event: ready` con `"last": 100` haría que un corte inmediato avanzara el cursor del cliente a `100` perdiendo `97` y `99`.
   - *Contraprueba:* `LiveNoticesController.ToSseItem` (`LiveNoticesController.cs:67-72`) **no** emite campo SSE `id:` en `event: ready` (sólo en `event: notice`, línea `77`), y en el consumidor real `src/shared/api/liveNotices.ts:478-480` está explícitamente escrito `if (!ready.resumed) { lastEventId = ready.last; }`. Cuando `resumed === true`, el cliente **conserva `lastEventId = 95`** y sólo lo avanza a medida que recibe cada `event: notice`.
2. **Supuesta `FormatException` en cabeceras HTTP de `GooglePlacesClient` y `OpenAiResponsesClient` / `ChatCompletionsModelsClient` — DESCARTADO:**
   - *Hipótesis inicial:* al igual que en `Mcp` (`AG-05`), pasar `ApiKey` a cabeceras HTTP podría lanzar `FormatException` si contiene espacios.
   - *Contraprueba:* `GooglePlacesOptions.cs:5` valida `^[!-~]*$` con `ValidateOnStart`, y `ListAiModelsRequestValidator.cs:19` / `UpdateAiConnectionRequestValidator.cs:28` exigen `c is >= '!' and <= '~'` (prohibiendo `0x20`), por lo que ningún espacio llega jamás al cliente HTTP en esos módulos.
3. **Interfaces `IFormReceivedDocumentChannelService` e `IFormReceivedDocumentRowService` con un solo implementador — DECISIÓN ARQUITECTÓNICA / REGLA DE GUARDIA:**
   - No son sobreingeniería ni código muerto: heredan los puertos del núcleo `IStructuredDocumentChannel` / `IStructuredDocumentRowsChannel` y se reenvían en `BusinessFormsApplicationRegistration` para cumplir `TransactionBoundaryTests` (todo servicio en `Application/Services` que inyecta `IUnitOfWork` debe exponer su interfaz propia en `Interfaces/Services`).
4. **Piezas E1–E5 de carga conversacional en `WhatsApp` y `BusinessForms` (`IStructuredConversationChannel` aún sin registrar en DI hasta E6) — ALCANCE PLANIFICADO VIGENTE:**
   - Explícitamente documentado como despliegue progresivo por etapas en `docs/plans/formularios/README.md`; respetado íntegramente según §1.1.
5. **`src/App.tsx`, `src/shared/ui/NativeSelect.tsx`, `src/auth/Can.tsx`, `src/shared/api/formErrors.ts`, `react-hook-form` y las 6 fuentes `@fontsource-variable/*` — FALSOS HUÉRFANOS DESCARTADOS:**
   - `App.tsx` se importa por default en `src/main.tsx:6`; `NativeSelect.tsx` se usa en `FormPreview.tsx:6` (autorizado en `designArchitecture.test.ts:88`); `Can.tsx` se usa en `UsersPage.tsx:19` y `RolesPage.tsx:9`; `formErrors.ts` y `react-hook-form` se usan en `users/errors.ts` y formularios de código de `auth`; y las 5 tipografías adicionales a `public-sans` se cargan con `import()` dinámico en `src/shared/lib/appearance.ts:11-18` (ME4).
6. **Paquetes `Microsoft.Testing.Extensions.HangDump` y `xunit.v3` en `Directory.Packages.props` — FALSOS PAQUETES SIN USO DESCARTADOS:**
   - No aparecen en los `.csproj` individuales porque se inyectan centralmente desde `tests/Directory.Build.props`.
7. **Fuga de `StreamContent` / `MultipartFormDataContent` en `JiraHelpdeskTicketClient.AttachAsync:190-193` — DESCARTADO:**
   - `using var request` (`line 193`) dispone `request.Content` en cascada y `HelpdeskDispatchService.cs:265` envuelve el `Stream` fuente en `await using`.
8. **`useEffect` sin array de dependencias en `AssistantAgentPage.tsx:107-113` — IMPACTO DE RENDIMIENTO DESCARTADO:**
   - El efecto hace early-return inmediato (`if (!pendingFocus.current) return;`) salvo en el render exacto posterior a un fallo de validación entre pestañas; no toca el DOM al tipear (es a lo sumo un detalle menor de estilo React, no un problema de rendimiento).

---

## 10. Pruebas ejecutadas, resultados y limitaciones de la auditoría

### 10.1 Comprobaciones automáticas ejecutadas (modo solo verificación, bajo el mutex `ArquitecturaBase.Carril`)

| Repositorio / Suite | Comando / Alcance | Resultado medido |
|---|---|---|
| **Backend · Build completo** | `dotnet build ArquitecturaBase.slnx --no-restore` sobre copia aislada `fb4400e72` (`10/10` proyectos: `Domain`, `Application`, `Infrastructure`, `ServiceDefaults`, `Api`, `AppHost` y los 4 proyectos de `tests/`) | **ÉXITO — `0` advertencias, `0` errores** (`TreatWarningsAsErrors=true`) |
| **Backend · `Domain.UnitTests`** | `ArquitecturaBase.Domain.UnitTests.exe` sobre copia aislada | **ÉXITO — `1.784` ejecutados, `1.784` pasados, `0` fallidos, `0` omitidos (`1,791 s`)** |
| **Backend · `Application.UnitTests`** | `ArquitecturaBase.Application.UnitTests.exe` sobre copia aislada | **ÉXITO — `7.629` ejecutados, `7.629` pasados, `0` fallidos, `0` omitidos (`14,007 s`)** |
| **Backend · `ArchitectureTests` (en proceso)** | `ArquitecturaBase.ArchitectureTests.exe` (excluyendo los 2 tests de guía de retiro y el de `git push` que invocan procesos externos bloqueados por el sandbox) | **`284` ejecutados, `283` pasados, `1` FALLIDO (`500,638 s`)** → fallo real confirmado: `MigrationSqlPortabilityTests.Migration_operations_have_portable_sql_values` en `AddScheduledJobPolicies` (`AG-04`) |
| **Frontend · TypeScript (`app` y `node`)** | `tsc -p tsconfig.app.json --noEmit --incremental false` y `tsc -p tsconfig.node.json --noEmit --incremental false` sobre `8e59b0d7` | **ÉXITO — `0` errores en ambos proyectos** |
| **Frontend · Linter estático** | `oxlint` sobre `8e59b0d7` (`1.486` archivos, `116` reglas) | **ÉXITO — `0` advertencias, `0` errores (`1,1 s`)** |
| **Frontend · Tests de arquitectura y paridad i18n** | `vitest run src/test/architecture src/locales/parity.test.ts` | **ÉXITO — `7` archivos, `105` tests pasados, `0` fallidos (`22,61 s`)** |
| **Frontend · Tests focalizados de áreas auditadas** | `vitest run` sobre `OtpInput.test.tsx`, `LoginCodePage.test.tsx`, `RolesPage.test.tsx`, `CleanupSettingsPage.test.tsx`, `mcpHttpContract.test.ts`, `liveNotices.test.ts` | **ÉXITO — `6` archivos, `59` tests pasados, `0` fallidos (`29,89 s`)** |

### 10.2 Qué quedó sin ejecutar y limitaciones explícitas

1. **Suites completas diarias no duplicadas (por instrucción expresa de §10):** no se ejecutaron `ArquitecturaBase.Api.IntegrationTests` completo (Testcontainers con Docker PostgreSQL/Redis/Azurite), `npm run test` completo (`563` archivos Vitest) ni `npm run test:visual` (Playwright + snapshots).
2. **Tres clases de `ArchitectureTests` con subprocesos externos en el sandbox de Windows:** `FormRemovalGuideTests`, `HelpdeskRemovalGuideTests` (copian el árbol y lanzan subprocesos MSBuild multi-nodo) y `ClientTermsPrePushHookTests` (ejecuta `git push` local que invoca `git-receive-pack` por pipe restringido en el sandbox) se inspeccionaron estáticamente sobre su código fuente y el del hook `harnesses/git-hooks/pre-push` (donde se detectó `AG-29`), sin ejecutarse como subproceso.
3. **Sin acceso a proveedores externos ni telemetría de producción (§1.3):** el comportamiento frente a Meta Cloud API, WSAA/WSFEv1 de ARCA, Jira Service Management, OpenAI, Google OAuth, servidores MCP reales y SQL Server por túnel SSH se auditó sobre los clientes HTTP/SOAP/TDS, sus validadores y sus tests con dobles locales, sin tráfico de red externo.
4. **Trabajo local en curso (`WIP` de 251 entradas en `ArquitecturaBase`):** al no estar confirmado en `HEAD`, no se mezcló con la línea base auditada (`fb4400e72`). Antes de ejecutar el plan de limpieza deberá cerrarse o estabilizarse dicho WIP (especialmente normalizando sus 12 archivos `w/mixed` y revalidando `AG-09` bajo el nuevo transporte RabbitMQ/`PassiveHangfireServer`).

---

## 11. Deuda técnica existente y recomendaciones estratégicas

### 11.1 Clasificación de la deuda técnica existente

1. **Deuda de paridad modular (prioridad inmediata):** elevar `Mcp`, `ExternalDatabases` y `ScheduledJobsSettings` al mismo estándar de pruebas unitarias, anti-SSRF, `OperationLog`, contratos con `ExpectedRevision` no anulable y health checks de KeyRing que ya exhiben `ArtificialIntelligence` y el núcleo.
2. **Deuda de cierre de planes abiertos (reutilizar en vez de abrir frentes paralelos):**
   - [`docs/plans/2026-09-30-unificacion-mensajes.md`](../../../ArquitecturaBaseFront/docs/plans/2026-09-30-unificacion-mensajes.md) en `ArquitecturaBaseFront`: absorber allí las recuperaciones de `409`, errores mudos y pérdida de SO60-A (`AG-14`, `AG-24`).
   - `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`: incorporar allí la eliminación de cargas en LOH / `ChangeTracker` completo y el acotamiento de `PrivateFileCleanupService` y `WhatsAppFlowReader` (`AG-21`).
   - `docs/plans/formularios/README.md`: mantener sin desvíos la hoja de ruta E1–E6 de carga conversacional, corrigiendo los 4 puntos concretos de `AG-18`.
3. **Deuda de higiene post-migración:** residuos de `LoginLink` (B4), endpoints reemplazados (`facets`, `GET /api/roles`, `jobs/{jobId}`), columnas `CleanupMode`/`CleanupFrequency` y laboratorio `design-lab/` sin depurar tras promociones (`AG-30`, `AG-31`).
4. **Deuda de preparación para escala horizontal (>1 instancia):** difusión entre réplicas para `LiveNoticeHub` (especialmente revocación SSE de usuarios/permisos) y particionamiento `/64` IPv6 homogéneo (`AG-22`).

### 11.2 Recomendaciones principales (los tres primeros cambios a priorizar)

1. **Prioridad 1 — Desbloquear ingreso y navegación resiliente en el SPA + portabilidad Windows de `ArchitectureTests` (`AG-01`, `AG-04`, `AG-10`, `AG-11`):** son cambios chicos, quirúrgicos y de bajísimo riesgo que eliminan el congelamiento de `/login/codigo`, arreglan `Backspace` en el 6.º dígito de `OtpInput`, destraban las 10 pantallas paginadas cuando falla `/api/settings/presentation`, corrigen el menú móvil/opcional en `Sidebar` y devuelven `ArchitectureTests` a verde en cualquier clon Windows limpio.
2. **Prioridad 2 — Cerrar los defectos funcionales y de seguridad/500 en backend (`AG-02`, `AG-03`, `AG-05`, `AG-06`, `AG-07`, `AG-08`, `AG-09`):** respetar `ShowWhen` en archivos de Formularios, blindar la resolución DNS/loopback en `ExternalDatabaseTargetPolicy`, impedir los `500` de `Mcp` (`Bearer` con espacios) y `FormPublicationStatusService` (`ManifestUnreadable`), filtrar `\u0000`/controles en `Email` y textos del núcleo, cerrar las 3 carreras de concurrencia (`ProfileEmailLinker`, webhook WhatsApp, `RoleService`) y eliminar los bucles de 30 s en `Arca` y `Helpdesk`.
3. **Prioridad 3 — Cerrar los puntos ciegos de `ArchitectureTests` / `src/test/architecture`, cubrir `McpAddressPolicy` y acelerar `CallSites` (`AG-17`, `AG-26`, `AG-27`):** asegurar que ningún módulo futuro vuelva a entrar sin tests de SSRF, sin `BoundedReaderQueryTests` o con `ExpectedRevision` anulable, reduciendo al mismo tiempo `ArchitectureTests` de `8m 21s` a `< 30 s` para que vuelva a ser viable correrlo en cada corte.

El orden detallado de ejecución sin mezclar cambios de comportamiento con refactorizaciones se desarrolla en el plan compañero [`docs/plans/2026-12-16-antigravity-limpieza.md`](../plans/2026-12-16-antigravity-limpieza.md).

---

## 12. Comparación independiente con la auditoría y el plan de Codex

*(Sección redactada y anexada únicamente después de haber completado y guardado en disco tanto nuestro diagnóstico `AG-01`..`AG-34` como nuestro plan de 11 etapas, contrastando cada afirmación de [`docs/reviews/2026-12-16-calidad-backend-frontend.md`](./2026-12-16-calidad-backend-frontend.md) y [`docs/plans/2026-12-16-limpieza-backend-frontend.md`](../plans/2026-12-16-limpieza-backend-frontend.md) directamente contra el código fuente de las copias aisladas).*

### 12.1 Diferencias entre los commits y el estado local revisados

- **Commits confirmados (`HEAD`) idénticos:** ambas auditorías evaluaron exactamente los mismos commits en `main`:
  - `ArquitecturaBase`: `fb4400e72eec4deab2b8063491075de5d8500660`
  - `ArquitecturaBaseFront`: `8e59b0d7eecdbd4064a9ca0a07de3829408c579b` (árbol limpio en ambas revisiones).
- **Diferencia en el árbol de trabajo en curso (WIP) de `ArquitecturaBase`:** al momento de la exportación de Codex había `155` entradas sin commitear (`111 M`, `12 D`, `32 ??`); al inicio de nuestra auditoría la migración local activa hacia RabbitMQ + `PassiveHangfireServer` había avanzado a `251` entradas (`199 M`, `14 D`, `38 ??`, incluyendo los archivos generados por Codex y `12` archivos con finales de línea `w/mixed`). Ninguno de los dos informes mezcló cambios del WIP en sus veredictos sobre `fb4400e72`.

### 12.2 Hallazgos en los que ambas auditorías coinciden

1. **Portabilidad CRLF rota en `20261214150721_AddScheduledJobPolicies.cs:20-25` (`AG-04` ↔ `Q10`):** ambos reprodujimos empíricamente el fallo de `MigrationSqlPortabilityTests.Migration_operations_have_portable_sql_values` (`AddScheduledJobPolicies:SqlOperation:Sql`) en copias limpias de Windows con `core.autocrlf=true` y registramos que el archivo en el árbol local presentaba finales de línea `w/mixed`.
2. **Consultas secuenciales dentro del lock global `ai-assistant-budget:installation` durante la purga de IA (`AG-21.6` ↔ `Q03`):** ambos identificamos que `AiAssistantRetentionService` retiene el lock global de presupuesto mientras ejecuta operaciones y lecturas por elemento en la misma transacción (Codex precisó además la consulta SQL por dueño en `AiAssistantRetentionPolicy.cs:11` → `UserReader.cs:81-101` al omitirse caché dentro de transacción).
3. **Candidatos sin consumidor productivo (`AG-30.5`, `AG-31.1` ↔ `Q11`):** coincidencia exacta en `SystemSettings.SetDefaultTimeZoneId` (`SystemSettings.cs:138`), `useResponseCount` (`useResponseQueries.ts:207`), `whatsAppChatQueryKeyRoot` (`whatsappChat.ts:19`) y `setScreenRecordingPreview` (`screenRecording.ts:219-220`).
4. **Focos de complejidad y estado de adjuntos en el asistente (`AG-12.1`, `AG-25.3`, `AG-32` ↔ `Q12`):** coincidencia en `Sidebar.tsx` (`949` líneas), `VerifyDestinationDialog.tsx` (`659` líneas) y `AiAssistantPage.tsx` (transiciones del adjunto frente a cambio de conversación/cancelación).
5. **Límites multi-réplica e inventario base (`AG-22` ↔ `Criterios 1, 7 y 20`):** coincidencia en el alcance local por proceso de `LiveNoticeHub` y `ArcaRegistryQuota`, y coincidencia exacta en las cifras base (`2.707` archivos C# de producto sin migraciones, `1.902` archivos C# de test, `1.784` tests en `Domain.UnitTests` y `7.629` en `Application.UnitTests`).

### 12.3 Hallazgos exclusivos de Codex que confirmamos independientemente contra el código

Verificamos en la copia aislada cada uno de los hallazgos de Codex que no estaban desglosados en nuestro listado inicial y confirmamos la validez técnica de los siguientes:

1. **`Q01` — Paginación incompleta aceptada como válida en `JiraHelpdeskTicketClient.ReadCommentsAsync` (`JiraHelpdeskTicketClient.cs:360-361`):** **Confirmado en código.** La condición `if (page.Comments.Count == 0 || comments.Count >= page.Total) return (comments, null);` trata una respuesta HTTP `200` con `comments: []` y `comments.Count < page.Total` como lectura completa exitosa. En `HelpdeskRequest.SyncTicket` (`HelpdeskRequest.cs:653`), `supportComments.RemoveAll(...)` eliminaría comentarios locales ausentes, y en `HelpdeskReplyDispatchService.cs:123-162`, `FindCommentAsync` devolvería `NotFound` en vez de `Uncertain`, pudiendo duplicar un comentario durante recuperación. *(Ver matiz sobre JSM en §12.5).*
2. **`Q02` — Reloj inicial obsoleto e intervalo de 1 s sin limpieza al vencer `429` en `useAssistantSuggestion` (`useAssistantSuggestion.ts:46, 102-105, 195-205`):** **Confirmado 100 % en código.** `now` se inicializa sólo al montar (`line 46`) y `fail()` al recibir un `429` actualiza `setWaitUntil(until)` (`line 104`) **sin llamar `setNow(Date.now())`**, mostrando durante el primer segundo `retryAfterSeconds + segundos_desde_montaje`; además, el `useEffect` (`lines 195-199`) crea `window.setInterval` dependiendo sólo de `[waitUntil]` y nunca lo limpia al llegar el contador a `0`, provocando 1 re-render por segundo en reposo hasta desmontar o cambiar de contacto.
3. **`Q04` y `Q05` — Lecturas repetidas por archivo en `WhatsAppConversationalLoadFilePolicy.cs:27, 39, 53` y de cabecera de catálogo repetido en `FormCatalogOptionsPolicy.cs:123-125`:** **Confirmados en código** (en `PreviewAsync`, dos preguntas con el mismo `CatalogId` piden dos veces `catalogs.FindAsync`).
4. **`Q07`, `Q08`, `Q09`, `Q11` (3 wrappers internos), `Q13` y `Q14`:**
   - **Confirmados en código:** escape `ILIKE` repetido en `ExternalDatabaseReader.cs:60-61` y `McpReader.cs:40` existiendo `LikePatterns` (`Q07`); cálculo de columnas con `ResizeObserver` duplicado en `FormEntryForm.tsx:58` respecto de `useEntryColumns.ts` (`Q08`); mezcla de mensajes repetida en 3 componentes de `Helpdesk` (`Q09`); `0` llamadores en todo `src/` y `tests/` para `ApplicationUserMapper.ToAccountOrNull` (`ApplicationUserMapper.cs:8`), `WhatsAppSpreadsheetPreparationPolicy.CanDownloadAsync` (`:37`) y `FormPdfSecurity.IsEncrypted` (`:27`) (`Q11`); inventario de 11 archivos transitorios LV2–LV4 ya gobernados por `noPollingQueries.test.ts:13-25` (`Q13`); y falta de `.ThenBy(...)` de desempate antes de `.Take(limit)` en `ArcaVoucherReader.cs:34, 43` (`Q14`).
   - **Acierto puntual de Codex en `Q11` que adoptamos sobre nuestro `AG-30.7`:** `ExternalDatabaseConnection.IsReadableAt` (`ExternalDatabaseConnection.cs:105`) y `ReadOnlyVerificationLifetime` no tienen llamadores hoy en el repositorio base porque implementan la regla documentada de vigencia de 24 horas (`docs/features/bases-externas.md:30-31`) que deben invocar los lectores de datos del módulo privado por empresa (`ADR 0041` / `ADR 0048`); por lo tanto, **deben conservarse** y no eliminarse en la Etapa 5.

### 12.4 Conclusiones de Codex que consideramos incorrectas (refutadas con evidencia técnica)

1. **Dar por correcto el manejo de conflictos `409` en `McpConnectionDialog.tsx:76, 126` y `ExternalDatabaseDialog.tsx:151, 286` (líneas 150–151 y Criterios 2 y 28 de Codex):**
   - *Qué afirma Codex:* presenta ambos diálogos como evidencia positiva de resolución de conflictos (*"vuelve a leer el estado y 126 usa la revisión"*, *"en 286 relee el conflicto"*).
   - *Evidencia en contra (`McpConnectionDialog.tsx:76-84`, `AG-14`):* `readConflict()` ejecuta `const latest = await fetchMcpConnection(connection.id); setCurrent(latest); setConflict(false);` **sin actualizar ni fusionar `draft` ni mostrar tabla de comparación**. El estado del formulario conserva todos los campos viejos del usuario actual pero ahora apunta a `latest.revision`: al pulsar «Guardar» por segunda vez, **sobrescribe silenciosamente** cualquier campo (`url`, `authMode`, `isEnabled`) modificado entretanto por otro administrador. El mismo defecto afecta a `ExternalDatabaseDialog`, `McpToolDialog` y `AppearancePage`.
2. **Validar sin observaciones `LoginCodePage.tsx`, `RobotZone.tsx` y `ArcaRegistryQuota.cs` en el recorrido por áreas (líneas 142 y 147 de Codex):**
   - En `LoginCodePage.tsx:101` (citado en línea 142 de Codex), `if (notifyOperationalError(error, t, "verify")) return;` omite `setIsVerifying(false)` congelando la pantalla para siempre ante cualquier fallo de red o `5xx` (`AG-01`).
   - En `RobotZone.tsx:55-57, 85` (citado en línea 147 de Codex), cuando falla `GET .../robot-runs/current` (`isError`), el componente cae a `"form"` y vuelve a pedir la clave fiscal al usuario en lugar de mostrar error con reintento (`AG-12.3`).
   - En `ArcaRegistryPartySource.cs:25-28` (`ArcaRegistryQuota.cs:14`, línea 147 de Codex), la cuota se evalúa y actualiza **antes** de `ArcaRegistryCache`, deslizando la ventana de 60 s en hits de caché repetidos y bloqueando consultas a CUITs nuevos sin tráfico hacia ARCA (`AG-20.5`).
3. **Recomendar conservar `src/features/users/testData.ts` en su ubicación y `src/shared/ui/TableSectionToggle.tsx` (línea 111, "Descartes" de `Q11`):**
   - `src/features/users/testData.ts` está dentro de código productivo (`tsconfig.app.json`, sin `.test.ts`) e importa `msw` (`devDependency`) y `@/test/mocks/handlers`, rompiendo la frontera producción/pruebas (`AG-27`). Debe moverse bajo `src/test/`, no conservarse en `src/features/users/`.
   - `src/shared/ui/TableSectionToggle.tsx` tiene **`0` imports** en todo el repositorio (ni siquiera en `src/test/visual/Catalog.tsx`), porque RO3-D lo reemplazó en `PermissionPicker`. Invocar `docs/guides/estandar-visual.md:34` para conservarlo invierte la regla del proyecto (*manda el código real verificado; el documento quedó desactualizado*, `AG-31`, `AG-34`).
4. **Criterio invertido de código muerto entre tests autorreferenciales y tipos DTO de borde (`Q11` línea 111 vs Anexo `Q11` líneas 206–226):**
   - Codex descarta retirar `fetchRoles` (`GET /api/roles`) y `SystemSettings.SetDefaultPageSize` sólo porque sus propios tests unitarios los llaman, dejando vivas 4 rutas HTTP obsoletas (`GET /api/roles`, `GET /api/forms/definitions/facets`, `GET/PUT /api/settings/jobs/{jobId}`, `AG-30`).
   - En sentido inverso, su Anexo `Q11` señala 34 `export type` en `src/features/*/api/*.ts` por tener una sola aparición léxica. Verificado en `src/features/helpdesk/api/helpdesk.ts:135-153` y `catalogResponse.ts:143-170`, tipos como `HelpdeskRequestOrigin`, `HelpdeskMessageKind`, `CatalogPage` o `CatalogListItem` forman parte de la superficie pública de tipos inferidos de Zod (`z.infer`) del cliente API de cada feature y tienen costo cero en runtime.
5. **Desaconsejar en `Q10` (línea 95) una regla de finales de línea en Git (*"Evitar un cambio de formato global"*):**
   - Arreglar sólo el literal de `20261214150721_AddScheduledJobPolicies.cs` sin agregar `*.cs text eol=lf` (o como mínimo `Migrations/*.cs text eol=lf`) en `.gitattributes` deja intacta la trampa para cualquier futura migración escrita con `"""..."""` en Linux/WSL/macOS (`core.autocrlf=input`) y extraída en Windows (`core.autocrlf=true`), además de ignorar los 12 archivos `w/mixed` actuales.

### 12.5 Hallazgos de Codex que requieren más evidencia

1. **`Q01` frente a comentarios internos restringidos en Jira Service Management Cloud:** antes de devolver `Uncertain` perpetuo siempre que `page.Comments.Count == 0 && comments.Count < page.Total`, debe comprobarse con un ensayo o especificación oficial de JSM Cloud que los comentarios internos de agentes invisibles para la cuenta de servicio nunca se contabilicen dentro de `total` siendo filtrados de `comments[]`. Si JSM excluye comentarios restringidos tanto de `total` como de `comments[]`, el cambio de `Q01` es 100 % seguro; si alguna configuración de permisos inflara `total`, devolver `Uncertain` trabaría indefinidamente la sincronización de ese pedido.
2. **`Q06` (`O(N^2)` en `HelpdeskRequest.SyncTicket:654-656`):** la complejidad cuadrática en memoria es matemáticamente cierta, pero `N` es la cantidad de comentarios visibles al cliente de un único ticket (habitualmente `< 30`, es decir `< 500` comparaciones ordinales en microsegundos). Conviene simplificarlo al tocar `SyncTicket` por `Q01`, pero no presentarlo como cuello de botella de rendimiento sin tickets reales de centenares de mensajes.
3. **Magnitud real de `Q03`, `Q04` y `Q05` frente a los cuellos de botella de `AG-21`:** las tres observaciones de Codex ocurren bajo límites chicos (purga de hasta 100 turnos, archivos de un paso conversacional y cabeceras de catálogos repetidos en un mismo formulario) y deben medirse con conteo SQL en PostgreSQL antes de complicar consultas, priorizando antes las cargas medidas de decenas/cientos de MiB en LOH y `ChangeTracker` de `AG-21`.

### 12.6 Problemas relevantes detectados por nuestra auditoría que Codex no detectó

Codex reportó `14` puntos (`Q01`–`Q14`, `0` críticos y `1` alto). Nuestra auditoría identificó **30 hallazgos consolidados adicionales** (incluyendo los **3 Críticos** y **13 de los 14 Altos**) que no figuran en el informe de Codex:

- **Críticos no detectados por Codex:** `AG-01` (congelamiento permanente de `LoginCodePage` en errores de red/`5xx`), `AG-02` (`FilesFit` ignora `ShowWhen` en `photo`/`document` de Formularios) y `AG-03` (bypass DNS -> `127.0.0.1` fuera de `14330–14399`, falta de bloqueo loopback/link-local/WireServer y NRE en `ExternalDatabaseTargetPolicy`).
- **Altos no detectados por Codex:** `AG-05` (`HTTP 500` con espacios en `Bearer` de MCP y cupo `MaxEnabledTools` bloqueado por conexiones pausadas), `AG-06` (`HTTP 500` al consultar estado de publicación `Uncertain`/`ManifestUnreadable`), `AG-07` (`HTTP 500` `22021` por `\u0000`/controles en `Email.Create` y validadores + `Exception` cruda en logs de `EmailDeliveryProcessor`), `AG-08` (TOCTOU en `ProfileEmailLinker`, `DbUpdateConcurrencyException` `500` en webhook WhatsApp y `23505` `500` en `RoleService`), `AG-09` (bucles infinitos de 30 s en Wolverine en `Arca` y `Helpdesk`), `AG-10` (deadlock de `usePagination` en 10 pantallas si falla `/api/settings/presentation`), `AG-11` (`Backspace` roto en `OtpInput`, drawer móvil de `Sidebar` sin `inert` y enlaces a 404 sin módulo `"forms"` + falta de `formatNumber`), `AG-12` (fuga post-logout en `liveNotices`/`supportContext`, fuga de adjunto/audio con texto vacío en `AiAssistantPage` y prompt falso de clave fiscal en `RobotZone`), `AG-13` (`400` sin mapear al guardar usuario sin roles y «Limpiar filtros» que ignora `?search=` en 3 módulos), `AG-14` (sobrescritura silenciosa o pérdida de borrador en `409` en 6 editores), `AG-15` (corrupción de MP4 por `Blob.slice` en `screenRecording.ts` y fugas de `MediaStream`), `AG-16` (`SecurityError` de `localStorage` en arranque `i18n` y zonas Windows en `PUT /api/me` + `RangeError` en `dateTime.ts`) y `AG-17` (`0 %` de ejecución en tests sobre `McpAddressPolicy`, `0` `Application.UnitTests` en `Mcp`/`ExternalDatabases` y 7 puntos ciegos en `ArchitectureTests` y `src/test/architecture`).
- **Medios y Bajos clave no detectados por Codex:** doble `SELECT FOR UPDATE` + doble descifrado en el 100 % de `WhatsAppConversationRepository.LoadAsync`, filtro negativo obsoleto en `WhatsAppAssistantReader` y carrera en `WhatsAppReceivedDocumentDispatchService` (`AG-18`); desviaciones arquitectónicas y bloqueo sincrónico en `ScheduledJobsSettings` / `HangfireRecurringJobRegistrar` (`AG-19`); `UnauthorizedAccessException` `500` en Windows en `PinnedServerCertificateFile.Dispose`, `HelpdeskSync.TryRequest` con `{ requestId }` y mezcla de idiomas en `RolesSystemQuerySource` (`AG-20`); hidratación LOH de 100 MiB en `FormDraftRepository`, carga de 10.000 ítems por factura en `FormIssuedCatalogItemRecorder`, N+1 HTTP a Jira en `HelpdeskSyncService`, timeout sobre `sys.objects` en `ExternalDatabases` y escaneo horario completo en `PrivateFileCleanupService` (`AG-21`); desalineación de conteo de permisos en `/roles` con módulos apagados (`AG-23`); namespaces lazy faltantes (`"wait"` crudo en `FolderFormsDialog`) y ruptura de SO60-A (`AG-24`); lentitud de `500,6 s` en `ArchitectureTests` (`AG-26`); falta de aislamiento de `QueryClient` en `renderRouteWithProviders` (`AG-27`); 4 KeyRings duplicados sin `/health` en 3 módulos (`AG-28`); cookie `helpdesk-playback` post-logout, `InspectServerCertificateHttpRequest` sin `ToString()` y bug de tags anotados en `pre-push` (`AG-29`); `design-lab/` compilado en Playwright (`AG-31`) y 2 tablas faltantes en `quitar-whatsapp.md` (`AG-34`).

### 12.7 Diferencias de gravedad y prioridades, y mejoras propuestas al plan de Codex

1. **Recalibración de prioridades:** Codex coloca en primer lugar (`Etapa 1`) `Q01` (página vacía anómala de Jira), `Q02` (contador de WhatsApp) y `Q10` (migración CRLF, calificada como Media), pasando enseguida en su `Etapa 2` a optimizar lecturas menores (`Q03`–`Q06`). Nuestro criterio prioriza primero **estabilizar y acelerar la red de pruebas (`AG-04`/`Q10` con `.gitattributes`, `CallSites` `< 30 s` y aislamiento de `QueryClient`)** e inmediatamente después **eliminar los bloqueos funcionales del usuario (`AG-01`, `AG-02`, `AG-10`, `AG-11`, `AG-13`, integrando allí `Q02`) y las vulnerabilidades/crashes HTTP 500/carreras/bucles de 30 s (`AG-03`, `AG-05`..`AG-09`, `AG-12`, `AG-14`..`AG-16`, integrando allí `Q01` y `Q14`)**.
2. **Cinco mejoras concretas que proponemos sobre `docs/plans/2026-12-16-limpieza-backend-frontend.md`:**
   - **Mejora 1:** Convertir su `Etapa 0` pasiva en nuestra `Etapa 1` activa (`.gitattributes` `eol=lf`, caché de IL en `CallSites.cs`, aislamiento de `QueryClient` en `renderRouteWithProviders` y extracción de `users/testData.ts` fuera de `src/features/`).
   - **Mejora 2:** Insertar nuestras `Etapas 2 y 3` completas (bugs críticos/altos funcionales, SSRF por DNS, crashes 500, carreras transaccionales, bucles de 30 s, merge real de `409` y corrupción MP4) **antes** de dedicar esfuerzo a micro-optimizaciones de consultas (`Q04`–`Q06`) o limpiezas cosméticas (`Q07`–`Q09`).
   - **Mejora 3:** Reordenar las optimizaciones de rendimiento (`Etapa 4`) empezando por las de mayor impacto real en producción (LOH de 100 MiB en `FormDraftRepository`, 10.000 ítems en `FormIssuedCatalogItemRecorder`, doble `SELECT FOR UPDATE` en `WhatsAppConversationRepository`, `sys.objects` en ERPs y N+1 HTTP a Jira) y sumando allí `Q03`, `Q04` y `Q05` con medición SQL.
   - **Mejora 4:** Corregir el alcance de código muerto (`Etapa 5` vs `Etapa 4` de Codex): incluir las 4 rutas HTTP sin consumidores y `TableSectionToggle.tsx` / `design-lab/`, incorporar los 3 wrappers internos confirmados de `Q11` (`ToAccountOrNull`, `CanDownloadAsync`, `IsEncrypted`), **preservar `ExternalDatabaseConnection.IsReadableAt`** (acierto de Codex) y **no** borrar a ciegas los 34 `export type` DTO de `api/*.ts`.
   - **Mejora 5:** Añadir nuestras `Etapas 8, 9 y 10` (ausentes en el plan de Codex) para alinear `ScheduledJobsSettings`/`HangfireRecurringJobRegistrar`, cerrar los 7 puntos ciegos de `ArchitectureTests` y `src/test/architecture`, crear las suites unitarias de `Mcp` (incluyendo `McpAddressPolicy`) y `ExternalDatabases`, y completar las 13 tablas de `docs/guides/quitar-whatsapp.md`.
