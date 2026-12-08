# Épica `EC`, escalabilidad, consultas, locks, caché y carga: diseño de referencia

Baja a carpetas, archivos, esquemas EF/SQL, claves de `RedisCache`, orden de advisory locks, contratos HTTP y pruebas cada uno de los diez tickets (`EC-1` a `EC-10`) de [`docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`](../plans/2026-12-08-escalabilidad-consultas-y-carga.md), originados en la [revisión de consultas y carga del 2026-12-08](../reviews/2026-12-08-antigravity-consultas-y-carga.md). **Sin programar.**

---

## 1. Convenciones transversales de este diseño

- **Rutas:** desde la raíz de `ArquitecturaBase` (`src/`, `tests/`, `docs/`) y desde `../ArquitecturaBaseFront/` (`src/`, `docs/`). Cada archivo indica **nuevo**, **cambia** o **se borra**.
- **Convivencia de migraciones (`MigrationCoexistenceTests`):**
  - Toda migración de `EC-1` a `EC-10` es **100 % aditiva** (nuevos índices, nuevas tablas o columnas con `DEFAULT` no nulo / anulables toleradas por la versión anterior).
  - Ninguna migración renombra ni elimina columnas o tablas existentes, ni agrega `CHECK` sobre columnas que la imagen anterior ya escribe.
- **Límite de dependencias por constructor (`ServiceDependencyLimitTests`):** máximo **8 dependencias** por constructor en servicios y helpers. Si un servicio existente ya tiene 8 dependencias (como varios en Formularios, IA y WhatsApp), el nuevo colaborador (por ejemplo `FormCatalogReferenceRecorder` o un caché de módulo) entra dentro del helper/lector dueño ya inyectado (`IFormSettingsReader`, `IWhatsAppSettingsReader`, `IArcaAccessTicketProvider`, etc.), sin inflar el constructor del caso de uso.
- **Cierre de cada ticket:**
  - Back: `dotnet build ArquitecturaBase.slnx` con `0` advertencias; `Domain.UnitTests`, `Application.UnitTests` y `ArchitectureTests` enteros; `Api.IntegrationTests` de todas las áreas tocadas + `MigrationsTests`.
  - Front: `npx tsc -b`, `npm run lint`, `npx vitest related --run <archivos tocados>` (o `npm run test` si toca `src/test/`) y `npx playwright test <spec>` sólo si cambió el recorrido o componente de una escena visual.

---

## 2. Catálogo transversal de claves en `RedisCache` ([ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md) + [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md))

Todas las entradas nuevas usan exclusivamente `RedisCache.GetOrCreateInOwnScopeAsync` y su adaptador de área/módulo (como `SystemSettingsCache` y `ArcaRegistryCache`). Los permisos **no** se cachean en Redis.

| Ticket | Adaptador dueño | Clave `RedisCacheKey` | TTL | Predicado `keep` | Invalidación post-commit | Si Redis cae (`RedisCache.IsUnavailable`) |
|---|---|---|---|---|---|---|
| `EC-1` | `SystemSettingsCache` (existente) | `settings:presentation:v4` / `settings:branding:v2` | 60 s | `true` | `SystemSettingsService.UpdateAsync` y `BrandImageService.{Upload,Delete}Async` | Lee PostgreSQL (`SystemSettingsReader`) |
| `EC-3` | `FormSettingsCache` (**nuevo** en `Infrastructure/Modules/BusinessForms/Caching/`) | `forms:settings:v1` | 60 s | `true` | `FormSettingsService.UpdateAsync` | Lee PostgreSQL (`FormSettingsReader`) |
| `EC-8` | `HelpdeskSettingsCache` (**nuevo** en `Infrastructure/Modules/Helpdesk/Caching/`) | `helpdesk:settings:v1` | 60 s | `true` | `HelpdeskSettingsService.UpdateAsync` | Lee PostgreSQL (`HelpdeskSettingsReader`) |
| `EC-8` | `HelpdeskJiraMetadataCache` (**nuevo** en `Infrastructure/Modules/Helpdesk/Jira/`) | `helpdesk:jira:createmeta:v1:{projectKey}:{issueTypeId}` | 30 min | `result is HelpdeskClassificationOptionsResult.Listed` | Expiración por TTL (y descarte si `ClassificationRejected`) | Consulta Jira directo |
| `EC-9` | `WhatsAppSettingsCache` (**nuevo** en `Infrastructure/Modules/WhatsApp/Caching/`) | `whatsapp:settings:v1` | 60 s | `true` | `WhatsAppSettingsService.UpdateAsync` | Lee PostgreSQL (`WhatsAppSettingsReader`) |
| `EC-9` | `WhatsAppAssistantAgentCache` (**nuevo** en `Infrastructure/Modules/WhatsApp/Caching/`) | `whatsapp:assistant-agent:main:v1` | 60 s | `true` | `WhatsAppAssistantAgentService.UpdateAsync` | Lee PostgreSQL (`WhatsAppAssistantAgentReader`) |
| `EC-10` | `WhatsAppUsageCache` (**nuevo** en `Infrastructure/Modules/WhatsApp/Usage/`) | `whatsapp:usage:v1:{wabaSha256}:{phoneSha256}:{yyyy-MM}` | 10 min (mes actual) / 6 h (mes cerrado) | `result.IsSuccess` | Expiración por TTL (datos externos de Meta) | Consulta Meta bajo `SemaphoreSlim(2, 2)` |
| `EC-10` | `AiConnectionCache` (**nuevo** en `Infrastructure/Modules/ArtificialIntelligence/Caching/`) | `ai:connection:meta:v1` (sólo metadatos no secretos + huella de clave, sin API key en claro) | 120 s | `true` | `AiConnectionService.UpdateAsync` | Lee PostgreSQL (`AiConnectionReader`) |
| `EC-10` | `AiBusinessInformationCache` (**nuevo** en `Infrastructure/Modules/ArtificialIntelligence/Caching/`) | `ai:business-info:v1` | 120 s | `true` | `AiBusinessInformationService.UpdateAsync` | Lee PostgreSQL (`AiBusinessInformationReader`) |
| `EC-10` | `ArcaAccessTicketCache` (**nuevo** en `Infrastructure/Modules/Arca/Connection/`) | `arca:wsaa:ticket:v1:{certificateId:N}:{serviceCode}` (ciphertext ya protegido con `ArcaCredentialService`) | `Min(ExpiresAtUtc - now - 2 min, 30 min)` | `ticket is not null && ticket.IsValid` | Desconexión o reemplazo de certificado en `ArcaConnectionService` | Lee `IArcaConnectionReader.FindTicketAsync` (`AsNoTracking`) |
| `EC-10` | `ArcaCatalogFeedCache` (**nuevo** en `Infrastructure/Modules/Arca/Invoicing/`) | `arca:wsfe:feed:v1:{connectionId:N}:{feedKey}` y `arca:wsfe:pos:v1:{connectionId:N}` | 2 h (feeds) / 3 min (puntos de venta) | `reply.Status == Ready` | Desconexión / cambio de ambiente en `ArcaConnectionService` | Consulta SOAP WSFEv1 directo |

---

## 3. Orden determinista de Advisory Locks en Formularios (`EC-3` y `EC-6`)

En `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/FormAdvisoryLockKeys.cs`:

- `FormAdvisoryLockKeys.Definitions` = `"forms:definitions"` — **sólo** se adquiere cuando:
  1. Se crea una definición nueva (`FormDraftService.SaveAsync` con `ExpectedRevision == null`);
  2. Un guardado de borrador cambia el nombre visible en cualquier idioma o cambia `Prefix`;
  3. Corre el job de retención de tombstones (`FormDraftRetentionService`).
- `FormAdvisoryLockKeys.Definition(Guid definitionId)` = `$"forms:definition:{definitionId:N}"` — se adquiere en toda escritura sobre un formulario existente:
  - `BusinessFormRecordRecorder` (asignación de `NextRecordNumber`, captura y corrección);
  - `FormRecordVoidService` (anulación);
  - `FormApprovalService` (decisiones de aprobación);
  - `FormDraftService` (edición de preguntas, secciones, lectura de documentos, `OfferWhen`, `AppOnly`);
  - `FormRuleService`, `FormPdfDesignService`, `FormSuggestionService`;
  - `FormPublicationAcceptanceService` y `FormPublicationDispatchService`;
  - `FormLifecycleService` (baja, reactivación y eliminación lógica).
- **Orden lexicográfico/explícito cuando coinciden locks en una transacción** (validado por `AdvisoryLockExtensions.AcquireAdvisoryLocksAsync`, que ordena `StringComparer.Ordinal` cuando se pasan juntos, y por `FormsTransactionContribution` cuando van en pasos):
  1. `forms:request:{actor}:{requestId}` (idempotencia de pedido del actor, tomado primero si aplica)
  2. `forms:definitions` (sólo si crea o renombra/cambia prefijo)
  3. `forms:definition:{definitionId}`
  4. `forms:catalog-key:{key}` → `forms:catalog:{catalogId}`
  5. `forms:capture:{sourceReceiptId}`
  6. `forms:folders` (siempre al final, regla `CP1-A` vigente).

---

## 4. Esquema de `BusinessFormCatalogReferences` (`EC-6`)

Tabla técnica sin borrado lógico ni auditoría de usuario (es un índice relacional derivado de hechos ya auditados en sus agregados dueños):

```csharp
namespace ArquitecturaBase.Domain.Modules.BusinessForms;

public enum BusinessFormCatalogReferenceKind
{
    FormDraft = 1,          // TargetId = DefinitionId (activo o eliminado)
    FormVersion = 2,        // TargetId = VersionId, SubTargetId = DefinitionId
    RuleSet = 3,            // TargetId = RuleSetId, SubTargetId = DefinitionId
    SuggestionSet = 4,      // TargetId = SuggestionSetId, SubTargetId = DefinitionId
    CatalogField = 5,       // TargetId = OwnerCatalogId, SubTargetId = FieldId
    CatalogItemValue = 6,   // TargetId = OwnerCatalogId (al menos un ítem guarda una opción en FieldValuesJson)
    PersonAttribute = 7,    // TargetId = AttributeId
    PersonData = 8,         // TargetId = AttributeId (al menos una cuenta guarda valor de ese atributo/catálogo)
    FormRecord = 9,         // TargetId = DefinitionId (al menos una respuesta capturó opción/referencia/origen del catálogo)
}
```

- **Columnas en `BusinessFormCatalogReferences`:**
  - `Id` (`uuid`, PK, Guid v7)
  - `CatalogId` (`uuid`, FK `BusinessFormCatalogs(Id)` `OnDelete(Restrict)`)
  - `TargetKind` (`smallint` o `varchar(24)`)
  - `TargetId` (`uuid`, no nulo)
  - `SubTargetId` (`uuid`, nullable — p. ej. `DefinitionId` en versiones/reglas/sugerencias, o `FieldId` del catálogo usado)
  - `CatalogFieldId` (`uuid`, nullable — poblado cuando una pregunta, filtro, `groupBy`, cruce de lectura o condición usa un campo específico del catálogo, sirviendo también a `ListFieldUsageAsync`!)
  - `CountsAsActiveUsage` (`boolean`, no nulo — `true` únicamente para preguntas de un `FormDraft` no eliminado o de la `ActiveVersionId` de un formulario no eliminado, exactamente la definición de la columna «Lo usan» de `FindUsageCounts`!).
- **Índices:**
  - `IX_BusinessFormCatalogReferences_CatalogId_CountsAsActiveUsage` sobre `(CatalogId, CountsAsActiveUsage)`
  - `IX_BusinessFormCatalogReferences_CatalogId_CatalogFieldId` parcial `WHERE "CatalogFieldId" IS NOT NULL` (resuelve `ListFieldUsageAsync` en O(1))
  - `IX_BusinessFormCatalogReferences_TargetKind_TargetId` sobre `(TargetKind, TargetId)` (para reemplazar referencias en `DELETE + INSERT` al editar un borrador, catálogo o dato de persona)
  - `UX_BusinessFormCatalogReferences_Dedup` único sobre `(CatalogId, TargetKind, TargetId, SubTargetId, CatalogFieldId)` con `.AreNullsDistinct(false)` (permite `INSERT ... ON CONFLICT DO NOTHING` al capturar respuestas sin contención entre capturas concurrentes!).
- **Cómo resuelve las tres consultas críticas en O(1):**
  1. **Columna «Lo usan» (`FindUsageCounts` / `CountUsageAsync`):** `SELECT "CatalogId", COUNT(DISTINCT COALESCE("SubTargetId", "TargetId")) FROM "BusinessFormCatalogReferences" WHERE "CatalogId" = ANY(@ids) AND "CountsAsActiveUsage" GROUP BY "CatalogId"`. Sólo lee las entradas de los 20 catálogos de la página!
  2. **«¿Se puede borrar y motivo?» (`ListUsesAsync` + `FormCatalogDeletionPolicy`):** consulta `BusinessFormCatalogReferences WHERE "CatalogId" = ANY(@ids)` y recién para los `TargetId` encontrados busca nombre/conteo puntual por PK en `FormDefinitions` / `BusinessFormRecords` / `BusinessFormCatalogs` / `BusinessFormPersonAttributes`.
  3. **Usos de un campo (`ListFieldUsageAsync`):** consulta `IX_BusinessFormCatalogReferences_CatalogId_CatalogFieldId` filtrando `CountsAsActiveUsage`.

---

## 5. Arnés transversal de pruebas (`EC-1` en adelante)

1. **`tests/ArquitecturaBase.ArchitectureTests/SynchronousPersistenceCallTests.cs` (nuevo en `EC-1`):**
   - Inspecciona con `CallSites.Calls` todos los ensamblados productivos (`Application`, `Infrastructure`, `Api`):
     - Prohíbe `RelationalDatabaseFacadeExtensions.ExecuteSql`, `ExecuteSqlRaw`, `DbContext.SaveChanges`, `IDbCommand.ExecuteNonQuery/ExecuteReader/ExecuteScalar` y métodos síncronos `System.Linq.Queryable.*` (`Count`, `LongCount`, `Any`, `All`, `First`, `FirstOrDefault`, `Single`, `SingleOrDefault`, `ToList`, `ToArray`).
     - *(Nota técnica verificada: dentro de un árbol de expresión `IQueryable.Where(x => db.Other.Any(...))`, el compilador C# emite `Expression.Call` con `MethodInfo` en `ldtoken`, NO una instrucción `call`/`callvirt` directa en IL; por lo tanto, `CallSites.Calls` distingue limpiamente las llamadas síncronas reales como `DurableMessageStore.cs:17` de las subconsultas traducidas por EF Core, verificado con clases de control positivo y negativo en `SynchronousPersistenceCallControls.cs`)*.
2. **`tests/ArquitecturaBase.Api.IntegrationTests/Support/SqlCommandCounterInterceptor.cs` (nuevo en `EC-1`):**
   - `DbCommandInterceptor` registrable en `ApiFactory` que acumula por `AsyncLocal<SqlCaptureSession>` (o por ventana de medición en el test) la lista de comandos SQL ejecutados (`CommandText`, parámetros y duración), con helpers `AssertMaxCommands(int max)`, `AssertDoesNotTouchTable(string tableName)` y `AssertNoSavepoints()`.
3. **`tests/ArquitecturaBase.Api.IntegrationTests/Support/ExplainPlanAssert.cs` (nuevo en `EC-1`):**
   - Ejecuta `SET LOCAL enable_seqscan = on;` (o inspecciona `EXPLAIN (FORMAT JSON) <sql>` sobre tablas sembradas con suficientes filas) y falla si aparece `"Node Type": "Seq Scan"` sobre la tabla auditada.

---

## 6. Diseño archivo por archivo por Ticket

### EC-1 · Núcleo async, colas durables, `/api/me`, cuotas, orden de límites, `304` de marca y caché de sesión

#### Backend (`ArquitecturaBase`)
- `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AdvisoryLockExtensions.cs` (**cambia**): se elimina `AcquireAdvisoryLocks` síncrono (líneas 9–18); queda únicamente `AcquireAdvisoryLocksAsync` y `TransactionLockStatement`.
- `src/ArquitecturaBase.Application/Interfaces/Integrations/Emails/IEmailQueue.cs` (**cambia**): `ValueTask<bool> TryEnqueueAsync(EmailMessage message, CancellationToken cancellationToken)` (reemplaza `bool TryEnqueue`).
- `src/ArquitecturaBase.Application/Modules/WhatsApp/Interfaces/Integrations/IWhatsAppSendQueue.cs` (**cambia**): `ValueTask<bool> TryEnqueueAsync(WhatsAppAccessMessage message, CancellationToken cancellationToken)`.
- `src/ArquitecturaBase.Infrastructure/Delivery/DurableMessageStore.cs` (**cambia**): `TryEnqueueAsync` usa `await dbContext.AcquireAdvisoryLocksAsync(...)` y `await dbContext.Set<QueuedDelivery>().CountAsync(..., cancellationToken)`.
- `src/ArquitecturaBase.Infrastructure/Emails/EmailQueue.cs` y `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Access/WhatsAppSendQueue.cs` (**cambian**): adaptan `TryEnqueueAsync` (incluyendo el modo en memoria para tests unitarios).
- Llamadores en `Application` (`DestinationCodeIssuer.cs`, `EmailInvitationChannel.cs`, `ArcaCertificateNoticeService.cs`, `ArcaRobotAlertService.cs`, `WhatsAppCodeIssuer.cs`, `WhatsAppInvitationChannel.cs`, `WhatsAppInboundAccessService.cs`) (**cambian**): `await ...TryEnqueueAsync(..., cancellationToken)`.
- `src/ArquitecturaBase.Application/Services/Delivery/DeliveryQueueService.cs` (**cambia**): `ClaimNextAsync` ya **no** llama `DeleteExpiredAsync` ni toma `AdvisoryLockKeys.DeliveryRetention` (responsabilidad exclusiva de `QueuedDeliveriesRetentionJob`).
- `src/ArquitecturaBase.Infrastructure/Delivery/DeliveryRepository.cs` (**cambia**): `DeleteExpiredAsync` ejecuta `ExecuteDeleteAsync(cancellationToken)` acotado o por subconsulta de `Id` con `.Take(500)` sin cargar `ProtectedPayload` a memoria (`QueuedDelivery` no es `IAuditable` ni `ISoftDeletable`).
- `src/ArquitecturaBase.Infrastructure/Persistence/Configurations/UserInvitationConfiguration.cs` y `LoginAuditConfiguration.cs` (**cambian**) + migración `AddCoreQuotaAndLoginAuditIndexes` (**nueva**):
  - `UserInvitations`: índices `(Channel, SentAtUtc)`, `(SentBy, Channel, SentAtUtc)` y `(SentAtUtc)`.
  - `LoginAudits`: índice parcial `(UserId, OccurredAtUtc)` con `.HasFilter("\"Succeeded\"")`.
- `src/ArquitecturaBase.Application/Interfaces/Persistence/IUserReader.cs` y `src/ArquitecturaBase.Infrastructure/Persistence/Readers/UserReader.cs` (**cambian**):
  - Nuevo `FindProfileProjectionAsync(Guid userId, CancellationToken ct)` que trae en **1 consulta SQL** datos de usuario, nombres de roles, `HasGoogleLogin` y `LastSuccessfulLoginAtUtc`.
  - Diccionario scoped `_byId` en `UserReader` para `FindByIdAsync` cuando `dbContext.Database.CurrentTransaction is null` (evitando las 2–3 lecturas idénticas a `AspNetUsers` por request en servicios que validan actor activo, sin afectar lecturas dentro de transacciones bajo lock).
- `src/ArquitecturaBase.Application/Services/Users/ProfileQueryService.cs` (**cambia**): usa `FindProfileProjectionAsync` + `IPermissionService.GetPermissionsAsync`.
- `src/ArquitecturaBase.Api/Program.cs` (**cambia**): `app.UseGlobalRequestLimits()` se ubica antes de `app.UseRequestLocalization()`.
- `src/ArquitecturaBase.Application/Interfaces/Services/IBrandImageService.cs`, `BrandImageService.cs` y `src/ArquitecturaBase.Api/Controllers/SettingsController.cs` (**cambian**):
  - `BrandImageService` agrega `FindMetadataAsync(BrandImageKind kind, CancellationToken ct)` leyendo desde `ISystemSettingsReader` (Redis `SystemSettingsCache.BrandingKey`, sumando `FileKey` y `ContentType` al registro interno cacheado).
  - `SettingsController.OpenBrandImageAsync` consulta primero `FindMetadataAsync`: si no hay imagen devuelve `404`; calcula el ETag `$"\"{metadata.Version}\""`, configura `CacheControl`, y si `Request.Headers.IfNoneMatch` contiene ese ETag responde **`StatusCode(StatusCodes.Status304NotModified)`** sin llamar a `IPrivateFileStore.OpenReadAsync` ni a `SystemSettingsRepository`!
- `tests/ArquitecturaBase.ArchitectureTests/SynchronousPersistenceCallTests.cs` y `SynchronousPersistenceCallControls.cs` (**nuevos**).
- `tests/ArquitecturaBase.Api.IntegrationTests/Support/SqlCommandCounterInterceptor.cs` y `ExplainPlanAssert.cs` (**nuevos**).

#### Frontend (`ArquitecturaBaseFront`)
- `src/auth/useCurrentUser.ts` (**cambia**): `currentUserQueryKey(sub)` incluye `auth.user?.profile.sub ?? "anonymous"`.
- `src/auth/AuthProvider.tsx` (**cambia**): `onSessionExpired` limpia `queryClient.clear()` además de `session?.removeUser()`.
- `src/features/profile/api/whatsappChat.ts` (**cambia**): `whatsAppChatQueryKey(userId)` incluye `userId`.
- `src/features/profile/pages/ProfilePage.tsx`, `LoginMethodsCard.tsx` y `WhatsAppChatCard.tsx` (**cambian**): `ProfilePage` refresca `current-user` al montar (`refetchOnMount: "always"`) antes de inicializar el borrador editable para evitar `409` por revisión vieja, mientras monta las tarjetas laterales en paralelo con sus esqueletos propios.

---

### EC-2 · Usuarios y Roles a escala (`5.000+` cuentas, sin conteos muertos y `0 SAVEPOINT` en roles)

#### Backend (`ArquitecturaBase`)
- `src/ArquitecturaBase.Infrastructure/Persistence/Configurations/ApplicationUserConfiguration.cs` (**cambia**) + migración `AddApplicationUserListingIndexes` (**nueva**):
  - `IX_AspNetUsers_NotDeleted_CreatedAtUtc_Id` sobre `(CreatedAtUtc, Id)` con `.IsDescending(true, false).HasFilter("NOT \"IsDeleted\"")`.
  - `IX_AspNetUsers_NotDeleted_IsActive_CreatedAtUtc_Id` sobre `(IsActive, CreatedAtUtc, Id)` con `.IsDescending(false, true, false).HasFilter("NOT \"IsDeleted\"")`.
- `src/ArquitecturaBase.Infrastructure/Persistence/Readers/UserReader.cs` (**cambia**): `CountByFilterOptionAsync` (o reemplazo por opciones de filtro) deja de escanear `AspNetUsers` con 50 subconsultas `COUNT(*)` y 2 `CountAsync` de fechas, ejecutando 1 sola lectura liviana de nombres de roles ordenados en `AspNetRoles`.
- `src/ArquitecturaBase.Application/Interfaces/Persistence/IRoleReader.cs` y `src/ArquitecturaBase.Infrastructure/Persistence/Readers/RoleReader.cs` (**cambian**):
  - Nuevos métodos livianos sin `UserCount`: `ListPermissionsByRoleNamesAsync(IReadOnlyCollection<string> roleNames, CancellationToken ct)` y `ListRoleSummariesAsync(CancellationToken ct)` (`Id, Name, Description, IsSystem` sin contar 5.000 usuarios ni cargar 1.250 claims cuando sólo se eligen roles en `UserEditDialog`).
- `src/ArquitecturaBase.Application/Services/Roles/PermissionDelegationGuard.cs` (**cambia**): usa `ListPermissionsByRoleNamesAsync` (filtrando `NormalizedName = ANY(@names)` en SQL, 1 consulta sin `UserCount`, y memoizando `"User"` dentro de la operación para no consultarlo dos veces en `PUT /api/users/{id}`).
- `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/RoleRepository.cs` (**cambia**):
  - `UpdateAsync` lee los claims actuales **una sola vez** desde `dbContext.RoleClaims.Where(c => c.RoleId == role.Id)`.
  - `SetRolePermissionsAsync` elimina y agrega filas directamente en `dbContext.RoleClaims` (`RemoveRange` / `AddRange`), actualizando `ConcurrencyStamp` del rol sin invocar `roleManager.RemoveClaimAsync`/`AddClaimAsync` en bucle (`0 SAVEPOINT`; persiste en el único `SaveChangesAsync` de `UnitOfWork`).
- `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/UserRepository.cs` (**cambia**): `SetDisplayNameAsync` retorna sin llamar `userManager.UpdateAsync` cuando `string.Equals(user.DisplayName, normalized, StringComparison.Ordinal)`.

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/users/api/users.ts` y `src/features/users/components/UsersFilterBar.tsx` (**cambian**): clave `["role-filter-options"]` separada de `usersQueryKeyRoot` (no se invalida al editar usuarios; se invalida en mutaciones de `roles`), contrato actualizado sin conteos muertos.
- `src/features/users/components/RolesField.tsx` (**cambia**): consume resumen liviano de roles (`name`, `description`).
- `src/app/UserDataSectionShell.tsx` y `src/features/users/components/UserEditDialog.tsx` (**cambian**): eliminan la doble lectura `GET /api/users/{id}` al abrir desde `/datos-de-personas` y lanzan en paralelo las lecturas de roles y atributos de persona (`staleTime: 30_000, gcTime: 60_000` en `usePersonAttributes`).

---

### EC-3 · Formularios: candado por definición (`forms:definition:{id}`), índices base, `NULLS LAST` y menú/contadores

#### Backend (`ArquitecturaBase`)
- `docs/decisions/0043-indice-de-referencias-de-catalogos-y-locks-por-definicion.md` (**nuevo**) y `docs/decisions/README.md` (**cambia**).
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/FormAdvisoryLockKeys.cs` (**cambia**): agrega `public static string Definition(Guid definitionId) => $"forms:definition:{definitionId:N}";`.
- `IFormDefinitionRepository.cs` y `FormDefinitionRepository.cs` (**cambian**): agregan `LockDefinitionAsync(Guid definitionId, CancellationToken ct)` (conservando `LockDefinitionsAsync` exclusivamente para unicidad de nombres y prefijos).
- Servicios que migran de `LockDefinitionsAsync` a `LockDefinitionAsync(id)` (**cambian**): `BusinessFormRecordRecorder.cs`, `FormRecordVoidService.cs`, `FormApprovalService.cs`, `FormRuleService.cs`, `FormPdfDesignService.cs`, `FormSuggestionService.cs`, `FormPublicationAcceptanceService.cs`, `FormPublicationDispatchService.cs`, `FormLifecycleService.cs`, y `FormDraftService.cs` (que toma `LockDefinitionsAsync` + `LockDefinitionAsync(id)` **sólo** cuando crea o cambia `Name`/`Prefix`, y únicamente `LockDefinitionAsync(id)` en ediciones de esquema). Además, `FormRuleService` y `FormPublicationAcceptanceService` validan opciones inmutables/lecturas pesadas antes de abrir el lock o con consultas puntuales.
- `tests/ArquitecturaBase.ArchitectureTests/Modules/BusinessForms/FormsTransactionContribution.cs` y `AdvisoryLockKeysTests.cs` (**cambian**): registran el prefijo `forms:definition:` y su orden.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Caching/FormSettingsCache.cs` (**nuevo**), `FormSettingsReader.cs` y `FormSettingsService.cs` (**cambian**): caché Redis `forms:settings:v1` (TTL 60 s, invalidación post-commit, fallback a PostgreSQL en `RedisCache.IsUnavailable`).
- `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/QueryableExtensions.cs` (**cambia**): evita duplicar subconsultas en órdenes anulables proyectando la clave en un paso intermedio `.Select(x => new { Row = x, Key = ... })` antes de ordenar por `Key == null`, `Key` y `Id`.
- Configuraciones EF (**cambian**) + migración `AddBusinessFormsCoreScalabilityIndexes` (**nueva**):
  - `BusinessFormDraftChangeConfiguration.cs`: índice `(DefinitionId, ConfirmedRevision, Id)` descendente en `ConfirmedRevision` e `Id`.
  - `BusinessFormRecordConfiguration.cs`: `.IncludeProperties(value => value.State)` en `IX_BusinessFormRecords_Current_DefinitionId_Number`.
  - `BusinessFormActionRunConfiguration.cs`: índice parcial `IX_BusinessFormActionRuns_Open_NextCheckAtUtc` sobre `(State, NextCheckAtUtc, AcceptedAtUtc)` con `.HasFilter("\"State\" IN ('Waiting', 'Running')")`.
- `FormActionRunReader.cs`, `FormDocumentReadingReader.cs`, `FormRuleReader.cs`, `FormResponseReader.cs`, `FormOverviewReader.cs`, `FormLifecycleReader.cs`, `FormDefinitionReadPolicy.cs`, `FormMissingRequestReader.cs` y `FormFolderReader.cs` (**cambian**): aplican predicados de índice líder, `MIN` en SQL para runs pendientes y unificación de subconsultas.

#### Frontend (`ArquitecturaBaseFront`)
- `src/app/FormOverviewShell.tsx`, `src/features/business-forms/hooks/useApprovalQueries.ts` y `useReceivedDocuments.ts` (**cambian**): conservan los contadores montados con `staleTime: 30_000, gcTime: 60_000` (limpiados al cambiar `owner`) para no re-ejecutar SQL en cada apertura/cierre del panel lateral.

---

### EC-4 · Formularios: Tablero y Facetas sin `Seq Scan` global, índices por valor, detalle liviano y `FolderFormsDialog` paginado

#### Backend (`ArquitecturaBase`)
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormResponseQuery.cs`, `FormDashboardReader.cs` y `FormResponseReader.Facets.cs` (**cambian**):
  - `ReferenceLabelSql` exige parámetro `definitionId` (`WHERE reference."DefinitionId" = @definitionId AND record."DefinitionId" = @definitionId`), activando los índices compuestos líderes en `ListCatalogLabelsAsync` y `CatalogOptions`.
  - `FormResponseQuery.Filter` / `Matching` y `FormReceivedDocumentReader.Matches` agregan `value.DefinitionId == definitionId`.
  - `FormResponseReader.ListFacetsAsync` elimina `matching.Count(...)` correlacionado por opción y compara `ChoiceId` como `Guid` nativo sin `.ToString()`.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/BusinessFormRecordConfiguration.cs` (**cambia**) + migración `AddBusinessFormRecordValueTypedIndexes` (**nueva**):
  - Cuatro índices parciales en `BusinessFormRecordValues`:
    - `IX_BusinessFormRecordValues_Choice` sobre `(DefinitionId, FieldId, ChoiceId)` `WHERE "ChoiceId" IS NOT NULL`
    - `IX_BusinessFormRecordValues_Decimal` sobre `(DefinitionId, FieldId, DecimalValue)` `WHERE "DecimalValue" IS NOT NULL`
    - `IX_BusinessFormRecordValues_Date` sobre `(DefinitionId, FieldId, DateValue)` `WHERE "DateValue" IS NOT NULL`
    - `IX_BusinessFormRecordValues_Boolean` sobre `(DefinitionId, FieldId, BooleanValue)` `WHERE "BooleanValue" IS NOT NULL`.
- `FormDefinitionReader.cs` / `FormDefinitionsController.cs` (**cambian**): incluyen `DeactivatedPendingCount` liviano cuando corresponde y agregan lectura liviana de opciones de formulario para carpetas (`GET /api/forms/folders/form-choices?search=&page=&pageSize=50` + nombres de seleccionados) sin `FormLifecycleReader` ni `channelState`.
- `FormResponseService.cs` y `FormResponseEntryPolicy.cs` (**cambian**): `GET /api/forms/records/{id}` evalúa `canCorrect` con metadatos de versión activa y permisos sin cargar opciones ni `GroupValuesAsync` de 10.000 ítems (cargando el descriptor completo de edición sólo al iniciar la corrección, o buscando por PK únicamente el `itemId` elegido).

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/business-forms/components/ResponseFacetControl.tsx` (**cambia**): agrega estado `open` conectado a `onOpenChange` de `<Picker>`, habilitando `useResponseFacet` recién cuando `open === true` (o si hay `selected !== null && !selectedLabel`).
- `src/features/business-forms/hooks/useFormQueries.ts` y `src/features/business-forms/pages/FormsPage.tsx` (**cambian**): eliminan el request muerto a `/definitions/facets` y el request a `/overview`.
- `src/features/business-forms/components/FolderFormsDialog.tsx` y `hooks/useFormFolders.ts` (**cambian**): eliminan el `useEffect` de descarga total en bucle; conectan `search` debounced (`usePickerPages`), `onLoadMore` y `selectedOptions` de `Picker` para abrir en 1 solo request inicial.

---

### EC-5 · Formularios: exportación Excel en streaming (`OpenXmlWriter`) y subidas multipart sin buffers LOH previos

#### Backend (`ArquitecturaBase`)
- `Directory.Packages.props` y `src/ArquitecturaBase.Infrastructure/ArquitecturaBase.Infrastructure.csproj` (**cambian** si se fija referencia directa a `DocumentFormat.OpenXml`, ya presente debajo de `ClosedXML`).
- `src/ArquitecturaBase.Application/Modules/BusinessForms/Interfaces/Integrations/IFormWorkbookWriter.cs` y `Models/FormExportModels.cs` (**cambian**): agregan contrato de escritura por flujo `Task<Stream> WriteStreamAsync(FormWorkbookStreamDescriptor workbook, CancellationToken ct)` donde las filas se entregan mediante `IAsyncEnumerable<IReadOnlyList<FormWorkbookCell>>`.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Export/ClosedXmlFormWorkbookWriter.cs` (**cambia** o delega en `OpenXmlStreamingFormWorkbookWriter.cs` **nuevo**):
  - Escribe `Stylesheet` compacto (texto con ` preserve`, entero, decimal, fecha `dd/MM/yyyy` o `MM/dd/yyyy`, fecha-hora, encabezado en negrita y borde superior para inicio de grupo en bloques repetidos) y emite `<sheetData>` fila por fila con `OpenXmlWriter` directo sobre un `FileStream` temporal (`FileOptions.DeleteOnClose | FileOptions.Asynchronous`), con uso de memoria `O(1 lote)` sin árbol `XLWorkbook` ni `MemoryStream.ToArray()`.
- `src/ArquitecturaBase.Application/Modules/BusinessForms/Interfaces/Persistence/IFormResponseReader.cs` y `Infrastructure/.../FormResponseReader.cs` (**cambian**): nuevo `ListExportBatchAsync(Guid definitionId, IReadOnlyList<Guid> receiptIds, CancellationToken ct)` que lee en **2 consultas** (`BusinessFormRecords` + `BusinessFormRecordReferences`, lotes de 500 registros, `0` consultas a `BusinessFormVersions` ni a `BusinessFormRecordFiles`).
- `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormExportService.cs` y `Api/.../FormRecordsController.cs` (**cambian**): devuelven `FileStreamResult` en streaming y validan `StillAllowedAsync` al abrir y antes de entregar el stream (no 102 veces).
- `src/ArquitecturaBase.Api/Modules/BusinessForms/Contracts/FormEntryRequestMapping.cs`, `Controllers/FormEntriesController.cs`, `Application/.../FormEntryModels.cs`, `FormEntryService.cs`, `BusinessFormRecordRecorder.cs` y `BusinessFormFileRecorder.cs` (**cambian**):
  - `FormEntryUploadedFile` pasa de `byte[] Content` a `Func<Stream> OpenReadStream` + `long Length` + `[FormEntryUploadSlot]` de concurrencia acotada.
  - Se validan permisos, vigencia, replay `RequestId` y respuestas escalares/catálogos **antes** de leer ningún stream ni subir a `IPrivateFileStore`; la lectura/inspección/subida usa buffers alquilados (`ArrayPool<byte>`) o stream acotado sin duplicar 100 MiB en LOH.

---

### EC-6 · Catálogos parte 1: tabla indexada `BusinessFormCatalogReferences`, backfill y retiro de escaneos JSONB de 10 tablas

#### Backend (`ArquitecturaBase`)
- `src/ArquitecturaBase.Domain/Modules/BusinessForms/BusinessFormCatalogReference.cs` (**nuevo**): entidad `Entity` + `BusinessFormCatalogReferenceKind` (`FormDraft`, `FormVersion`, `RuleSet`, `SuggestionSet`, `CatalogField`, `CatalogItemValue`, `PersonAttribute`, `PersonData`, `FormRecord`).
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/BusinessFormCatalogReferenceConfiguration.cs` (**nuevo**) + migración `AddBusinessFormCatalogReferences` (**nueva**): tabla e índices detallados en la Sección 4.
- `src/ArquitecturaBase.Application/Modules/BusinessForms/Interfaces/Persistence/IFormCatalogReferenceRepository.cs` (**nuevo**) y `Infrastructure/.../Repositories/FormCatalogReferenceRepository.cs` (**nuevo**):
  - `ReplaceForTargetAsync(BusinessFormCatalogReferenceKind kind, Guid targetId, IReadOnlyCollection<BusinessFormCatalogReference> references, CancellationToken ct)` (`DELETE` + `INSERT` del target dentro de la `UnitOfWork` activa).
  - `SetActiveUsageForDefinitionAsync(Guid definitionId, Guid? activeVersionId, bool isDeleted, CancellationToken ct)` (actualiza `CountsAsActiveUsage` al publicar, eliminar o restaurar).
  - `RecordFormCaptureCatalogsAsync(Guid definitionId, IReadOnlyCollection<Guid> catalogIds, CancellationToken ct)` (`INSERT ... ON CONFLICT DO NOTHING` sin bloqueo cruzado entre capturas).
- `src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormCatalogReferenceExtractor.cs` y `FormCatalogReferenceRecorder.cs` (**nuevos**): extraen de forma pura todos los `CatalogId` y `CatalogFieldId` referenciados por un `FormQuestionSchema` (incluyendo `source.catalog`, `match`, `groupBy`, `default`, `presentation`, `showWhen`, `DocumentReadingJson` y `ProposalEvidenceJson`), `FormVersionSchema`, `FormRule[]` + `QuestionSchemaJson`, `FormSuggestion[]`, `BusinessFormCatalogField[]`, `FieldValuesJson` de ítems, atributos/datos de personas y respuestas capturadas (cubriendo 1 a 1 todos los casos de **BC1-A**).
- Integración en las escrituras existentes (**cambian**): `FormDraftService.cs`, `BusinessFormPublicationService.cs` / `FormPublicationAcceptanceService.cs`, `FormLifecycleService.cs`, `FormRuleService.cs`, `FormSuggestionService.cs`, `FormCatalogService.cs`, `FormCatalogImportRecorder.cs`, `FormPersonDataService.cs` (`Values.cs`) y `BusinessFormRecordRecorder.cs`.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Seed/FormCatalogReferenceBackfillSeeder.cs` (**nuevo**, registrado como `IDatabaseSeedParticipant`): si la tabla aún no fue poblada para los agregados existentes, ejecuta el backfill idempotente una sola vez al arrancar.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormCatalogReader.cs`, `FormCatalogReader.Uses.cs`, `FormCatalogReader.Fields.cs` y `FormCatalogReader.ItemUses.cs` (**cambian**):
  - `FindUsageCounts` y `CountUsageAsync` pasan a consultar `IX_BusinessFormCatalogReferences_CatalogId_CountsAsActiveUsage` filtrando por los `CatalogId` pedidos.
  - `ListUsesAsync` pasa a consultar `BusinessFormCatalogReferences WHERE "CatalogId" = ANY(@ids)` y resuelve nombres/conteos puntuales sólo para los targets hallados (eliminando el escaneo recursivo `jsonb_path_query` de 10 tablas).
  - `ListFieldUsageAsync` consulta `IX_BusinessFormCatalogReferences_CatalogId_CatalogFieldId`.
  - `ListItemUsesAsync` (`ItemUses.cs`) filtra `other."CatalogId" IN (<catálogos con Reference CatalogField hacia catalogId>)` antes de evaluar `jsonb_path_exists`.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Repositories/FormCatalogRepository.cs` y `FormCatalogService.cs` (**cambian**): `RemoveItemsByCatalogAsync(Guid catalogId, ct)` borra opciones por conjunto sin cargar 10.000 entidades seguidas al `ChangeTracker`, y `DeleteCoreAsync` sólo toma locks de catálogo y carpetas.
- `FormDefinitionReadPolicy.cs` / `FormModels.cs` (**cambian**): `GET /api/forms/definitions/{id}` incluye mapa liviano `catalogNames: Record<Guid, LocalizedText>` de los catálogos referenciados en el borrador.

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/business-forms/components/CatalogQuestionName.tsx` y `QuestionEditor.tsx` (**cambian**): leen el nombre del catálogo desde `catalogNames` del detalle del formulario sin disparar `useCatalogDetail` (`GET /api/forms/catalogs/{id}`) en preguntas plegadas.

---

### EC-7 · Catálogos parte 2 y Datos de Personas: fin de `ListAllItemsAsync` en páginas/combos y editores perezosos

#### Backend (`ArquitecturaBase`)
- `IFormCatalogReader.cs` y `FormCatalogReader.cs` (**cambian**):
  - Nuevos métodos acotados:
    - `Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct)`
    - `Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken ct)`
    - `Task<IReadOnlyDictionary<string, int>> CountFieldValuesAsync(Guid catalogId, IReadOnlyCollection<string> fieldKeys, CancellationToken ct)` (conteo SQL `jsonb_exists("FieldValuesJson", key)` sin traer 10.000 filas a C#).
- `FormCatalogOptionsPolicy.cs` (`ManualOptionsAsync`) y `FormEntryCatalogPolicy.cs` (`ListGroupsAsync`, `GroupValuesAsync`, `DescribeAsync`) (**cambian**):
  - Extraen únicamente los `Guid` de catálogos fuente presentes en `FieldValuesJson` de los ítems de la página actual (2 a 50 filas) y llaman `ListItemsByIdsAsync(referencedSourceIds, ct)`, eliminando `SourcesAsync` → `ListAllItemsAsync` y eliminando la doble llamada a `catalogs.FindAsync`.
- `FormCatalogService.cs` y `FormCatalogFieldPresentation.cs` (**cambian**):
  - En `GET /api/forms/catalogs/{id}`, `valuesCount` sale de `CountFieldValuesAsync` en SQL y `PresentationCheck` se persiste/cachea al guardar o importar el catálogo (o se consulta bajo demanda en `POST .../presentation-checks` parseando `FieldValuesJson` una sola vez por ítem y sólo para campos incluidos en `Title`/`Description`).
- `FormConditionChoicePolicy.cs`, `FormRuleService.cs`, `FormSuggestionReader.cs`, `FormSuggestionService.cs` y `FormPdfDesignService.cs` (**cambian**):
  - `rules/options` y `suggestions/options` dejan de incrustar `10.000` opciones por catálogo (`conditionChoices` trae sólo opciones propias fijas o las opciones puntuales ya elegidas en las condiciones guardadas para mostrar sus etiquetas sin abrir el combo; la búsqueda de opciones de catálogo usa `/api/forms/catalogs/{catalogId}/items`).
  - `FormSuggestionReader.FindOptionsAsync` proyecta sólo `(DefinitionId, VersionId, NameJson, Culture)` o preguntas escalares sin llamar `ListAllItemsAsync`.
  - `rules` y `suggestions` incluyen `revisionCount` entero para no pedir `/revisions?page=1` con el historial cerrado.
  - `GET .../pdf-design` incluye las etiquetas de preguntas del formulario para que `FormPdfDesignPage` no llame `fetchRuleOptions`.
- `FormPersonDataService.cs`, `FormPersonDataService.Values.cs`, `FormPersonDataReader.RecipientStatistics.cs` y `FormCatalogFilterReader.cs` (**cambian**):
  - `SaveDataCoreAsync` valida ítems elegidos con `ExistsActiveItemAsync` (1 seek por PK).
  - `ListPeopleAsync` lee atributos una sola vez y calcula faltantes sólo para atributos con `usedBy` (o en lectura separada del paginado).
  - `ListSampleUsersAsync` consulta `AspNetUsers` directo sin subconsultas `ARRAY` de roles.
- `tests/ArquitecturaBase.ArchitectureTests/Modules/BusinessForms/CatalogFullLoadBoundaryTests.cs` (**nuevo**): verifica con `CallSites.Calls` que `IFormCatalogReader.ListAllItemsAsync` sólo sea invocado desde exportación, importación masiva y chequeo explícito de presentación completa.

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/business-forms/pages/CatalogEditorPage.tsx` (**cambia**): pide `useCatalogItems` (`page=1`) en paralelo con `useCatalogDetail`.
- `src/features/business-forms/components/CatalogExtraFieldInput.tsx` (`SourceOptionInput`), `CatalogFieldSourceInput.tsx` y `CatalogQuestionSettings.tsx` (**cambian**): guardan `const [open, setOpen] = useState(false)` conectado a `onOpenChange` de `<Picker>` y pasan `enabled: open` a `useCatalogDetail`, `useCatalogItems`, `useCatalogPage` y `useRecipientSamples`, renderizando en reposo `texts` / `selectedName`.
- `src/features/business-forms/components/FormRulesSection.tsx`, `FormConditionsEditor.tsx`, `FormSuggestionsSection.tsx` y `pages/FormPdfDesignPage.tsx` (**cambian**):
  - `FormSuggestionsSection` ata su `queryKey` a `activeVersionId` (no a `definitionRevision`, evitando refetch en cada guardado de borrador).
  - Historiales `revisions` con `enabled: historyOpen`.
  - `FormConditionsEditor` busca opciones de preguntas de catálogo de forma paginada en servidor al abrir el `Picker`.
  - `FormPdfDesignPage` deja de llamar `fetchRuleOptions`.

---

### EC-8 · Soporte y Documentos recibidos: Jira en segundo plano, caché Redis, índices y video en streaming HTTP 206

#### Backend (`ArquitecturaBase`)
- `docs/decisions/0044-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md` (**nuevo**) y `docs/decisions/README.md` (**cambia**).
- `Domain/Modules/Helpdesk/HelpdeskSync.cs` (**cambia**): agrega `long SyncRevision { get; private set; }` (incrementado únicamente cuando una sincronización cambia efectivamente el estado, comentarios o borrado de al menos un pedido) y `bool SyncInProgress` / `LastRequestedTicketId`.
- `Application/Modules/Helpdesk/Services/HelpdeskSyncService.cs`, `HelpdeskSyncRoundService.cs` (**nuevo**), `Infrastructure/Modules/Helpdesk/Messaging/HelpdeskSyncPendingHandler.cs` (**nuevo**), `HelpdeskSyncStartup.cs` (**nuevo**) y `Jobs/HelpdeskJiraSyncJob.cs` (**nuevo**):
  - `POST /api/helpdesk/refresh` pasa a `RequestRefreshAsync(Guid? requestId, CancellationToken ct)`: valida acceso si viene `requestId`, si venció la ventana de 1 min marca pendiente y publica `HelpdeskSyncPending(requestId)` en el outbox hacia la cola secuencial `helpdesk-sync`, y devuelve de inmediato `HelpdeskRefreshResponse(long SyncRevision, bool Syncing, bool LastSyncFailed)` en `< 50 ms` sin tocar Jira en el hilo HTTP.
  - `HelpdeskSyncRoundService` ejecuta la consulta JQL y lectura de comentarios fuera de transacción y sube `SyncRevision` sólo si hubo mutaciones reales.
  - `HelpdeskJiraSyncJob` (`IHangfireRecurringJob`, cada 2 min) encola `HelpdeskSyncPending(null)` sólo si existen pedidos abiertos o no confirmados.
- `Application/Modules/Helpdesk/Services/HelpdeskRequestService.cs`, `Api/.../HelpdeskRequestsController.cs` y `tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/HelpdeskArchitectureContribution.cs` (**cambian**):
  - Se elimina `WaitForTicketAsync` (bucle de 5 s / 11 `SELECT`) y se vacía `RequestBoundWaitServices` en `HelpdeskArchitectureContribution`.
  - `HelpdeskRequestsController.MapAsync` pasa streams `IFormFile.OpenReadStream` sin copiar hasta 25 MiB a `MemoryStream.ToArray()`.
- `Infrastructure/Modules/Helpdesk/Caching/HelpdeskSettingsCache.cs` (**nuevo**) y `Infrastructure/Modules/Helpdesk/Jira/HelpdeskJiraMetadataCache.cs` (**nuevo**):
  - Cachean `HelpdeskSettings` (TTL 60 s + invalidación post-commit + fallback a BD) y `ListClassificationOptionsAsync` (`createmeta` + descripciones de prioridades, TTL 30 min con `keep: Listed`).
- `Api/Modules/Helpdesk/Controllers/HelpdeskRequestsController.cs` y `HelpdeskPlaybackCookieProtector.cs` (**nuevo** en `Api/Modules/Helpdesk/`):
  - Nueva ruta `POST api/helpdesk/requests/{id:guid}/captures/{fileId:guid}/playback` (`[HasPermission(HelpdeskPermissions.Request)]`, inventariada en `HelpdeskTestModule`): autoriza con `IHelpdeskCaptureService` (verificando acceso y existencia del video sin abrir stream), sella `(ActorUserId, RequestId, FileId, ExpiresAtUtc = now + 10 min)` con `IDataProtectionProvider` (`Helpdesk.VideoPlayback.v1`) en una cookie `HttpOnly; SameSite=Strict; Secure (en HTTPS); Path=/api/helpdesk/requests/{id}/captures/{fileId}; Max-Age=600`, y devuelve `204 NoContent`.
  - `GET api/helpdesk/requests/{id:guid}/captures/{fileId:guid}` admite sesión Bearer normal **o** la cookie firmada de ese `Path` exacto (extrayendo `ActorUserId`, comprobando usuario activo + permiso `helpdesk.request` + `HelpdeskAccessPolicy` en cada request `Range: bytes=...` con `enableRangeProcessing: true`, `Cache-Control: private, no-store`).
- Configuraciones EF (**cambian**) + migración `AddHelpdeskAndReceivedDocumentsScalabilityIndexes` (**nueva**):
  - `HelpdeskSyncConfiguration.cs`: `SyncRevision` (`bigint`, default `0`).
  - `HelpdeskRequestConfiguration.cs`: índices `(CreatedAtUtc, Id)` descendentes y `(Origin, CreatedAtUtc)`.
  - `HelpdeskRequestReader.cs`: búsqueda en `ListAsync` usando el índice GIN `to_tsvector('simple', "SearchText")` existente (con prefijos normalizados `SearchTermsOf`, consistente con `ListSimilarAsync`).
  - `FormReceivedDocumentConfiguration.cs` y `FormDocumentProposalConfiguration.cs`: índice parcial `(ExtractionRequestedAtUtc, Id) WHERE "ExtractionRequestId" IS NOT NULL`, índice `(SenderUserId, ReceivedAtUtc)`, índice parcial cubriente de abiertos e índice GIN sobre `FormDocumentProposals.DocumentIds`.
  - `FormReceivedDocumentQuery.cs`: separa `ListRows` (sin `"ProtectedReading"`) de `DetailRow` (con `"ProtectedReading"`).

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/helpdesk/api/helpdesk.ts` y `pages/HelpdeskPage.tsx` (**cambian**):
  - `useRefresh` guarda `lastSyncRevision` en un `ref`: al volver `POST /api/helpdesk/refresh` (`{ syncRevision, syncing }`), **sólo** invalida `helpdeskRequestListsQueryKey` / `helpdeskRequestDetailsQueryKey` cuando `syncRevision !== lastSyncRevision` (y si `syncing === true`, hace 1 verificación liviana diferida sin cascada en cada clic de fila).
- `src/shared/ui/PhotoViewer.tsx` y `src/features/helpdesk/components/RequestConversation.tsx` (**cambian**):
  - `PhotoViewer` acepta `videoSrc?: string` (además de `blob?: Blob`): cuando recibe `videoSrc`, renderiza `<video src={videoSrc} controls playsInline preload="metadata" />` y habilita «Descargar» delegando en `onDownload` (que descarga bajo demanda sólo si la persona pulsa «Descargar»).
  - `AttachmentViewer` en `RequestConversation.tsx` pide `POST .../playback` para un adjunto de tipo `video` (en vez de `api.blob` de 100 MiB) y pasa `size={formatFileSize(item.file.size, i18n.language)}` y `videoSrc={`/api/helpdesk/requests/${requestId}/captures/${item.file.id}`}` a `PhotoViewer`.

---

### EC-9 · Chat y Asistente de WhatsApp bajo carga de operadores

#### Backend (`ArquitecturaBase`)
- Configuraciones EF (**cambian**) + migración `AddWhatsAppChatScalabilityIndexes` (**nueva**):
  - `WhatsAppContactConfiguration.cs`: índice `(LastInboundAtUtc, Id)` descendente.
  - `WhatsAppOutgoingMessageConfiguration.cs`: índice parcial `(ContactId, WaMessageId) WHERE "WaMessageId" IS NOT NULL`.
  - `WhatsAppAssistantRequestConfiguration.cs`: índice parcial `(ContactId, DecidedAtUtc, Id) WHERE "OutcomeJson" IS NOT NULL`.
- `Infrastructure/Modules/WhatsApp/Caching/WhatsAppSettingsCache.cs` y `WhatsAppAssistantAgentCache.cs` (**nuevos**), `WhatsAppSettingsReader.cs`, `WhatsAppSettingsService.cs`, `WhatsAppAssistantAgentReader.cs` y `WhatsAppAssistantAgentService.cs` (**cambian**): caché Redis con TTL 60 s, invalidación post-commit y fallback a PostgreSQL en `RedisCache.IsUnavailable`.
- `Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppChatReader.cs` y `Application/Modules/WhatsApp/Services/WhatsAppChatQueryService.cs` (**cambian**):
  - `UnreadOnly` filtra `contact.LastInboundSequence > COALESCE(readState.LastReadInboundSequence, 0)` con `LEFT JOIN WhatsAppReadStates` (sin `COUNT(*)` correlacionado sobre toda la tabla).
  - Unifica el último mensaje de preview en una sola proyección/lateral y elimina las 3 consultas `CountChatsAsync` descartadas en cada poll de 5 s.
  - En `GetThreadAsync`, desacopla la consulta de elegibilidad de formularios (`forms.FindContactAsync` → `source.ListAsync`) del poll de mensajes de 5 s (o la cachea/evalúa livianamente sin correr `BusinessForms` completo cada 5 s).
- `WhatsAppWebhookPersistence.cs` y `WhatsAppMessageRepository.cs` (**cambian**): agregan `ListReceiptsByWaIdsAsync(IReadOnlyCollection<string> waMessageIds, ct)` eliminando el N+1 en `ApplyStatusesAsync`.
- `WhatsAppOutgoingProcessor.cs` (**cambia**): muestrea `ObserveWorkloadAsync` como máximo una vez cada 30 s usando `TimeProvider` e `Interlocked`.
- `WhatsAppAudioContentService.cs` (**cambia**): valida vigencia con el `ExpiresAtUtc` de la primera lectura y `timeProvider.GetUtcNow()` tras abrir el stream, evitando la segunda consulta SQL.

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/whatsapp/api/chat.ts` y `src/features/whatsapp/pages/WhatsAppChatPage.tsx` (**cambian**): pasan `needsPerson: filter === "needsPerson"` en `GET /api/whatsapp/chats` y eliminan el `.filter(item => item.needsPerson)` en memoria sobre la página.
- `src/features/whatsapp/pages/WhatsAppChatPage.tsx` / `components/ChatThread.tsx` (**cambian**): envuelven el hilo con `PrivateFormFilesScopeProvider` (alcance `chatReadScopeKey`, limpiado por `useChatReadCleanup`) para retener miniaturas mientras el operador permanece en el chat.
- `src/features/whatsapp/hooks/useFormComposer.ts` (**cambia**): inicia el `setInterval` de 1 s únicamente si `waitUntil > Date.now()`.

---

### EC-10 · Asistente de IA, Consumo y ARCA: índices, loteo N+1, caché Redis y estabilidad de foco

#### Backend (`ArquitecturaBase`)
- Configuraciones EF (**cambian**) + migración `AddAiTurnsAndArcaVouchersScalabilityIndexes` (**nueva**):
  - `AiAssistantTurnConfiguration.cs`:
    - `IX_AiAssistantTurns_SubmittedAtUtc_Usage` sobre `(SubmittedAtUtc, Provider, Model)` con `.HasFilter("\"ProviderSteps\" > 0").IncludeProperties(x => new { x.UsageUnknown, x.InputTokens, x.OutputTokens, x.AudioSeconds })`.
    - `IX_AiAssistantTurns_Content_OwnerUserId` sobre `(OwnerUserId, ContentExpiresAtUtc, Id)` con `.HasFilter("\"ProtectedQuestion\" IS NOT NULL")`.
  - `ArcaVoucherConfiguration.cs`:
    - `IX_ArcaVouchers_Authorized_Sequence_IssuedOn` sobre `(Environment, Cuit, PointOfSale, VoucherType, IssuedOn)` descendente en `IssuedOn` con `.HasFilter("\"State\" = 'Authorized'")`.
    - `IX_ArcaVouchers_Pending_Sequence_Created` sobre `(Environment, Cuit, PointOfSale, VoucherType, CreatedAtUtc, Id)` con `.HasFilter("\"State\" IN ('Queued', 'Uncertain')")`.
- Cachés Redis (**nuevos** + integración en lectores/servicios):
  - `Infrastructure/Modules/WhatsApp/Usage/WhatsAppUsageCache.cs` + `SemaphoreSlim(2, 2)` en `WhatsAppPricingAnalyticsClient.cs` (y exclusión de `429` de analytics para no degradar `WhatsAppHealth` del transporte de mensajería).
  - `Infrastructure/Modules/ArtificialIntelligence/Caching/AiConnectionCache.cs` y `AiBusinessInformationCache.cs` (con invalidación post-commit y fallback a BD).
  - `Infrastructure/Modules/Arca/Connection/ArcaAccessTicketCache.cs` + fast-path en `ArcaAccessTicketProvider.cs`: si `stale is null`, lee de Redis (o `IArcaConnectionReader.FindTicketAsync` `AsNoTracking` si Redis no responde), descifra y verifica vigencia + delegación **sin abrir transacción ni llamar `LeaseAsync` (`pg_advisory_xact_lock`)**; sólo entra a `LeaseAsync` cuando falta o requiere renovación. Invalidación al desconectar o subir certificado.
  - `Infrastructure/Modules/Arca/Invoicing/ArcaCatalogFeedCache.cs` para `ArcaStructuredCatalogFeed` (TTL 2 h con `keep`) y `ListPointsOfSaleAsync` (TTL 3 min con `keep`).
- `Application/Modules/BusinessForms/Services/FormAssistantCandidatePolicy.cs` (**cambia**): precarga una vez `FindRecipientDataAsync`, reglas vigentes por lote de `DefinitionId`, diseños PDF por lote y opciones de catálogos deduplicadas por `(CatalogId, MatchContainment, Culture)`.
- `Infrastructure/Modules/ArtificialIntelligence/Workers/AiAssistantCoordinator.cs`, `AiAssistantTurnRunner.cs`, `AiAssistantReader.cs`, `AiAssistantService.cs`, `AiAssistantRetentionService.cs`, `AiAssistantResponsePolicy.cs` y `ArtificialIntelligenceInfrastructureRegistration.cs` (**cambian**):
  - `FindCancellationStateAsync(Guid turnId, ct)` proyecta sólo `(State, Fence, CancelRequestedAtUtc)`.
  - `ObserveWorkloadAsync` muestreado cada 30 s.
  - Carga por lote de recibos, conversaciones fuente y tools en `RemoveConversationAsync` y `PurgeBatchAsync`.
  - Un único descifrado del primer turno con adjunto en `AiAssistantResponsePolicy`.
  - Se elimina la llamada duplicada a `AddAiAssistantProvidersAndProtection()` en `ArtificialIntelligenceInfrastructureRegistration.cs:85`.
- `Application/Modules/Arca/Services/Invoicing/ArcaVoucherService.cs` y `Connection/ArcaServiceSessionIssuer.cs` (**cambian**): `PreviewAsync` usa lectores `AsNoTracking` y `OpenChosenAsync` evita re-consultar las mismas tablas.

#### Frontend (`ArquitecturaBaseFront`)
- `src/features/usage/pages/UsagePage.tsx` (**cambia**): `staleTime: 5 * 60_000` y `refetchOnWindowFocus: false` en `whatsAppUsageKey(month)`.
- `src/features/artificial-intelligence/hooks/useAiConnectionEditor.ts` y `useAiModels.ts` (**cambian**): `confirmSaved` usa `receipt.connection` sin `GET` extra, y `basis` de `useAiModels` excluye `revision` cuando la clave guardada no cambió.
- `src/features/artificial-intelligence/pages/AiAssistantPage.tsx`, `hooks/useAssistantConversation.ts` y `src/features/business-forms/components/assistant/FormsProposalCard.tsx` (**cambian**):
  - Limpia `accepted` apenas el turno pasa a estado terminal.
  - Deshabilita `AssistantComposer` sólo con `isPending` / envío activo, nunca con `isFetching` de foco.
  - Conserva caché corta (`staleTime: 15_000, gcTime: 60_000`) entre rutas para el mismo `userId`.
  - `FormsProposalCard` evalúa `replaced` antes de habilitar la query `useAssistantProposalCreation` (`enabled: !replaced`).

---

## 7. Matriz resumen de pruebas nuevas obligatorias por Ticket

| Ticket | Pruebas de Arquitectura (`ArchitectureTests`) | Pruebas de Integración (`Api.IntegrationTests`) | Pruebas de Front (`Vitest` / `Playwright`) |
|---|---|---|---|
| **EC-1** | `SynchronousPersistenceCallTests` (+ controles) | `GET /api/me` `<= 3` SQL; `GET /brand/logo` `304` con `0` SQL y `0` Blob; `EmailQuotaGuard` `Index Scan`; `GlobalRequestLimits` antes de localización | `AuthProvider` limpia `queryClient` en `401`; `ProfilePage` carga tarjetas en paralelo |
| **EC-2** | — | `PUT /api/roles/{id}` (35 permisos) `<= 8` SQL y `0` `SAVEPOINT`; `GET /users` `Index Scan`; `filter-counts` `0` lecturas en `AspNetUsers` | `UserEditDialog` desde `/datos-de-personas` hace `1` solo `GET /users/{id}`; editar usuario no invalida opciones de filtro |
| **EC-3** | `FormsTransactionContribution` con `forms:definition:` | Captura concurrente en Form B no espera transacción bloqueada de Form A; `FormSettingsCache` con Redis arriba y pausado; `FormOverviewReader` sin subconsulta doble | Plegar y reabrir panel lateral de Formularios dentro de 30 s no repite `COUNT(*)` |
| **EC-4** | — | `ExplainPlanAssert` `0 Seq Scan` en `dashboard/search`, `records/search` con filtro de valor y `records/counts`; `GET /records/{id}` con `GroupBy` `<= 6` SQL | Abrir panel «Filtros» hace `0` requests hasta abrir un `Picker`; `FolderFormsDialog` con 500 formularios abre en `1` página |
| **EC-5** | — | Exportar 2.000 respuestas con bloques `<= 20` SQL, `0` lecturas de archivos y paridad exacta de celdas XLSX; replay/error en `POST /entries/{id}` no abre streams | — |
| **EC-6** | — | Paridad completa con `FormCatalogDeletionIntegrationTests` (BC1-A) + backfill; `GET /catalogs` y `GET /catalogs/{id}` `<= 4` SQL y `0` acceso a `BusinessFormRecords` | `FormEditorPage` con 5 preguntas de catálogo plegadas hace `0` `GET /catalogs/{id}` |
| **EC-7** | `CatalogFullLoadBoundaryTests` (`ListAllItemsAsync` restringido) | `GET /catalogs/{id}`, `GET /entries/{id}/options` y `PUT /person-data/{id}` leen `<= 50` ítems sobre catálogos de 5.000 opciones | `CatalogEditorPage` con columnas tipo catálogo hace `0` lecturas de fuente hasta abrir celda; guardar borrador no re-pide `suggestions` |
| **EC-8** | `BackgroundPollingTests` con `RequestBoundWaitServices` vacío | `POST /helpdesk/refresh` `< 50 ms` sin llamar a Jira en hilo HTTP; `HelpdeskJiraMetadataCache`; streaming `206` con cookie de ruta y `401`/`404` fuera de ruta; `documents/search` sin `ProtectedReading` | Clicar fila en `HelpdeskPage` sin cambio de `syncRevision` hace `1` solo `GET`; `PhotoViewer` reproduce `<video src>` sin `api.blob` |
| **EC-9** | — | `ExplainPlanAssert` `0 Seq Scan` en `WhatsAppContacts` y `WhatsAppOutgoingMessages`; `GetThreadAsync` `<= 6` SQL; webhook 50 statuses = `1` `SELECT` de recibos; `WhatsAppSettingsCache` | Filtro «Requieren persona» envía `?needsPerson=true` y muestra resultados de página 2+; miniaturas retenidas al cambiar de chat |
| **EC-10** | — | `ExplainPlanAssert` `0 Seq Scan` en `AiUsageReader` y `ArcaVouchers`; `forms.assistant-candidates` (30 forms) `<= 12` SQL; `ArcaAccessTicketProvider` vigente = `0` locks SQL; `WhatsAppUsageCache` | `Alt + Tab` en `UsagePage` no llama a Meta; guardar retención en `AiSettingsPage` no llama modelos; `Alt + Tab` en `AiAssistantPage` no apaga compositor |
