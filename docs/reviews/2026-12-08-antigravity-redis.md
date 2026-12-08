# Revisión independiente de Redis: caché compartido, turnos de coordinación, riesgos y despliegue (`ArquitecturaBase`)

- **Fecha:** 2026-12-08
- **Repositorio auditado (sólo lectura):** `C:\Users\ezequ\source\repos\ArquitecturaBase` (.NET 10, PostgreSQL 18, Redis 8.6, Wolverine 6.67, Hangfire), rama `main`.
- **Contexto operativo:** una instalación aislada por cliente en Azure Container Apps (`ca-arquitecturabase-<cliente>` + `ca-redis-<cliente>` con `0,25 vCPU`, `0,5 GiB` RAM, `--maxmemory 256mb`, `--maxmemory-policy noeviction`, `--save '' --appendonly no`); en desarrollo local, `redis:8.6` levantado por `AppHost`.
- **Decisiones vigentes respetadas como base:**
  - [ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md): Redis directo (`StackExchange.Redis`) es el único caché compartido de datos y sólo `RedisCache` usa el cliente.
  - [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md): los permisos no se cachean y sin Redis la aplicación sigue atendiendo con `/health` en `Degraded` (HTTP 200).
  - [Premisas de la plantilla](../architecture/premisas-de-la-plantilla.md) y [guía para agregar caché](../guides/agregar-cache.md): fábrica en scope propio, clave y TTL definidos, invalidación después del commit.
  - [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md): la mensajería reactiva va con Wolverine (modo `Solo`, 1 réplica) y los procesos por reloj con Hangfire sobre PostgreSQL, no con Redis.
- **Método y límites:** auditoría estática completa de `Infrastructure/Caching`, consumidores en núcleo y módulos (`SystemSettings`, `BrandImage`, `Arca`, `WhatsApp`, `ArtificialIntelligence`, `BusinessForms`, `Helpdesk`), pipeline HTTP (`Program.cs`, `LocalizationExtensions`), aprovisionamiento (`provision-azure.sh`, `publish-azure.yml`, `AppHost.cs`) y suites de arquitectura e integración (`CacheBoundaryTests`, `RedisCacheTests`, `RedisCacheConcurrencyTests`, `RedisFailureTests`). No se modificaron archivos de `src/` ni `tests/`, no se compiló, no se ejecutaron tests y no se hizo commit.

---

## 1. Tabla de qué se cachea y qué no

Todas las claves lógicas listadas abajo pasan por `RedisCacheKey`, que antepone `{Caching:KeyPrefix}:v1:{{{ClaveLógica}}}:data` y `:lease`.

### 1.1. Lo que hoy usa Redis en `main`

| Dato / Coordinación | Estado hoy | Clave lógica actual | TTL / Plazos | Invalidación actual | Diagnóstico y ajuste recomendado |
|---|---|---|---|---|---|
| Modo de registro (`RegistrationMode`) | **Cacheado** (`SystemSettingsReader.cs:43-55`) | `settings:system` | `60 s` | Post-commit en `SystemSettingsService`, `BrandImageService` y `DatabaseSeeder` | **Unificar** con presentación y marca en una única instantánea interna versionada (`settings:snapshot:v1`, ~1,5 KiB, TTL `300 s`) para evitar 3 consultas SQL y 3 `DEL` secuenciales no atómicos (ver **H5** y **H8**). |
| Presentación pública (`DefaultCulture`, zona, tamaño de página, paleta, fuente, versiones de logo/ícono) | **Cacheado** (`SystemSettingsReader.cs:28-41`) | `settings:presentation:v4` | `60 s` | Ídem (3 `RemoveAsync` secuenciales) | **Bien el respaldo a BD y la composición de `InstalledFeatures` afuera.** Unificar en `settings:snapshot:v1` y **sacar `UseRequestLocalization` de delante de `UseGlobalRequestLimits`** (ver **H1**). |
| Marca para correos, invitaciones y PDFs (`AppName`, `EmailSenderName`, versiones de logo/ícono) | **Cacheado** (`SystemSettingsReader.cs:59-72`), **pero salteado al servir imágenes** (`BrandImageService.cs:65`) | `settings:branding:v2` | `60 s` | Ídem | **Corregir `BrandImageService.OpenAsync`** para resolver `LogoFileKey`/`IconFileKey`, `404` y `304 Not Modified` desde la instantánea cacheada sin tocar PostgreSQL ni abrir Azure Blob (ver **H7**). |
| Constancia de inscripción de terceros en padrón ARCA (`getPersona_v2` → `ArcaRegistryPerson`) | **Cacheado con fallas graves** (`ArcaRegistryCache.cs:20-37`) | `arca:registry:person:{connectionId:N}:{sha256(cuit)}` | `10 min` (`keep: Status == Ready && Value != null`) | Sin descarte (dato externo de ARCA; cambia de clave con `connectionId`) | **Corregir 4 problemas:** 1) explota con `500` si Redis cae o da `OOM` y culpa a ARCA si Redis se cuelga (**H2**); 2) guarda nombre y domicilio particular de personas humanas en JSON en claro y hashea CUIT sin clave HMAC (**H3**); 3) abre transacción y `pg_advisory_xact_lock` del ticket WSAA **antes** de mirar Redis (**H6**); 4) no tiene versión propia ni cuota en emisiones de fondo (**H4**, **H8**). |
| Turno y enfriamiento de 6 s por destinatario de WhatsApp (`WhatsAppDispatchCoordinator.cs:14-87`) | **Lease exclusiva en Redis** (sin `:data`) | `whatsapp:dispatch:{SHA256(e164)}` (`:lease`) | Lease `60 s` (renueva cada `10 s`); al liberar deja `'cooldown'` por `6 s` | Liberación por `owner` en `DisposeAsync` | **Corregir 4 problemas:** 1) un solo fallo transitorio de renovación a los 10 s cancela `LostOwnership` y corta el `POST` a Meta en vuelo dejando el envío `Uncertain` (**H2/H3-WA → H4/H5**); 2) bloquea hasta 30 s la única cola secuencial `whatsapp-access` (**H9**); 3) deja cooldown de 6 s aunque Meta no haya sido invocado (**H12**); 4) agregar fallback en memoria por proceso si `RedisCache.IsUnavailable` para que códigos de ingreso y chat sigan saliendo sin Redis en modo `Solo` (sección 2). |

### 1.2. Lo que falta cachear en Redis

| Lectura / Operación | ¿Conviene cachear? | Clave lógica propuesta | TTL propuesto | Tamaño estimado | Invalidación y condición `keep` | Si Redis no responde (`IsUnavailable`) |
|---|---|---|---|---|---|---|
| Claves/versiones de imágenes de marca (`GET /api/settings/brand/{logo\|icon}`) | **Sí (metadata obligatoria; bytes opcionales acotados)** | Metadata dentro de `settings:snapshot:v1`. Opcional bytes: `settings:brand-file:v1:{kind}:{version}` | Metadata: `300 s`. Bytes (si `<= 256 KiB`): `1 h` | Metadata: `+120 B`. Bytes: `<= 256 KiB` (máx. 2 archivos vigentes) | Metadata: `ISystemSettingsCache.InvalidateAsync` post-commit con `CancellationToken.None`. Bytes: clave inmutable por GUID `{version}` (no requiere invalidación). | Leer `SystemSettings` de PostgreSQL (`AsNoTracking`), cortar `304` por `If-None-Match` y abrir Blob sólo en `200`. |
| Ajustes de WhatsApp (`WhatsAppSettingsReader.FindAsync`) — leído en cada `/account/login-methods`, cada poll de 5 s del chat y cada envío | **Sí** | `whatsapp:settings:v1` | `300 s` | `< 512 B` | `IWhatsAppSettingsCache.InvalidateAsync` post-commit en `WhatsAppSettingsService.UpdateAsync` (`CancellationToken.None`). | Leer `WhatsAppSettings` de PostgreSQL sin cachear (1 `Warning`/min). |
| Ajustes de Formularios (`FormSettingsReader.FindAsync`) — leído hasta 3 veces por pedido en documentos, cargas y chequeos | **Sí** | `forms:settings:v1` | `300 s` | `< 256 B` | `IFormSettingsCache.InvalidateAsync` post-commit en `FormSettingsService.UpdateAsync` (`CancellationToken.None`). | Leer `BusinessFormsSettings` de PostgreSQL sin cachear. |
| Metadata operativa de conexión IA (`Provider`, `Model`, `HasCredential`, `Enabled`, `Revision`, `ConversationRetentionDays` — **sin `ProtectedApiKey`**) | **Sí (sólo metadata sin secreto)** | `ai:connection:meta:v1` | `300 s` | `< 256 B` | `IAiConnectionCache.InvalidateAsync` post-commit en `AiConnectionService.UpdateAsync`. Los turnos reales que descifran `ProtectedApiKey` o validan bajo lock leen de PostgreSQL. | Leer `AiConnections` de PostgreSQL sin cachear. |
| Información del negocio para IA (`AiBusinessInformationReader.FindAsync`) — leída en bootstrap, `/whatsapp/asistente` y turnos | **Sí** | `ai:business-info:v1` | `300 s` | `2–16 KiB` | `IAiBusinessInformationCache.InvalidateAsync` post-commit en `AiBusinessInformationService.UpdateAsync`. | Leer `AiBusinessInformations` de PostgreSQL sin cachear. |
| Agente principal de WhatsApp (`WhatsAppAssistantAgentReader.FindMainAsync`) y ajustes de Soporte (`HelpdeskSettingsReader.FindAsync`) | **Sí** | `whatsapp:assistant-agent:main:v1` y `helpdesk:settings:v1` | `300 s` | `1–12 KiB` y `< 256 B` | Post-commit en `WhatsAppAssistantAgentService.UpdateAsync` y `HelpdeskSettingsService.UpdateAsync`. | Leer de PostgreSQL sin cachear. |
| Ticket WSAA de ARCA y certificado firmante activo (metadatos + **`ProtectedCredentials` cifrado con `ArcaKeyRing`**, **nunca `Token`/`Sign` ni clave privada en claro**) | **Sí (cifrado)** | `arca:ticket:v1:{certificateId:N}:{service}` y `arca:connection:active:v1` | Ticket: `min(30 min, ExpiresAtUtc - now - TicketMargin)` (o `BlockedUntilUtc - now`). Conexión: `300 s` | `2–4 KiB` | `keep`: sólo ticket vigente más allá del margen o bloqueo activo. Invalidar post-commit en `ArcaAccessTicketStore.{Store,Block,Release}Async` y `ArcaConnectionService` (`Replace`, `ChooseServices`, `UploadCertificate`, `CancelRenewal`). | Leer `ArcaConnectionReader.FindTicketAsync` (`AsNoTracking` en PostgreSQL) y abrir `LeaseAsync` con `pg_advisory_xact_lock` **sólo** si falta o requiere renovación. |
| Tablas paramétricas WSFEv1 de ARCA (`ArcaStructuredCatalogFeed.ReadAsync`) | **Sí** | `arca:wsfe:params:v1:{connectionId:N}:{catalogKey}:{today:yyyyMMdd}` | `6 h` | `1–15 KiB` por tabla (~6 tablas) | `keep: r => r.Items is not null` (nunca cachear fallas SOAP). Incluye `connectionId` y fecha civil `today` (vigencias ARCA). | Llamar a `IArcaInvoicingClient.ListParametersAsync` en vivo. |
| Consumo de WhatsApp en Meta (`WhatsAppPricingAnalyticsClient.ReadAsync` en `/configuracion/consumo` y `/configuracion/whatsapp`) | **Sí** | `whatsapp:usage:v1:{wabaId}:{digits}:{month}:{zoneId}` | Mes en curso: `10 min`. Mes cerrado: `6 h` | `1–8 KiB` | `keep: r => r.IsSuccess` (errores de Meta no se guardan; «Reintentar» vuelve a consultar). Incluye `zoneId` porque los bordes del mes dependen del huso de Configuración. | Llamar a Meta en vivo o devolver `WhatsApp.Usage.Unavailable`. |
| Catálogo de modelos LLM **con clave guardada** (`POST /api/ai/connection/models` cuando `CredentialChange == Keep`) | **Sí, sólo `Keep`** | `ai:models:saved:v1:{provider}:{revision}` | `15 min` | `5–45 KiB` | `keep: r => r.IsSuccess`. Al llevar `{revision}` en la clave, cualquier cambio en `PUT /api/ai/connection` rota la clave automáticamente (+ invalidación post-commit). | Llamar a `ILlmClient.ListModelsAsync` en vivo. |
| Opciones `createmeta` y descripciones de prioridades de Jira (`JiraHelpdeskTicketClient.ListClassificationOptionsAsync`) | **Sí** | `helpdesk:jira:classification:v1:{projectKey}:{issueTypeId}` | `30 min` | `2–10 KiB` | `keep: r => r is Listed`. Metadatos del esquema Jira del proveedor; vencen por TTL. | Llamar a Jira en vivo. |

### 1.3. Lo que NO se debe cachear en Redis

| Dato / Operación | Decisión | Motivo técnico y de producto |
|---|---|---|
| **Catálogo de modelos LLM con clave candidata (`CredentialChange == Replace`) y `POST /api/ai/connection/test`** | **No cachear** | `Replace` recibe una API key candidata sin guardar en memoria del editor (ADR 0014 prohíbe persistirla fuera del editor activo) y `test` existe expresamente para verificar conectividad real en ese instante. |
| **Puntos de venta ARCA (`ListPointsOfSaleAsync` en alta/configuración)** | **No cachear** (o máx. `15 s`) | El administrador suele crear el punto de venta Web Services en el portal de ARCA y volver de inmediato al selector; un TTL de minutos le ocultaría el punto recién dado de alta. Conviene evitar la doble llamada innecesaria del flujo antes que cachear largo. |
| **Catálogos Manuales de hasta 10.000 opciones, `ListUsesAsync` y grillas/facetas de respuestas** | **No cachear** | 50 catálogos × 10.000 opciones con `FieldValuesJson` desbordan el presupuesto de `1 MiB`/clave y los `256 MB` (`noeviction`) de `ca-redis-<cliente>`, con invalidación cruzada frágil. La solución correcta es la tabla indexada `BusinessFormCatalogReferences` y paginado SQL en PostgreSQL. |
| **Bandeja e hilos de WhatsApp, conversaciones/turnos de IA y pedidos de Soporte** | **No cachear** | Contienen datos personales y conversaciones privadas cifradas en reposo en PostgreSQL (ADR 0017, ADR 0030), mutan cada segundos y dependen de permisos por actor. Su latencia se resuelve con los índices B-Tree faltantes en PostgreSQL. |
| **Menú lateral de Formularios (`GET /api/forms/menu`, `FormMenuService`)** | **No cachear** | Depende de `(userId, IsActive, permisos efectivos, cultura)` y de cada alta/baja/publicación de formulario o carpeta. Cachearlo por usuario exige invalidación global o arriesga mostrar accesos obsoletos; son 3–4 consultas simples una vez al abrir el SPA. |
| **Autocompletado de Google Places (`POST .../places/search`)** | **No cachear** | Uso esporádico de un administrador al configurar la dirección del negocio y restricción contractual/premisa vigente: sólo se persiste `Place ID`, las etiquetas son temporales (`premisas-de-la-plantilla.md:82`). |
| **Colas, outbox, jobs recurrentes y locks transaccionales de escritura** | **No usar Redis** | Resueltos en PostgreSQL con Wolverine, Hangfire y `pg_advisory_xact_lock` / `FOR UPDATE` (ADR 0001, ADR 0015, ADR 0039). |
| **Rate limiters HTTP por réplica (`GlobalRequestLimits`, políticas por ruta, `WhatsAppCodeAddressLimiter`)** | **No mover a Redis** | En instalaciones de 1 réplica (modo `Solo`, ADR 0039), el particionado en memoria de ASP.NET Core no gasta RTTs a Redis en cada pedido anónimo, y los cupos diarios de costo real (`EmailQuotaGuard`) ya viven en PostgreSQL. |

### 1.4. Lo hoy prohibido — Cuadro para «Decisión del titular»: permisos (`IPermissionService`) y validación de entrada de tokens (`OpenIddictTokens`)

Hoy, cada pedido HTTP autenticado hace dos lecturas indexadas en PostgreSQL: `OpenIddictValidation` (`EnableTokenEntryValidation`, `OpenIddictRegistration.cs:81`, búsqueda PK en `OpenIddictTokens`) y `PermissionService` (`PermissionService.cs:13-35`, un `SELECT DISTINCT` indexado por `AspNetUserRoles` + `AspNetRoleClaims`, memorizado en el scope del pedido por decisión del [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)).

| Qué evalúa el titular | Qué se gana si se cachea en Redis | Qué se arriesga | Recomendación |
|---|---|---|---|
| **Permisos efectivos por usuario** (`auth:permissions:v1:{userId}`, TTL `60 s`, invalidado al editar usuario/rol/seed, con fallback a BD si Redis cae) | Ahorra **1 consulta B-Tree por PK/FK (`< 1–2 ms` en la misma región Central US)** por pedido autenticado, a cambio de **1 RTT TCP a `ca-redis-<cliente>` (`~0,5–1 ms`)**. Con 20 operadores en chat (8 req/s), ahorra ~8 lecturas livianas/s en PostgreSQL. | 1) Si falla una invalidación post-commit o durante los segundos de solapamiento de dos revisiones, **un permiso o usuario revocado sigue operando hasta 60 s** (reintroducir `ConcurrencyStamp` obliga a consultar PostgreSQL antes de ir a Redis, anulando el ahorro como ocurría antes del ADR 0032). 2) Dentro de `ExecuteInTransactionAsync`, la fábrica de Redis leería en otro scope fuera de la transacción activa. | **Mantener la decisión actual del ADR 0032 (NO cachear permisos en Redis).** El problema anterior (`1 + R` consultas repetidas 3 veces por pedido) ya quedó resuelto con la memorización por scope en `PermissionService`. |
| **Estado de revocación del Access Token** (`EnableTokenEntryValidation` en `OpenIddictTokens`, vida de token `15 min`) | Ahorra **1 lectura PK en `OpenIddictTokens`** por pedido HTTP autenticado. | Un logout o la detección de robo/reuso de un refresh token (`SetRefreshTokenReuseLeeway(null)`) **tardaría hasta el TTL del caché (o los 15 min del JWT)** en cortar los access tokens ya emitidos, además de requerir enganchar handlers personalizados en el pipeline interno de OpenIddict. | **No cachear.** En una instalación por empresa (B1ms en la misma región), una lectura por PK en `OpenIddictTokens` es despreciable frente a la garantía de revocación inmediata. |

---

## 2. Evaluación específica de `WhatsAppDispatchCoordinator` y de la convivencia de dos revisiones

### 2.1. Los turnos de `WhatsAppDispatchCoordinator` (pregunta 2)

1. **Cómo funcionan hoy (`WhatsAppDispatchCoordinator.cs:12-87` y `RedisCacheScripts.cs:5-20`):**
   - **Adquisición:** intenta hasta `120` veces cada `250 ms` (~30–36 s) un `SET {prefix}:v1:{whatsapp:dispatch:<SHA256(e164)>}:lease <ownerGuid> PX 60000 NX` con `CancellationToken.None` en el comando puntual (para no dejar una lease huérfana de 60 s si el host apaga justo cuando el `SET` viajaba) y `cancellationToken` en la espera entre intentos.
   - **Vencimiento y renovación:** vence a los **`60 s`** si el proceso muere. Mientras el objeto `Lease` está vivo, una tarea en segundo plano (`RenewAsync`, `:52-71`) despierta cada **`10 s`** y ejecuta Lua `RenewExclusiveLease` (`if GET == owner then PEXPIRE 60000`). Si devuelve `0` (o lanza cualquier excepción), cancela `LostOwnership`, token que aborta el `POST` HTTP a Meta.
   - **Liberación y cooldown:** `DisposeAsync` (`:73-86`) frena la tarea de renovación y ejecuta Lua `ReleaseExclusiveLease` con `CancellationToken.None`: si el valor sigue siendo `owner`, lo sobrescribe atómicamente por `'cooldown'` con `PX 6000` (`6 s` de ritmo entre mensajes al mismo teléfono exigido por Meta, error `131056`).
2. **Qué pasa si Redis se reinicia sin persistencia (`--save '' --appendonly no`):**
   - **Durante los 6 s de `'cooldown'` post-envío:** Redis vuelve vacío. Entre dos mensajes del chat/acciones al mismo contacto, `WhatsAppContacts.LastDispatchAtUtc` en PostgreSQL (`WhatsAppChatDispatchService.cs:110` + `WhatsAppOutgoingRoundService.cs:22-36`) **conserva igualmente la espera de 6 s**. Sólo si coinciden en esa ventana `< 6 s` un mensaje de `whatsapp-access` y otro de `whatsapp-outgoing` al mismo teléfono pueden salir seguidos; en el peor caso Meta responde `131056` (transitorio), que ambas colas reintentan limpiamente a los 30 s sin pérdida ni duplicación incierta.
   - **En pleno `POST` a Meta:** Redis vuelve vacío; en la siguiente renovación (`<= 10 s`) `GET` da `nil != owner`, se cancela `LostOwnership` y, si el HTTP a Meta seguía abierto, el envío queda `Uncertain` (no se reenvía por ADR 0018). Dentro del chat, otro worker tampoco adelanta al contacto porque la fila sigue en `State = Sending` en PostgreSQL hasta `SendingLimit` (`2 min`).
   - **Veredicto sobre persistencia:** tener `--save '' --appendonly no` en `ca-redis-<cliente>` **es correcto**. Activar AOF/RDB sobre almacenamiento efímero de Container Apps sumaría latencia de disco en cada comando, se perdería igual ante recreación de réplica y al reiniciar resucitaría leases viejas de procesos muertos.
3. **¿Es Redis el lugar correcto para estos turnos?**
   - El turno de 6 s **no es un lock de integridad de datos** (eso ya lo garantizan las reservas transaccionales en PostgreSQL con `DispatchReservationId` y `ClaimedDelivery`), sino un **marcapasos externo** para evitar el código `131056` de Meta entre dos emisores distintos (`whatsapp-access` sobre `QueuedDeliveries` y `whatsapp-outgoing` sobre `WhatsAppOutgoingMessages`) y entre dos revisiones durante un despliegue.
   - **El problema actual es que depender de Redis sin respaldo viola en la práctica el espíritu del ADR 0032 para todo WhatsApp:** si `ca-redis-<cliente>` se cae o llena su memoria (`noeviction`), **no sale ningún mensaje de WhatsApp, incluidos los códigos de ingreso**, aunque haya **una sola réplica** (modo `Solo`, ADR 0039) y PostgreSQL y Meta estén sanos.
   - **Propuesta recomendada:** mantener la lease en Redis como coordinación primaria (útil cuando conviven dos revisiones en un despliegue), **agregando un respaldo local en memoria por proceso (`ConcurrentDictionary` acotado con expiración sobre `TimeProvider`) cuando `RedisCache.IsUnavailable(ex)`**, además de corregir la cancelación prematura en `RenewAsync` (**H4**), el bloqueo de 30 s en la cola única `whatsapp-access` (**H9**) y el cooldown espurio sin haber llamado a Meta (**H12**).

### 2.2. Convivencia de dos revisiones de la Api al publicar (pregunta 6)

En `publish-azure.yml:153-212`, `efbundle` migra primero PostgreSQL mientras la **Revisión N** sigue atendiendo; luego Container Apps (en `activeRevisionsMode: Single`) levanta la **Revisión N+1**, ejecuta su `DatabaseSeeder` **antes** de abrir el tráfico y mantiene ambas vivas durante el corte de readiness (`10–20 s`) y el drenaje de apagado (`ShutdownTimeout = 25 s`, `terminationGracePeriodSeconds = 60 s`):

- **Los turnos de `WhatsAppDispatchCoordinator` siguen siendo correctos durante la convivencia** siempre que no cambie la fórmula `whatsapp:dispatch:{HASH(e164)}`: ambas revisiones comparten `Caching:KeyPrefix` (`arquitecturabase:<cliente>`), usan `owner` GUID aleatorio por intento y respetan mutuamente la lease de 60 s y el `'cooldown'` de 6 s. *(Si se migra el hash de SHA-256 a HMAC — ver **H3** —, el cambio es inocuo: a lo sumo en esos segundos de corte dos mensajes al mismo número podrían usar la clave vieja y la nueva y recibir un `131056` reintentable de Meta).*
- **El caché de datos tiene hoy dos puntos frágiles en la convivencia (ver H8):**
  1. **El `InvalidateAsync` de `DatabaseSeeder` NO aísla a la Revisión N+1 de los datos de la Revisión N:** `DatabaseSeeder` corre cuando N+1 arranca, *varios segundos antes* de que el probe `/health` mueva el tráfico. En esos `10–20 s`, la Revisión N sigue recibiendo pedidos reales y **vuelve a llenar Redis con su formato viejo**; apenas el ingress conmuta, N+1 lee los bytes escritos por N.
  2. **`settings:system` y `arca:registry:person:*` no tienen versión de esquema propia en su clave**, y `RedisCache.Deserialize<TValue>` (`RedisCache.cs:256-266`) lanza `JsonException` o `InvalidOperationException` — que **`RedisCache.IsUnavailable` NO captura** — ante cualquier cambio incompatible de enum, constructor de `record` o reducción de `MaximumPayloadBytes`, provocando respuestas **`500 Internal Server Error`** durante todo el solapamiento y hasta que venza el TTL.

---

## 3. Hallazgos detallados (ordenados por gravedad)

### H1 · `UseRequestLocalization` corre antes de `UseGlobalRequestLimits` e invoca `ISystemSettingsService.GetPresentationAsync` en cada pedido sin `Accept-Language: es|en`, abriendo un bypass de límites hacia Redis y PostgreSQL

- **Archivo y línea:**
  - `src/ArquitecturaBase.Api/Program.cs:90, 98, 107`
  - `src/ArquitecturaBase.Api/Localization/LocalizationExtensions.cs:18-35`
  - `src/ArquitecturaBase.Application/Services/Settings/SystemSettingsService.cs:42-54`
  - `docs/deploy/provision-azure.sh:326` (`Maximum Pool Size=15`)
- **Qué falla, con un escenario concreto:**
  1. En `Program.cs:90`, `app.UseRequestLocalization()` está registrado **antes** de `app.UseGlobalRequestLimits()` (`:98`, que limita a `100` pedidos concurrentes y `300/min` por IP anónima).
  2. Cuando entra cualquier pedido a `/api/*`, `/account/*` o `/connect/*` **sin encabezado `Accept-Language`** o con un idioma distinto de `es`/`en` (por ejemplo `pt-BR`, `fr`, `curl`, scanners o bots HTTP), `AcceptLanguageHeaderRequestCultureProvider` no encuentra coincidencia y cae en `CustomRequestCultureProvider` (`LocalizationExtensions.cs:20-33`).
  3. Ese proveedor resuelve `ISystemSettingsService.GetPresentationAsync`, que:
     - emite **dos logs JSON `Information` por pedido** (`OperationLog`: `"Handling GetSystemPresentation"` y `"Handled GetSystemPresentation"`), inflando Log Analytics;
     - consulta Redis en cada pedido **antes** de que `GlobalRequestLimits` pueda cortar con `429`;
     - **y si Redis está caído o lento (ADR 0032)**, cae directo a PostgreSQL (`SystemSettingsReader.FindPresentationAsync` → `ApplicationDbContext`) **antes del limitador de concurrencia**, permitiendo que una ráfaga anónima sin `Accept-Language` agote las **15 conexiones** del pool Npgsql (`Maximum Pool Size=15` en B1ms) y tumbe `/health` (sacando a la única réplica del tráfico).
- **Gravedad:** **Crítica**.
- **Propuesta:**
  1. Mover `app.UseGlobalRequestLimits()` **antes** de `app.UseRequestLocalization()` (si rechaza con `429`, resolver el idioma del `ProblemDetails` únicamente con el encabezado `Accept-Language` en memoria y fallback `"es"`, sin tocar Redis ni PostgreSQL para tráfico descartado por abuso).
  2. En `LocalizationExtensions.cs:30`, inyectar `ISystemSettingsReader` (o un método liviano sin `OperationLog.RunAsync` ni armado de `InstalledFeatures`) en lugar de `ISystemSettingsService.GetPresentationAsync`.
- **El test que lo habría atrapado:** un test de integración en `RedisFailureTests` / `GlobalRequestLimitsTests` que, con Redis apagado y el cupo anónimo agotado (`429`), envíe 50 pedidos sin `Accept-Language` a `/api/settings/presentation` o `/account/login-methods` y verifique `0` consultas SQL a PostgreSQL y `0` logs `"Handling GetSystemPresentation"`.

---

### H2 · `ArcaRegistryCache` explota con `500` cuando Redis está caído o lleno (`OOM`) y culpa falsamente a ARCA cuando Redis está colgado, sin ningún test de integración propio

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryCache.cs:20-34`
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCache.cs:33`
  - `src/ArquitecturaBase.Application/Modules/Arca/Channels/Registry/ArcaRegistryPartySource.cs:30-33`
- **Qué falla, con un escenario concreto:**
  1. `ArcaRegistryCache.FindPersonAsync` (`:29`) envuelve `cache.GetOrCreateInOwnScopeAsync` únicamente con `catch (TimeoutException)`:
     - **Escenario A (Redis caído o reiniciándose, o lleno con `noeviction`):** `StackExchange.Redis` lanza `RedisConnectionException` o `RedisServerException` (`OOM command not allowed`), que heredan de `RedisException` y **no** de `TimeoutException`. La excepción escapa sin capturar y convierte «Completar con ARCA», la vista previa «¿La emito?» y el worker de facturación en un **`500 Internal Server Error` (`General.Unexpected`)**, aunque `IArcaRegistryClient` sea una simple lectura SOAP que podría ejecutarse directo contra ARCA.
     - **Escenario B (Redis pausado o lento > 3 s):** `StackExchange.Redis` lanza `RedisTimeoutException`, que **sí hereda de `TimeoutException`**. El `catch (TimeoutException)` (`:29-32`) lo atrapa asumiendo que *"ARCA did not answer in time"* y devuelve `ArcaServiceCheckStatus.Unavailable` → error de usuario **`Arca.Connection.Unavailable` («ARCA no está disponible»)** cuando ARCA está funcionando y el que no respondió fue Redis.
  2. No existe **ningún** test en `tests/` que instancie o pruebe `ArcaRegistryCache` con Redis caído, pausado o entre dos hosts (`ArcaRegistryClientTests` sólo prueba `IArcaRegistryClient`).
- **Gravedad:** **Alta**.
- **Propuesta:**
  - Atrapar `catch (Exception ex) when (RedisCache.IsUnavailable(ex))` en `ArcaRegistryCache`:
    - Si la excepción provino de Redis (antes de invocar la fábrica SOAP, diferenciable con una bandera local `var arcaCalled = false;` al entrar al callback `read`), registrar un `Warning` acotado por minuto (igual que `SystemSettingsReader`) y **consultar `IArcaRegistryClient.FindPersonAsync` directo en un scope propio**, cumpliendo de punta a punta el ADR 0032 («sin Redis la app sigue») también para facturar y completar clientes en modo `Solo`.
    - Reservar `ArcaServiceCheckStatus.Unavailable` exclusivamente para cuando quien venció o falló fue efectivamente la llamada HTTP/SOAP a ARCA.
- **El test que lo habría atrapado:** `ArcaRegistryCacheTests` en `Api.IntegrationTests/Modules/Arca/Registry` (con Redis apagado, Redis pausado y `FakeArca` sano) verificando que «Completar con ARCA» devuelva `200 OK` con los datos de `FakeArca` sin responder `500` ni culpar a ARCA.

---

### H3 · Datos personales de personas humanas en JSON en claro dentro de Redis (`ArcaRegistryPerson`) y hashes SHA-256 sin clave secreta sobre dominios enumerables (CUIT y teléfonos)

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryCache.cs:10-14, 24-27, 36-37`
  - `src/ArquitecturaBase.Application/Modules/Arca/Models/Registry/ArcaRegistryPerson.cs:7-20`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppDispatchCoordinator.cs:16-17`
- **Qué falla, con un escenario concreto:**
  1. **PII en claro en el valor (`:data`):** `ArcaRegistryCache` hashea la CUIT en la clave para no dejarla legible, pero serializa `ArcaRegistryPerson` **en texto plano UTF-8 JSON** en Redis durante 10 minutos (`RedisCache.cs:180`), viajando además por TCP sin TLS dentro del entorno (`provision-azure.sh:215, 359`). Cuando se consulta la CUIT de un monotributista o responsable inscripto persona humana (`IsHuman = true`), quedan en claro en memoria de Redis su **nombre, apellido y domicilio fiscal/particular completo (`Street`, `Locality`, `Province`, `PostalCode`)** — el mismo domicilio que la regla de privacidad `H31` (`ArcaRegistryPerson.cs:16`) prohíbe guardar en «Clientes» en PostgreSQL.
  2. **SHA-256 sin sal/clave (`HMAC`) en claves de Redis:** tanto `ArcaRegistryCache.cs:37` (`SHA256(cuit)`) como `WhatsAppDispatchCoordinator.cs:16` (`SHA256(recipient.Value)`) usan `SHA-256` directo sin clave secreta. En Argentina existen apenas ~200–300 millones de CUIT válidas por dígito verificador Módulo 11 y ~100–200 millones de móviles `+549...`: ante una captura de claves (`SCAN` / `MONITOR` / volcado de memoria), **todas las CUIT consultadas y todos los teléfonos activos se revierten por fuerza bruta en milisegundos** (a diferencia de `LoginCodes`, que usa `HMACSHA256` con `Authentication:LoginCode:HashKey`).
- **Gravedad:** **Alta**.
- **Propuesta:**
  1. Cifrar el payload de `ArcaRegistryCache` antes de pasarlo a `RedisCache` (usando `ArcaKeyRing` con AAD `(InstallationId, connectionId, cuit)` o un `IDataProtector` con propósito `"Arca.Registry.PersonCache.v1"`), o guardar en Redis un sobre cifrado `ProtectedArcaRegistryPerson(string Ciphertext)` de modo que en RAM de Redis y en la red interna jamás viajen nombres ni domicilios particulares en claro.
  2. Reemplazar `SHA256.HashData` sin sal por `HMACSHA256.HashData(secretKey, ...)` usando una clave secreta de la instalación (derivada con HKDF de `ArcaKeyRing` en ARCA y de `LoginCode:HashKey` en WhatsApp, que ya son obligatorias y compartidas entre réplicas de la misma instalación).
- **El test que lo habría atrapado:** un test de integración en `ArcaRegistryCacheTests` que consulte la CUIT de Juana Pérez (`San Martín 10, Rosario`), lea los bytes crudos de `IConnectionMultiplexer.GetDatabase().StringGetAsync(dataKey)` más `SCAN` de claves y verifique que ni `"Juana"`, ni `"San Martín"`, ni la CUIT ni su `SHA256` sin sal aparezcan en las claves o valores de Redis.

---

### H4 · Política `noeviction` sobre `256 MB` compartida entre datos sin tope y leases de coordinación: llenar el caché bloquea con `OOM` todos los turnos de WhatsApp

- **Archivo y línea:**
  - `docs/deploy/provision-azure.sh:180-182, 215`
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCacheOptions.cs:11-12`
  - `src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryQuota.cs:14-27`
  - `src/ArquitecturaBase.Application/Modules/Arca/Channels/Registry/ArcaRegistryPartySource.cs:27`
  - `src/ArquitecturaBase.AppHost/AppHost.cs:14`
- **Qué falla, con un escenario concreto:**
  1. En `provision-azure.sh:215`, `ca-redis-<cliente>` (`0,5 GiB` de contenedor) corre con `--maxmemory 256mb --maxmemory-policy noeviction` porque las leases exclusivas (`whatsapp:dispatch:*:lease`) usan `PEXPIRE` igual que los datos cacheados (`:data`), de modo que `volatile-lru` o `allkeys-lru` podría expulsar una lease activa.
  2. Sin embargo:
     - `RedisCacheOptions.MaximumPayloadBytes` permite por defecto **`1 MiB` por entrada** (y hasta `16 MiB` por configuración, `:11-12`) para cualquier uso futuro: bastan **256 entradas de 1 MiB** dentro de su TTL para clavar Redis en `256 MB`.
     - Las claves `arca:registry:person:{connectionId}:{hash}` no tienen tope global en Redis: `ArcaRegistryQuota` (`:18`) **no aplica ningún límite cuando `operatorId is null`** (`if (operatorId is not { } id) return true;`, caso de trabajadores en segundo plano) y es por operador en memoria; además `ArcaRegistryQuota.recent` (`ConcurrentDictionary<Guid, Dictionary<...>>`, `:14`) **nunca elimina las claves `Guid` de operadores inactivos**.
     - En local, `AppHost.cs:14` levanta `redis:8.6` sin `--maxmemory`, por lo que este límite jamás se ejercita en desarrollo.
  3. **Escenario:** cuando se sumen los cachés faltantes (consumo, modelos LLM, tablas ARCA, imágenes de marca) o haya una corrida masiva de consultas, si `used_memory` alcanza `256 MB`, Redis responde `RedisServerException: OOM command not allowed when used memory > 'maxmemory'` a **todo `SET`**, bloqueando `TryAcquireExclusiveLeaseAsync` y `ReleaseExclusiveLeaseAsync` (`SET 'cooldown'`). Resultado: **todos los envíos y códigos de ingreso de WhatsApp quedan paralizados** y `ArcaRegistryCache` devuelve `500`.
- **Gravedad:** **Alta**.
- **Propuesta:**
  1. Bajar el tope por defecto de `RedisCacheOptions.MaximumPayloadBytes` a **`65_536` (64 KiB)** (más que suficiente para ajustes, tickets, modelos, consumo y tablas paramétricas) y exigir un parámetro explícito `maxBytes` acotado si algún adaptador puntual necesitara hasta `256 KiB` (imágenes de marca).
  2. Agregar en `WhatsAppDispatchCoordinator` el respaldo en memoria cuando `RedisCache.IsUnavailable(ex)` (que ya incluye `RedisServerException` por `OOM`!) y en `ArcaRegistryCache` el respaldo directo a `IArcaRegistryClient`: con ambos respaldos activos, **incluso es seguro pasar Redis a `--maxmemory-policy allkeys-lru`** (o conservar `noeviction` sin que un pico de memoria corte jamás WhatsApp ni ARCA), y limpiar entradas vacías en `ArcaRegistryQuota.recent`.
  3. Configurar en `AppHost.cs:14` `--maxmemory 256mb --maxmemory-policy noeviction` (`.WithArgs(...)`) para paridad entre desarrollo y Azure.
- **El test que lo habría atrapado:** un test en `RedisFailureTests` con un contenedor `redis:8.6` iniciado con `--maxmemory 2mb --maxmemory-policy noeviction` que llene los 2 MB con claves de caché y verifique que los ajustes, `ArcaRegistryCache` y el envío de un código de ingreso por WhatsApp sigan completándose sin `500` ni bloqueo.

---

### H5 · `WhatsAppDispatchCoordinator.Lease.RenewAsync` cancela `LostOwnership` al primer fallo transitorio de Redis a los `10 s` aunque queden `50 s` de lease válida, abortando el `POST` a Meta y fabricando estados `Uncertain`

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppDispatchCoordinator.cs:12, 52-71`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppAccessProcessor.cs:126-131, 153-162`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppOutgoingProcessor.cs:105-107, 128, 137, 180-185`
- **Qué falla, con un escenario concreto:**
  - La lease se adquiere por **`60 s`** (`LeaseDuration`) y `RenewAsync` intenta extenderla cada **`10 s`**. El objetivo de tener un TTL 6 veces mayor que el intervalo de renovación es absorber fallas breves de red sin perder la exclusividad.
  - Pero en `WhatsAppDispatchCoordinator.cs:67-70`:
    ```csharp
    catch (Exception)
    {
        await lost.CancelAsync();
    }
    ```
  - **Escenario concreto:** en `t = 0 s` el worker adquiere el turno en Redis (válido hasta `t = 60 s`) e inicia `PrepareAsync` + `POST` a Meta Graph API (que tarda 12 s). En `t = 10 s`, un microcorte o pico de CPU en `ca-redis-<cliente>` hace que `RenewExclusiveLeaseAsync` venza a los 3 s (`t = 13 s`). **Aunque ningún otro proceso puede tomar ese turno en Redis hasta `t = 60 s` (quedan 47 s de exclusividad garantizada)**, el `catch (Exception)` cancela inmediatamente `LostOwnership`, **cortando el socket HTTP en pleno `POST` a Meta**. Como el request ya había salido, `WhatsAppAccessProcessor` y `WhatsAppOutgoingProcessor` marcan el mensaje como **`Uncertain`** permanente (nunca se reintenta por ADR 0018 y se pierde el `waMessageId` devuelto por Meta).
- **Gravedad:** **Alta**.
- **Propuesta:**
  - Guardar al adquirir y en cada renovación exitosa el instante monotónico de expiración confirmada (`confirmedUntil = timeProvider.GetUtcNow() + LeaseDuration`).
  - Si `RenewExclusiveLeaseAsync` devuelve **`false`** (respuesta confirmada de Redis indicando `GET != owner`), cancelar `lost` de inmediato.
  - Si lanza una **excepción de transporte/timeout**, **no** cancelar `lost` mientras `timeProvider.GetUtcNow() + SafetyMargin (p. ej. 10 s) < confirmedUntil`; reintentar a los `2–3 s`, y recién cancelar `lost` si se acerca el vencimiento real de los `60 s` sin haber podido renovar.
- **El test que lo habría atrapado:** un test de integración en `WhatsApp` con `RedisContainer.PauseAsync()` entre `t = 8 s` y `t = 15 s` durante un `SendAsync` simulado de Meta que tarda `16 s`: hoy aborta el envío y lo deja `Uncertain`; con la corrección, reintenta al despausar en `t = 15 s`, renueva antes de `t = 60 s` y completa como `Sent`.

---

### H6 · La invalidación post-commit de `SystemSettingsCache` usa el `CancellationToken` del request HTTP en 3 comandos secuenciales no atómicos (dejando Redis desincronizado si el cliente cierra la pestaña), y `ArcaRegistryPartySource` toma el lock de escritura del ticket WSAA antes de mirar Redis

- **Archivo y línea:**
  - `src/ArquitecturaBase.Application/Services/Settings/SystemSettingsService.cs:102-105`
  - `src/ArquitecturaBase.Application/Services/Settings/BrandImageService.cs:89`
  - `src/ArquitecturaBase.Infrastructure/Caching/SystemSettingsCache.cs:15-20`
  - `src/ArquitecturaBase.Application/Modules/Arca/Channels/Registry/ArcaRegistryPartySource.cs:28-30`
  - `src/ArquitecturaBase.Application/Modules/Arca/Services/Connection/ArcaAccessTicketStore.cs:16-19, 48`
- **Qué falla, con un escenario concreto:**
  1. **Invalidación cancelable por el navegador y no atómica (`SystemSettings`):**
     - En `SystemSettingsService.cs:104` y `BrandImageService.cs:89`, **después** de que `ExecuteInTransactionAsync` ya hizo `COMMIT` en PostgreSQL, se llama `await cache.InvalidateAsync(cancellationToken)` pasando `HttpContext.RequestAborted`.
     - Además, `SystemSettingsCache.InvalidateAsync` (`:17-19`) ejecuta **3 `RemoveAsync` secuenciales** sobre 3 hash tags distintos (`{settings:system}`, `{settings:presentation:v4}`, `{settings:branding:v2}`).
     - **Escenario:** el administrador guarda colores/marca/modo de registro y cierra la pestaña o pierde señal móvil justo después del commit (o entre el primer `RemoveAsync` y el segundo) con **Redis 100 % sano**. El token aborta `InvalidateAsync`: PostgreSQL ya confirmó la nueva revisión, `settings:system` se borró, pero **`settings:presentation:v4` y `settings:branding:v2` quedan con los valores viejos durante 60 s** en todas las sesiones. *(Además, si Redis está caído al guardar, el `500` post-commit hace que al pulsar «Guardar» de nuevo el administrador reciba `409 Conflict` porque `Revision` ya subió en la base).*
  2. **Lock transaccional en PostgreSQL antes de consultar Redis (`ArcaRegistryPartySource.cs:28-30`):**
     - En cada cambio de renglón de «¿La emito?», `ArcaRegistryPartySource.FindAsync` llama **primero** a `access.OpenAsSignerAsync(Constancia)` (`:28` → `ArcaAccessTicketStore.LeaseAsync`, que abre una **transacción de escritura y toma `pg_advisory_xact_lock`** en PostgreSQL sobre el ticket WSAA) y **recién después** consulta `registry.FindPersonAsync` en Redis (`:30`), desperdiciando en PostgreSQL buena parte del beneficio de tener la CUIT cacheada en Redis.
- **Gravedad:** **Alta**.
- **Propuesta:**
  1. Unificar las 3 claves de `SystemSettings` en **una única clave/instantánea interna** (`settings:snapshot:v1`, un solo `RemoveAsync` atómico y una sola consulta SQL en miss) y ejecutar **toda** invalidación post-commit con **`CancellationToken.None`** (ya acotada por los `3 s` de `AsyncTimeout` de `StackExchange.Redis`, igual que `RedisCache.cs:200`).
  2. *(Opcional a criterio del titular frente al ADR 0032):* si `InvalidateAsync` falla por `RedisCache.IsUnavailable(ex)` tras un commit ya confirmado de configuración con TTL corto, registrar `Warning` y devolver `204/200` en vez de `500` evita falsas alertas `api-5xx` y el `409 Conflict` inmediato al reintentar en pantalla.
  3. En `ArcaRegistryPartySource` / `ArcaRegistryCache`, buscar primero por `(connectionId, cuit)` en Redis y mover `access.OpenAsSignerAsync(Constancia)` **adentro de la fábrica de miss** de `ArcaRegistryCache`.
- **El test que lo habría atrapado:** un test en `SystemSettingsReaderCacheTests` que pase un `CancellationToken` que se cancela apenas confirma `UpdateSectionAsync` y verifique que las 3 lecturas (`FindRegistrationModeAsync`, `FindPresentationAsync`, `FindBrandingAsync`) devuelvan inmediatamente los valores nuevos; y un test con `DbCommandInterceptor` en `ArcaRegistryPartySource` verificando `0` `pg_advisory_xact_lock` en un cache hit de CUIT.

---

### H7 · Brechas de seguridad y aprovisionamiento de `ca-redis-<cliente>` en `provision-azure.sh`: sin TLS (contradiciendo la documentación), `PATCH` que no reaplica argumentos ni espera readiness, y comandos destructivos sin ACL

- **Archivo y línea:**
  - `docs/deploy/provision-azure.sh:183-224, 357-361`
  - `docs/guides/despliegue.md:124, 171`
  - `docs/guides/agregar-cache.md:30`
  - `docs/architecture/backend.md:152`
- **Qué falla, con un escenario concreto:**
  1. **Sin TLS entre la Api y Redis pese a lo documentado:** `despliegue.md:124, 171`, `agregar-cache.md:30` y `backend.md:152` exigen *"TLS y acceso privado en producción"*. Sin embargo, `provision-azure.sh:215, 359` levanta `redis-server` en TCP plano (`6379`, sin `--tls-port`) y conecta con `$REDIS_APP:6379,password=$redis_password,abortConnect=false` (sin `ssl=true`). Aunque el ingress tiene `"external": false` y vive aislado en el entorno `cae-arquitecturabase-<cliente>` del cliente (sin exposición a Internet ni a otros clientes), a nivel aplicación tanto `AUTH` como los payloads viajan sin TLS de Redis, en contradicción directa con las tres guías del repositorio.
  2. **Re-ejecución de `provision-azure.sh` no actualiza los argumentos de Redis y no espera a que el `PATCH` termine (`:205-224`):**
     - La guarda de la línea `205` (`if [[ image != "$redis_image" ]]`) sólo mira el nombre de la imagen (`.../redis:8.6`). Si se corrige un parámetro crítico en la línea `215` (`--maxmemory`, `--maxmemory-policy`, `--rename-command` o TLS) manteniendo `redis:8.6`, **volver a correr `provision-azure.sh` sobre `dev` o sobre los clientes existentes saltea silenciosamente el `PATCH`** y deja los contenedores viejos intactos.
     - Además, a diferencia de `create_app` (`:167-178`), el `az rest --method PATCH` (`:222`) no espera `provisioningState == Succeeded` ni salud de la revisión.
  3. **Superficie de comandos sin restringir:** `redis-server` corre con el usuario `default` con permisos completos (`+@all`, incluyendo `CONFIG`, `DEBUG`, `FLUSHALL`, `MODULE`, `REPLICAOF`).
- **Gravedad:** **Media-Alta**.
- **Propuesta:**
  1. Alinear código/script y documentación: o bien habilitar TLS interno en `ca-redis-<cliente>` (certificado autofirmado generado en `provision-azure.sh` como los PFX de OpenIddict, `--tls-port 6379 --port 0` y `ssl=true` con validación del thumbprint/certificado en `CachingRegistration`), o bien documentar explícitamente como decisión del titular que dentro del entorno aislado `cae-arquitecturabase-<cliente>` el transporte es TCP interno (`external: false`) con cifrado de payloads sensibles en aplicación (**H3**).
  2. Quitar la guarda que saltea el `PATCH` cuando la imagen coincide (o comparar también los `args` actuales de la Container App) y esperar `provisioningState == Succeeded` tras el `PATCH`.
  3. Restringir ACL del usuario de Redis a los comandos que realmente usa `RedisCache` / `StackExchange.Redis` (bloqueando `-@dangerous`, `-FLUSHALL`, `-FLUSHDB`, `-CONFIG`, `-DEBUG`, `-REPLICAOF`, `-MODULE`).
- **El test que lo habría atrapado:** un test sobre `provision-azure.sh` / auditoría documental que contraste las opciones de conexión de `provision-azure.sh:359` con `docs/guides/despliegue.md` y verifique que una re-ejecución actualice `args` aunque no cambie el tag `8.6`.

---

### H8 · Incompatibilidad potencial entre dos revisiones de la Api al publicar: claves sin versión de esquema propia, `JsonException` no tratada como miss/indisponibilidad, y `AsyncLocal` (`ICurrentUser` / `CurrentUICulture`) filtrado adentro del scope de fábrica

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Caching/SystemSettingsCache.cs:11-13`
  - `src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryCache.cs:36-37`
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCache.cs:33, 163-169, 256-266`
  - `src/ArquitecturaBase.Api/RequestContext/CurrentUser.cs:8-19`
- **Qué falla, con un escenario concreto:**
  1. **Despliegue gradual entre Revisión N y Revisión N+1 (`publish-azure.yml:188-210`):**
     - `DatabaseSeeder` invalida `SystemSettingsCache` cuando N+1 arranca, pero **antes** de que Container Apps redirija el tráfico: durante los `10–20 s` de probes, la Revisión N vuelve a escribir su JSON en Redis.
     - `SystemSettingsCache.CacheKey` (`"settings:system"`) y `ArcaRegistryCache` (`"arca:registry:person:..."`) **no llevan versión de esquema propia** (sólo el `:v1:` global del envoltorio `RedisCacheKey`).
     - Si entre dos despliegues cambia de forma incompatible un DTO/enum sin cambiar la clave (o si se reduce `MaximumPayloadBytes`), `RedisCache.Deserialize<TValue>` (`:259-265`) lanza `InvalidOperationException` o `JsonException`. Como `RedisCache.IsUnavailable` (`:33`) sólo reconoce `RedisException or TimeoutException`, **todo pedido falla con `500 Internal Server Error`** hasta que expire la clave o termine el solapamiento.
  2. **Fuga de `AsyncLocal` hacia la fábrica de `GetOrCreateInOwnScopeAsync` (`RedisCache.cs:163-169`):**
     - `scopes.CreateAsyncScope()` aísla instancias scoped (`ApplicationDbContext`), pero **no limpia `AsyncLocal`**.
     - Dentro del delegado `read(...)`, `IHttpContextAccessor.HttpContext` sigue apuntando al request HTTP que sufrió el cache miss (`CurrentUser.UserId` devuelve el usuario de ese pedido) y `CultureInfo.CurrentUICulture` conserva el idioma (`es` o `en`) de ese usuario.
     - Hoy ni `SystemSettingsReader` ni `ArcaRegistryClient` leen `ICurrentUser` ni recursos traducidos, por lo que **hoy no hay fuga activa**; pero cualquier lector futuro que use `ICurrentUser` o un `.resx` dentro de una fábrica bajo clave compartida contaminará el caché global con los datos o el idioma del primer usuario que hizo miss.
- **Gravedad:** **Media-Alta**.
- **Propuesta:**
  1. Exigir sufijo explícito de versión de contrato (`:v1`, `:v2`, …) en **toda** `RedisCacheKey` de datos.
  2. Si `Deserialize<TValue>` falla por `JsonException` o por exceso de tamaño respecto al `MaximumPayloadBytes` actual, registrar un `Warning` (sin volcar el payload), tratarlo como **cache miss de lectura directa** (ejecutando la fábrica en scope propio sin sobrescribir la clave compartida si otra revisión la está usando, o borrándola una vez) en lugar de devolver `500`.
  3. En `RedisCache.GetOrCreateInOwnScopeAsync`, envolver la ejecución de `read(...)` con `CultureInfo.CurrentCulture = CultureInfo.InvariantCulture`, `CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture` y limpiar/suprimir `HttpContext` ambiente (más un test en `CacheBoundaryTests` que prohíba que `<TReader>` dependa de `ICurrentUser`, `IRequestInfo`, `IPermissionService` o `IHttpContextAccessor`).
- **El test que lo habría atrapado:** un test en `RedisCacheTests` donde el Host A (Revisión N) escribe un payload incompatible o mayor al límite del Host B (Revisión N+1) en la misma clave y verifica que el Host B no responda `500`, más un test que verifique que `CultureInfo.CurrentUICulture` e `ICurrentUser.UserId` dentro de `GetOrCreateInOwnScopeAsync` no hereden los del llamador.

---

### H9 · Lecturas calientes sin caché en el caparazón, en los sondeos de 5 s y en llamadas externas lentas (Marca, singletons de módulos, ticket WSAA de ARCA, Meta Usage, catálogo de modelos IA y clasificación Jira)

- **Archivo y línea:**
  - Marca: `src/ArquitecturaBase.Application/Services/Settings/BrandImageService.cs:62-72`; `src/ArquitecturaBase.Api/Controllers/SettingsController.cs:109-119`
  - Singletons de módulos: `WhatsAppSettingsReader.cs:12-16`; `FormSettingsReader.cs:18-22`; `HelpdeskSettingsReader.cs:11-15`; `AiConnectionReader.cs:11-15`; `AiBusinessInformationReader.cs:9-11`; `WhatsAppAssistantAgentReader.cs:12-15`
  - ARCA: `ArcaAccessTicketProvider.cs:34-43`; `ArcaAccessTicketStore.cs:45-58`; `ArcaConnectionReader.cs:42-46`; `ArcaStructuredCatalogFeed.cs:30-40`
  - Proveedores externos en vivo: `WhatsAppPricingAnalyticsClient.cs:30-70` (`WhatsAppUsageService.cs:46`); `AiConnectionTestService.cs:14-27`; `JiraHelpdeskTicketClient.cs:89-125`
- **Qué falla, con un escenario concreto:**
  1. **Logo e ícono públicos (`[AllowAnonymous]`):** cada pedido a `/api/settings/brand/logo` o `/icon` (correos, pestañas, login, revalidaciones `If-None-Match`) hace `SELECT` con tracking a `SystemSettings` en PostgreSQL (salteando Redis) y abre el stream HTTP de Azure Blob **antes** de devolver `304 Not Modified` (o `404` si la empresa no subió logo).
  2. **Ticket WSAA de ARCA:** durante las 12 h en que el ticket ya es válido, **cada comprobante, preview o consulta de padrón** abre una transacción de escritura y toma `pg_advisory_xact_lock` en PostgreSQL (`ArcaAccessTicketStore.LeaseAsync`), mientras `ArcaConnectionReader.FindTicketAsync` (`AsNoTracking`) está sin uso y no hay caché en Redis.
  3. **Llamadas HTTP externas en vivo al abrir pantallas o clasificar:**
     - Abrir `/configuracion/consumo` o `/configuracion/whatsapp` (y cada `Alt-Tab` por `staleTime: 0`) pega en vivo a Meta Graph API (`15 s` timeout, sin caché ni coordinación de misses, afectando `WhatsAppHealth` si Meta devuelve `429`).
     - Abrir `/configuracion/ia` (o guardar retención sin tocar la clave) llama `POST /api/ai/connection/models`, que con clave guardada pagina en vivo OpenAI o hasta 20 páginas HTTP de Anthropic.
     - Cada ticket nuevo de Soporte hace ~6 llamadas HTTP secuenciales a Jira (`createmeta` + `/priority/{id}`) sin caché.
  4. **Singletons de módulos:** `WhatsAppSettings`, `AiConnection` (metadata), `AiBusinessInformation`, `BusinessFormsSettings`, `WhatsAppAssistantAgent` y `HelpdeskSettings` golpean PostgreSQL miles de veces por minuto con 20 operadores en el chat de WhatsApp (sondeo cada 5 s) y en cada `/account/login-methods`.
- **Gravedad:** **Alta**.
- **Propuesta:** implementar los adaptadores de caché detallados en la **Tabla 1.2** con `RedisCache.GetOrCreateInOwnScopeAsync` (`keep` para proveedores externos; `ProtectedCredentials` cifrado para el ticket WSAA; sólo `CredentialChange == Keep` por `{provider}:{revision}` para modelos IA; y fallback `AsNoTracking` a PostgreSQL ante `RedisCache.IsUnavailable`).
- **El test que lo habría atrapado:** tests de integración por área que verifiquen: 1) `0` consultas a PostgreSQL y `0` lecturas de Blob en `GET /api/settings/brand/logo` con `If-None-Match` vigente; 2) `0` `pg_advisory_xact_lock` cuando el ticket WSAA vigente está en caché; 3) `1` sola llamada HTTP a Meta, LLM o Jira ante dos aperturas seguidas o 10 pedidos concurrentes.

---

### H10 · `WhatsAppAccessProcessor` espera el turno de un destinatario haciendo polling en memoria hasta `30 s` dentro de la única cola secuencial `whatsapp-access`, frenando los códigos de ingreso de los demás usuarios

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppInfrastructureRegistration.cs:252`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppAccessProcessor.cs:97-119`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppDispatchCoordinator.cs:19-31`
- **Qué falla, con un escenario concreto:**
  - A diferencia de `whatsapp-outgoing` (particionada en 64 colas por contacto, `:274`), `whatsapp-access` es **una única cola local secuencial** (`wolverine.LocalQueue(AccessQueue).Sequential()`, `:252`) que despacha los códigos de ingreso, invitaciones y mensajes de orientación de **toda la instalación**.
  - Cuando el teléfono del Usuario A está en `'cooldown'` de 6 s (o retenido 20 s por un envío de documento/Flow del chat a ese mismo número), `WhatsAppAccessProcessor.SendAttemptAsync` llama `coordinator.AcquireAsync` (`:97`), que **hace `Task.Delay(250 ms)` hasta 120 veces (`30 s`) bloqueando la única fibra de `whatsapp-access`**.
  - **Escenario:** el Usuario A pulsa un botón de orientación en WhatsApp y enseguida pide su código de ingreso en la web (o tiene una respuesta del asistente saliendo), mientras los Usuarios B, C y D piden sus códigos de ingreso por WhatsApp. Los códigos de B, C y D quedan frenados en fila detrás del polling de Redis del teléfono de A.
- **Gravedad:** **Media**.
- **Propuesta:** agregar en `IWhatsAppDispatchCoordinator` un intento rápido sin espera larga (`TryAcquireAsync`, o `maxWait` corto de `<= 500 ms`) para `WhatsAppAccessProcessor`: si el destinatario A está ocupado o en cooldown de 6 s, diferir la fila de A en `QueuedDeliveries` por `6 s` (`source.DeferAsync(claimed.Id, WhatsAppDispatchPacing.RecipientWait, ...)` sin gastar intentos) y pasar de inmediato en el mismo milisegundo al código de ingreso del Usuario B.
- **El test que lo habría atrapado:** un test de integración en `WhatsAppAccessQueueTests` que tome la lease de Redis del teléfono A por 15 s, encole un código para A y otro para B, y verifique que el código de B salga en `< 1 s` sin esperar la lease de A.

---

### H11 · Cinco viajes de red secuenciales a Redis en cada cache miss (`Release` redundante tras `Publish`) y tormenta de sondeo cada `25 ms` sin jitter cuando varios pedidos esperan la misma fábrica

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCache.cs:129-211`
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCacheScripts.cs:24-38`
  - `src/ArquitecturaBase.Infrastructure/Caching/RedisCacheOptions.cs:20-21`
- **Qué falla, con un escenario concreto:**
  1. **5 RTTs por miss:** en un cache miss normal, `RedisCache.GetOrCreateInOwnScopeAsync` hace: 1) `GET dataKey` (`:131`), 2) `SET leaseKey NX` (`:149`), 3) segundo `GET dataKey` (`:156`), 4) `EVAL Publish` (`:186`, que **ya hace `DEL leaseKey`** en `RedisCacheScripts.cs:27`), y 5) en el `finally` (`:199`) ejecuta **siempre** otro `EVAL Release` sobre `leaseKey` aunque `Publish` ya la haya borrado.
  2. **Sondeo agresivo sin jitter (`25 ms`):** cada pedido que espera a que otro llene una clave lenta (p. ej. una consulta a ARCA o Meta de `8 s`) ejecuta **2 comandos Redis (`GET` + `SET NX`) cada `25 ms` (`80 comandos/s` por pedido)**. Con `30` pedidos esperando la misma clave, un solo contenedor `0,25 vCPU` de `ca-redis-<cliente>` recibe **`2.400 comandos/s`** de spin-wait, además de usar `CancellationTokenSource` y `Task.Delay` del reloj del sistema sin `TimeProvider` (`:121, 209`).
- **Gravedad:** **Media**.
- **Propuesta:**
  1. Unificar `GET dataKey` + `SET leaseKey NX PX` en un único script Lua `GetOrAcquireLease` (devuelve los bytes si existe `:data`, o adquiere `:lease` en 1 solo RTT gracias al hash tag común `{clave}`), y saltar `Release` en `finally` cuando `Publish` ya devolvió `1` (**baja cada miss de 5 RTTs a 2 RTTs**, y cada iteración de espera de 2 RTTs a 1 RTT).
  2. Usar backoff progresivo con jitter en la espera (`25 ms → 50 ms → 100 ms` ± jitter) e inyectar `TimeProvider` en `RedisCache`.
- **El test que lo habría atrapado:** un test unitario/integración sobre `RedisCache` con contador de comandos del multiplexor que exija `<= 2` comandos a Redis en un cache miss con publicación exitosa.

---

### H12 · `WhatsAppOutgoingProcessor` deja el cooldown de `6 s` en Redis aunque el envío falle en `PrepareAsync` o en la guarda previa sin haber invocado a Meta

- **Archivo y línea:**
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppOutgoingProcessor.cs:105-128, 252-261`
  - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppDispatchCoordinator.cs:73-86`
- **Qué falla, con un escenario concreto:**
  - `WhatsAppOutgoingProcessor.SendNextAsync` adquiere el turno de Redis en la línea `105`, **antes** de preparar un Flow (`PrepareAsync`, `:112`, que puede fallar localmente o contra WABA) y **antes** de validar `MarkAssistantMessageEffectAsync` / `MarkFormActionMessageEffectAsync` (`:120-124`, que hace `return true;` si la reserva expiró o el teléfono cambió).
  - Al salir del bloque `await using var lease`, `Lease.DisposeAsync()` (`WhatsAppDispatchCoordinator.cs:79`) ejecuta siempre `ReleaseExclusiveLeaseAsync(..., WhatsAppDispatchPacing.RecipientWait)`, grabando `'cooldown'` por **`6 s`** en Redis aunque `providerInvoked` sea `false` y nunca se haya enviado un mensaje al destinatario en Meta, demorando innecesariamente el siguiente mensaje válido del chat o de acceso a esa persona.
- **Gravedad:** **Baja**.
- **Propuesta:** adquirir la lease justo antes de `Mark*MessageEffectAsync` / `client.SendAsync` (después de `PrepareAsync`), o exponer `lease.ReleaseWithoutCooldown()` / marcar `lease.MarkUsed()` recién antes de `providerInvoked = true` para que `DisposeAsync` haga `DEL` inmediato (`TimeSpan.Zero`) cuando Meta no fue llamada.
- **El test que lo habría atrapado:** un test en `WhatsAppOutgoing` donde un envío Flow falla en `PrepareAsync` seguido inmediatamente de un mensaje de texto del operador al mismo contacto, verificando que el texto salga sin esperar 6 s de cooldown en Redis.

---

## 4. Lo que está bien

1. **Encapsulamiento estricto y ausencia de cachés locales paralelos (`ADR 0009` + `CacheBoundaryTests.cs:15-38`):**
   - Sólo `RedisCache` y `CachingRegistration` referencian `StackExchange.Redis` en toda la solución, no hay ningún `Set` público fuera de `GetOrCreateInOwnScopeAsync`, y `CacheBoundaryTests` bloquea por IL tanto escrituras directas como `AddMemoryCache`, `AddDistributedMemoryCache` y `AddHybridCache`.
2. **Coordinación atómica contra estampidas y contra republicación obsoleta (`RedisCache.cs:148-206` + `RedisCacheScripts.cs:21-38`):**
   - El par `{clave}:data` / `{clave}:lease` comparte hash slot (compatible con Redis Cluster); `Invalidate` borra dato y lease juntos; y `Publish` verifica en Lua que el `owner` de la lease siga intacto antes de hacer `SET ... PX`, impidiendo que una fábrica lenta iniciada antes de un `PATCH` republique un valor viejo después del commit. `RedisCacheConcurrencyTests` verifica este invariante con dos hosts independientes y Redis real.
3. **Resiliencia ante sockets colgados y degradación limpia del núcleo (`ADR 0032` + `RedisFailureTests.cs:40-190`):**
   - `CachingRegistration.cs:33-51` fija timeouts de `3 s`, `AbortOnConnectFail = false`, `BacklogPolicy.FailFast` y `HealthStatus.Degraded` en `/health` (sin tocar `/alive`, que además tiene ventana cacheada de `2 s` en `CachedHealthCheckService` para evitar tormentas de probes).
   - `RedisCache.CommandAsync` convierte tanto cancelaciones ajenas al token del llamador como el `InvalidOperationException` del pipe al cerrar un socket muerto en excepciones reconocidas por `RedisCache.IsUnavailable`, probado con `RedisContainer.StopAsync()`, `RedisContainer.PauseAsync()` y `DroppedSocketRedis`.
   - `SystemSettingsReader` degrada a PostgreSQL con limitación de log a **un `Warning` por proceso y por minuto** (`TryOpenWarningWindow` con `Interlocked.CompareExchange`), y `DatabaseSeeder` no bloquea el arranque si Redis está caído.
4. **Aislamiento de prefijos, métricas limpias y separación de responsabilidades (`ADR 0032` + `ADR 0039`):**
   - `Caching:KeyPrefix` es obligatorio fuera de Development y Testing (`CachingRegistrationTests`), evitando colisiones si dos ambientes compartieran servidor.
   - Las métricas de `ArquitecturaBase.Caching` (`cache.hits`, `cache.misses`, `cache.factory.duration`, `cache.lease.wait.duration`, `cache.payload.size`) no exponen claves ni datos personales en etiquetas.
   - Los permisos se memorizan por scope en `PermissionService` (1 consulta indexada por pedido, sin Redis), `InstalledFeatures` se compone fuera del caché de presentación, y la mensajería/jobs viven en Wolverine y Hangfire sobre PostgreSQL sin usar Redis como broker.
5. **Dimensionamiento base de red y memoria del contenedor en Azure (`provision-azure.sh:185-220`):**
   - Cada cliente tiene su `ca-redis-<cliente>` aislado en su propio entorno `cae-arquitecturabase-<cliente>`, con ingress `external: false` (sin puerto público en Internet), contraseña aleatoria de 256 bits (`random_hex 32`) guardada como `secretRef`, sin persistencia a disco y con `--maxmemory 256mb` reservando la mitad de los `0,5 GiB` del contenedor para evitar que el kernel mate el proceso por `OOMKilled`.

---

## 5. Reglas generales propuestas para `docs/architecture/premisas-de-la-plantilla.md`

Para consolidar el uso seguro de Redis en todas las áreas actuales y futuras, se proponen estas seis reglas en la premisa de caché, cada una acompañada del test automático que la hace cumplir:

| # | Regla propuesta para las premisas | Test automático que la hace cumplir |
|---|---|---|
| **R1** | **Versión de contrato por clave y autocuración al deserializar:** toda `RedisCacheKey` de datos termina en `:v<N>` propio de su proyección; un cambio incompatible en su DTO o enum incrementa `<N>`, y un fallo de `JsonSerializer` o exceso de tamaño al leer se trata como cache miss con `Warning` (nunca como `500`), para que dos revisiones de la Api convivan sin errores durante el despliegue. | Test en `CacheBoundaryTests` que inspeccione todas las instancias estáticas/constantes de `RedisCacheKey` de datos exigiendo sufijo `:v<N>`, y test en `RedisCacheTests` con dos hosts de esquemas distintos sobre la misma clave verificando ausencia de `500`. |
| **R2** | **Prohibido guardar secretos en claro o datos personales sin cifrar, ni hashear identificadores cortos sin HMAC:** en Redis nunca entran claves privadas, API keys ni `Token`/`Sign` en claro; si una proyección transitoria contiene datos personales (nombre, domicilio, teléfono, CUIT de persona humana), su valor se cifra con el anillo del área/Data Protection y todo identificador en la clave se deriva con `HMACSHA256` y secreto de la instalación, nunca `SHA-256` sin sal. | Test en `CacheBoundaryTests` que verifique que ningún `TValue` pasado a `GetOrCreateInOwnScopeAsync` exponga propiedades `Password`, `ApiKey`, `PrivateKey`, `Token`, `Sign`, `Email`, `Phone`, `Street` o `FirstName`/`LastName` en claro ni llame a `SHA256.HashData` en adaptadores de caché. |
| **R3** | **Fábricas sin estado ambiente (`AsyncLocal` limpio):** ninguna fábrica de `GetOrCreateInOwnScopeAsync` puede leer `ICurrentUser`, `IRequestInfo`, `IPermissionService`, `IHttpContextAccessor` ni `CultureInfo.CurrentUICulture` implícita; todo filtro que cambie el resultado (`userId`, `culture`, `zoneId`, `connectionId`, `revision`) viaja explícito en `TState` y en la `RedisCacheKey`, y `RedisCache` ejecuta la fábrica con `InvariantCulture` y sin `HttpContext` ambiente. | Regla en `CacheBoundaryTests` sobre el grafo de constructores de cada `TReader` usado en `GetOrCreateInOwnScopeAsync` prohibiendo `ICurrentUser`/`IHttpContextAccessor`/`IPermissionService`, más test en `RedisCacheTests` comprobando `CurrentUICulture == InvariantCulture` adentro de la fábrica. |
| **R4** | **Todo uso de Redis declara y prueba su conducta con Redis caído, colgado y `OOM` (`ADR 0032`):** toda lectura cacheada (de PostgreSQL o de un proveedor externo) y toda coordinación entre réplicas atrapa `RedisCache.IsUnavailable` y degrada al origen o a coordinación local en modo `Solo`, sin devolver `500` ni atribuir la caída de Redis al proveedor externo; y toda invalidación post-commit corre con `CancellationToken.None` sobre una única clave o hash tag atómico. | Ampliar `RedisFailureTests` para exigir un caso con Redis apagado, pausado y en `--maxmemory` (`OOM`) por cada implementación registrada de `Interfaces/Integrations/Caching` y por `IWhatsAppDispatchCoordinator`, más regla IL que prohíba pasar el `CancellationToken` del método HTTP a `InvalidateAsync` tras `ExecuteInTransactionAsync`. |
| **R5** | **Presupuesto de memoria frente a los `256 MB`:** el tamaño máximo por entrada de `RedisCache` es `64 KiB` por defecto (y nunca más de `256 KiB` con cota explícita); no se cachean colecciones de miles de filas ni datos sin cota de cardinalidad/cuota global, y ningún middleware previo a `UseGlobalRequestLimits` puede consultar Redis o PostgreSQL. | Test de configuración de `RedisCacheOptions` verificando `MaximumPayloadBytes <= 65_536` por defecto, test de pipeline HTTP en `GlobalRequestLimitsTests` verificando que el orden de middlewares corte abuso anónimo antes de cualquier lectura de ajustes, y paridad de `--maxmemory 256mb` en `AppHost`. |
| **R6** | **Paridad entre infraestructura desplegada y documentación de seguridad:** la configuración de `ca-redis-<cliente>` en `provision-azure.sh` (transporte/TLS, ACL de comandos, `--maxmemory`, política y actualización idempotente de `args`) coincide con `docs/guides/despliegue.md` y se reaplica aunque no cambie el tag de la imagen. | Test documental/script en `ArchitectureTests` (o arnés de validación de despliegue) que verifique que `provision-azure.sh` reenvíe el template cuando cambian `args` y que las directivas de TLS/red documentadas coincidan con la cadena `redis-connection`. |

---

## 6. Lo que no se pudo verificar (`no verificado`)

Por la restricción expresa de trabajar sólo en lectura sin compilar, sin ejecutar suites y sin consultar recursos vivos de Azure mientras otra sesión programa `MW4` en este mismo checkout:

1. **Consumo real de memoria (`INFO memory`: `used_memory`, `used_memory_peak`, `mem_fragmentation_ratio`) y tasa de aciertos en `ca-redis-dev` y en instalaciones `prod-<cliente>` activas (`no verificado`):** no se ejecutaron comandos `az containerapp` ni `redis-cli INFO` contra Azure para medir la huella real actual del contenedor de `0,5 GiB`.
2. **Configuración efectiva de la revisión activa de `ca-redis-*` hoy desplegada en Azure (`no verificado`):** se auditó `docs/deploy/provision-azure.sh`, pero por la guarda de la línea `205` (`image != $redis_image`) no se pudo comprobar sin consultar Azure si alguna instalación creada antes de un ajuste del script quedó con argumentos anteriores.
3. **Ejecución en vivo de las suites `RedisCacheTests`, `RedisCacheConcurrencyTests`, `RedisFailureTests` y `CacheBoundaryTests` (`no verificado`):** se verificó su código fuente completo línea por línea, sin correr `dotnet test` ni contenedores de Testcontainers.
4. **Comportamiento cifrado a nivel red interna de Envoy/ACA entre `ca-arquitecturabase-<cliente>` y `ca-redis-<cliente>` en el plano de consumo de Central US (`no verificado`):** se verificó que a nivel protocolo Redis (`provision-azure.sh:191, 215, 359`) el tráfico va en TCP plano sin `--tls-port` ni `ssl=true`, sin inspeccionar en ejecución el encapsulamiento mTLS interno entre sidecars de Azure Container Apps.
