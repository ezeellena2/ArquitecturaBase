# Propuesta de reglas ejecutables de consultas, carga, async, Redis, avisos en vivo y cierre

- **Fecha:** 2026-12-08
- **Alcance:** `C:\Users\ezequ\source\repos\ArquitecturaBase` (.NET 10) y `C:\Users\ezequ\source\repos\ArquitecturaBaseFront`, rama `main`.
- **Estado:** propuesta consolidada de sólo lectura para revisión y decisión del titular, a partir de:
  - [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) (pendiente de verificación por Claude);
  - [`2026-12-08-antigravity-avisos-en-vivo.md`](2026-12-08-antigravity-avisos-en-vivo.md) (diseño `AB-305` de avisos SSE sin sondeo);
  - [`2026-12-08-antigravity-redis.md`](2026-12-08-antigravity-redis.md) *(nota: `docs/plans/2026-12-08-redis.md` todavía no está creado en el checkout; las reglas de privacidad, HMAC y memoria acotada se toman de esa revisión de Redis del mismo día)*;
  - [`2026-12-08-antigravity-verificacion-mw4-a-mw7.md`](2026-12-08-antigravity-verificacion-mw4-a-mw7.md) (hallazgo `V1` sobre `HelpdeskRemovalGuideTests` y `git ls-files`).
- **Límites respetados:** no se modificaron archivos de `src/`, `tests/`, otros `docs/` ni el front, no se compiló, no se ejecutaron tests y no se hizo commit.

---

## 1. Resumen de las diez reglas propuestas

En lugar de una regla puntual por hallazgo, los problemas de consultas, memoria, bloqueo, caché, sondeo y verificación quedan cubiertos por **diez invariantes transversales**, cada una protegida por un test o control automático con caso positivo y caso negativo ([fila 33 de las premisas](../architecture/premisas-de-la-plantilla.md)):

1. **R1 · Índices para lo que crece:** Todo filtro, unión u orden sobre una tabla que crece con el uso entra por un índice cuyas columnas líderes y filtro parcial coinciden con la consulta.
2. **R2 · Consultas y guardados constantes:** Una operación ejecuta la misma cantidad acotada de consultas SQL, guardados y pedidos HTTP con una fila que con mil, resolviendo colecciones por lote.
3. **R3 · Sin recorrer JSON ni tablas enteras al leer:** Ninguna lectura recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces y resúmenes que muestra una lista se mantienen indexados al escribir.
4. **R4 · Chequeos pesados y terceros, a pedido:** Los diagnósticos costosos, las agregaciones que la pantalla no muestra y las llamadas a proveedores externos se ejecutan a pedido sobre el recurso elegido o en segundo plano, nunca por fila de un listado ni en cada montaje, foco o sondeo.
5. **R5 · Desplegables con búsqueda y carga de a 20:** Todo `Picker` de datos que crecen consulta al servidor recién al abrirse, con búsqueda y páginas de 20 opciones, sin bajar listas completas ni encadenar todas las páginas en segundo plano.
6. **R6 · Persistencia `async`, token hasta EF y archivos por stream:** En código productivo están prohibidas las llamadas síncronas a la base y copiar archivos o exportaciones grandes enteras a memoria antes de validar, y el `CancellationToken` llega hasta EF Core, Redis y HTTP salvo al confirmar un efecto externo ya ejecutado.
7. **R7 · Lo principal primero y lo secundario aparte:** Cada pantalla pide en paralelo los datos de su vista principal sin cascadas artificiales, posterga secciones, historiales y selectores cerrados hasta que se abren y sólo invalida o limpia las consultas cuyo dato o dueño cambió.
8. **R8 · Locks por recurso y Redis acotado, sin permisos ni datos personales en claro:** Los locks transaccionales se toman por el recurso que cambia sin lecturas pesadas adentro, y `RedisCache` —nunca usado para permisos, sin secretos ni datos personales en claro, con `HMACSHA256` sobre identificadores y entradas de hasta `64 KiB` dentro de los `256 MB`— resuelve ajustes singleton, tickets cifrados y metadatos estables con versión propia y degradación limpia antes de abrir transacciones, locks o almacenamiento externo.
9. **R9 · Una pantalla no pregunta por las dudas; quien tiene la novedad avisa:** Ninguna pantalla pregunta al servidor con un reloj fijo por si algo cambió: quien confirma un cambio publica después del commit un aviso mínimo (`type` e `id`, sin datos) por una única conexión SSE autenticada, y la pantalla relee sólo la consulta alcanzada.
10. **R10 · Verificación de cierre sobre lo commiteado, sin archivos sueltos:** Un corte se da por terminado sólo después de correr sus verificaciones sobre el árbol ya commiteado, sin cambios pendientes ni archivos sin seguimiento no ignorados que alteren lo que ven el compilador o los tests.

> **Cuidado del límite de 30 KB en las cadenas de instrucciones (`InstructionChainSizeTests` e `instructionChainSize.test.ts`):** los `AGENTS.md` enumerados abajo reciben únicamente **un recordatorio de una línea con el enlace** a su fuente canónica; el detalle vive en [`docs/architecture/backend.md`](../architecture/backend.md), [`docs/guides/validar-un-cambio.md`](../guides/validar-un-cambio.md), [`docs/guides/agregar-cache.md`](../guides/agregar-cache.md), [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md) y [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md) ([receta](../guides/instrucciones-por-carpeta.md#tamaño-de-las-guías)).

---

## 2. Detalle de cada regla: texto, ubicación, hallazgos cubiertos y test con control positivo y negativo

### R1 · Índices para lo que crece

- **Regla:** Todo filtro, unión u orden sobre una tabla que crece con el uso entra por un índice cuyas columnas líderes y filtro parcial coinciden con la consulta.
- **Por qué:** Un listado o worker que anda en milisegundos con 50 filas de desarrollo degrada a escaneos completos (`Seq Scan`) y ordenamientos en disco cuando la tabla acumula decenas o cientos de miles de usuarios, mensajes, turnos, comprobantes o respuestas, o cuando una consulta omite la primera columna (`DefinitionId`) o el predicado parcial (`ReplacedByRecordId IS NULL`, `NOT "IsDeleted"`) del índice existente.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 1).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), nueva sección `## Presupuesto de consultas, índices y carga` y referencia en `Presentación general y precedencia` (`ApplySort` / `SortableFields`).
  - **Front:** sin regla adicional en el front (el front ya ata el `id` de toda columna ordenable y las claves de `useFilters` al contrato del backend).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - `AGENTS.md` (raíz del backend, en `Guardar, errores y persistencia`);
    - `src/ArquitecturaBase.Infrastructure/Persistence/Configurations/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md`):**
  - **Top 3** (`WhatsAppContacts` sin índice `(LastInboundAtUtc DESC, Id DESC)`, `WhatsAppOutgoingMessages` sin `(ContactId, WaMessageId)`, `WhatsAppAssistantRequests` sin índice parcial por `OutcomeJson IS NOT NULL`).
  - **Top 4** (`Seq Scan` global en `FormDashboardReader` y `FormResponseReader.Facets` por omitir `DefinitionId` en `ReferenceLabelSql`; `BusinessFormRecordValues` sin índices parciales por valor y sin `DefinitionId`).
  - **Top 5** (`UserInvitations` sin índices `(Channel, SentAtUtc)` ni `(SentBy, Channel, SentAtUtc)` en `EmailQuotaGuard`).
  - **Top 7** (`HelpdeskRequests` sin `(CreatedAtUtc, Id)` ni `(Origin, CreatedAtUtc)`, y búsqueda con `ILike("%…%")` ignorando el GIN `SearchText`).
  - **Top 8** (`AspNetUsers` sin índices en `CreatedAtUtc`, `IsActive`, `IsDeleted` ni búsqueda).
  - **Top 9** (`AiAssistantTurns` sin índice por `SubmittedAtUtc` en Consumo ni por `OwnerUserId` en métricas post-turno).
  - **Sección 3.1.1** (`LoginAudits` sin filtro parcial `WHERE "Succeeded"`), **3.4.3** (`BusinessFormRecords` sin `State` cubriente en `Overview`), **3.4.4** (`FormDraftChanges` sin `(DefinitionId, ConfirmedRevision DESC, Id DESC)`), **3.5.3** (`FormDocumentReadingReader` sin `ReplacedByRecordId IS NULL` y `FormRuleReader`/`FormResponseReader` sin `DefinitionId`), **3.6.2** (`BusinessFormActionRuns` sin filtro parcial `Waiting/Running`), **3.7.3** (`FormReceivedDocuments` sin índice parcial por `ExtractionRequestId IS NOT NULL`, `SenderUserId` ni GIN en `FormDocumentProposals.DocumentIds`), **3.8.3** (`ItemUses.cs` sin acotar `CatalogId`) y **3.11.2** (`ArcaVouchers` sin índices parciales para `MAX(IssuedOn) WHERE State = 'Authorized'` y desencolado `Queued`).
- **Test que la hace cumplir (`QueryIndexPlanTests` en `Api.IntegrationTests/Persistence` + aportes por `IApiTestModule`):**
  - **Mecanismo:** en PostgreSQL, con pocas filas el optimizador prefiere `Seq Scan` aunque exista índice, pero si dentro de una transacción de sólo lectura el test ejecuta `SET LOCAL enable_seqscan = off;` y luego `EXPLAIN (FORMAT JSON)` sobre la consulta real parametrizada de cada lector (con ~50 filas sembradas), PostgreSQL **emite `Index Scan`, `Index Only Scan` o `Bitmap Index Scan` sí y sólo sí existe un índice compatible** con las columnas líderes, el orden y el predicado parcial. Si falta el índice, se omite la columna líder o no coincide el filtro parcial, PostgreSQL está obligado a emitir `"Node Type": "Seq Scan"` aun con `enable_seqscan = off`. El arnés recorre las consultas de tablas que crecen declaradas por el núcleo y por cada módulo (`IApiTestModule`, [ADR 0013](../decisions/0013-composicion-de-modulos-en-tests.md)), cubriendo el orden por defecto, cada campo de `SortableFields` y cada filtro soportado, y falla si el plan contiene algún `Seq Scan` fuera de una lista blanca explícita de tablas chicas estáticas.
  - **Control positivo:** ejecutar `QueryPlanAssert.AssertUsesIndexAsync` sobre `LoginCodes` filtrando por `(DestinationHash, Purpose)` activo o `AspNetUsers` por `NormalizedEmail` con `NOT "IsDeleted"` devuelve `Index Scan` y `0` nodos `Seq Scan`.
  - **Control negativo:** ejecutar el mismo verificador sobre una consulta de control en `TestFeatures` que filtra por una columna sin índice, saltea la primera columna de un índice compuesto `(ParentId, ChildId)` u omite el filtro `WHERE "Active"` de un índice parcial devuelve `"Node Type": "Seq Scan"` pese a `enable_seqscan = off`, y el assert falla nombrando la tabla y el predicado.

---

### R2 · Consultas y guardados constantes

- **Regla:** Una operación ejecuta la misma cantidad acotada de consultas SQL, guardados y pedidos HTTP con una fila que con mil, resolviendo colecciones por lote.
- **Por qué:** Un `await` de base de datos, un `SaveChangesAsync` con `SAVEPOINT` o un `GET` HTTP adentro de un bucle sobre ítems, permisos, formularios, mensajes o tarjetas multiplica linealmente la latencia, agota el pool de conexiones, retiene locks durante decenas de viajes de red y dispara el limitador `429` por operador.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 2).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga` e `Identity y escrituras que exigen la transacción`.
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), sección `Rendimiento`, y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), sección `Tablas` / `Estructura de una pantalla`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Services/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/AGENTS.md`.
    - Front: `src/features/AGENTS.md`, `src/shared/api/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md`):**
  - **Top 1 y Top 2** (`CatalogQuestionName.tsx` disparando `N` `GET /api/forms/catalogs/{id}` por cada pregunta plegada; `CatalogExtraFieldInput.tsx` disparando `2 × K` `GET` por columnas extra; `FormCatalogFieldPresentation.SourcesAsync` consultando `K` catálogos fuente en bucle).
  - **Top 4** (`FormExportService` ejecutando ~500 consultas SQL secuenciales en 100 tandas de 100 respuestas y releyendo usuarios, versiones y archivos en cada tanda).
  - **Top 7** (`HelpdeskSyncService` haciendo `N + 1` llamadas HTTP secuenciales a `/comment` de Jira, y `JiraHelpdeskTicketClient` haciendo `N` llamadas a `/priority/{id}`).
  - **Top 8** (`RoleRepository.SetRolePermissionsAsync` ejecutando `36+` `SaveChangesAsync` + `SAVEPOINT` uno por permiso).
  - **Top 9 y 3.2.2 / 3.2.3** (`FormAssistantCandidatePolicy` con `150–400+` consultas SQL N+1 al evaluar formularios; `FormsProposalCard.tsx` con `N` `GET` por propuesta en el hilo; `RemoveConversationAsync` y `PurgeBatchAsync` con `3N + 1` consultas bajo lock; triple lectura del mismo usuario en `bootstrap`).
  - **Sección 3.1.1** (`GET /api/me` con 6 viajes secuenciales para una misma cuenta), **3.4.4** (`FormLifecycleReader` re-consultando las mismas 20 filas y `FormMissingRequestReader` agrupando 4 veces la misma tabla), **3.7.3** (triple lectura de `BusinessFormsSettings` en un mismo request) y **3.9.2** (`ApplyStatusesAsync` con `N + 1` `GetReceiptAsync` en lotes del webhook de Meta y doble consulta en `WhatsAppAudioContentService`).
- **Test que la hace cumplir (`ConstantQueryCountTests` en `Api.IntegrationTests` + `constantRequests.test.tsx` en Vitest/MSW):**
  - **Backend (`CountingDbCommandInterceptor`):** un `DbCommandInterceptor` en el arnés de integración cuenta comandos SQL y sentencias `SAVEPOINT` por operación. Cada prueba ejecuta el mismo caso de uso con `N = 2` elementos y con `N = 25` elementos (2 vs. 25 filas en la página, 2 vs. 25 permisos al guardar un rol, 2 vs. 25 estados de entrega en el webhook, 2 vs. 25 formularios candidatos con catálogos compartidos, 2 vs. 15 turnos al borrar una conversación), y exige **`commands(N = 25) == commands(N = 2)`** y **`savepoints == 0`** (o constante fija cuando interviene una sola escritura de `UserManager`).
  - **Front (`MSW request recorder`):** monta la pantalla con `N = 2` vs. `N = 15` elementos repetidos (preguntas plegadas en `FormEditorPage`, columnas extra en `CatalogEditorPage`, tarjetas de propuesta en `AiAssistantPage`) y exige **`requests(N = 15) === requests(N = 2)`**.
  - **Control positivo:** hidratar hijos de una página con `WHERE ParentId = ANY(@pageIds)` y actualizar `RoleClaims` en lote dentro de una única `UnitOfWork` ejecutan exactamente la misma cantidad de comandos SQL con `N = 2` y con `N = 25`, y `0` `SAVEPOINT`.
  - **Control negativo:** un servicio o componente de control que consulta un lector o invoca `AddClaimAsync` / `api.get` dentro de un `foreach` pasa de 3 llamadas con `N = 2` a 26 llamadas con `N = 25` y falla el assert de complejidad constante `O(1)`.

---

### R3 · Sin recorrer JSON ni tablas enteras al leer

- **Regla:** Ninguna lectura recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces y resúmenes que muestra una lista se mantienen indexados al escribir.
- **Por qué:** Extraer caminos recursivos (`jsonb_path_query(..., '$.**')`, `jsonb_array_elements`, regex sobre textos largos) a lo largo de tablas operativas enteras o materializar en C# los 10.000 ítems de un catálogo (y `K × 10.000` de sus fuentes) convierte cada apertura de pantalla en segundos de CPU en PostgreSQL y decenas de megabytes en el Large Object Heap de .NET.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 3).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga` y `Nombres de repositorios y lectores` (`List…` y `Count…`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), sección `Listados` (prohibición de filtrar en cliente una página parcial del servidor, como `needsPerson` en WhatsApp).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Interfaces/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/AGENTS.md`.
    - Front: `src/features/whatsapp/hooks/AGENTS.md`, `src/features/business-forms/hooks/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md` y `verificacion-mw4-a-mw7.md`):**
  - **Top 1 y Sección 2** (`FormCatalogReader.FindUsageCounts`, `CountUsageAsync` y `ListUsesAsync` abriendo JSONB y regex sobre 10 tablas enteras en cada `GET /api/forms/catalogs`, `GET /api/forms/catalogs/{id}`, importación y borrado; borrado de hasta 10.000 `BusinessFormCatalogItem` cargándolos con tracking).
  - **Top 2** (`ListAllItemsAsync` cargando 10.000 opciones + `K × 10.000` fuentes y 30.000 `JsonSerializer.Deserialize` en `FormCatalogService.GetAsync`, `ManualOptionsAsync`, `FormConditionChoicePolicy`, `FormSuggestionReader` —que además baja `SchemaJson` de todos los formularios publicados— y `FormPublicationGuard`).
  - **Top 3** (`WhatsAppChatPage.tsx` filtrando `needsPerson` en React sobre la página 1 en lugar de enviarlo a SQL).
  - **Top 5** (`DeliveryRepository.DeleteExpiredAsync` haciendo `ToListAsync()` sin tope de filas con `ProtectedPayload` grandes).
  - **Top 8** (`PermissionDelegationGuard` llamando `ListAllRolesAsync()` y filtrando nombres en C#).
  - **Top 9** (`ObserveCancellationAsync` trayendo blobs cifrados cada 500 ms en lugar de escalares).
  - **Sección 3.1.2** (`FormFolderReader` cargando toda `FormFolders` a memoria), **3.6.2** (`FormEntryCatalogPolicy.GroupValuesAsync` cargando 20.000 ítems al ver una respuesta y `FormActionRunReader.FindNextDueAtAsync` haciendo `ToArrayAsync()` para calcular `Min` en C#), **3.7.3** (`FormReceivedDocumentQuery` transfiriendo el blob `ProtectedReading` en el listado), **3.8.3** (`ItemUses.cs` recorriendo `FieldValuesJson` de todos los catálogos), **3.8.4** (`FormPersonDataService` cargando 10.000 opciones para validar 1 `Guid` en `PUT /person-data/{userId}`) y **`V8.3` de `verificacion-mw4-a-mw7.md`** (`ListDeprecationScheduleAsync` leyendo sin `Take` todos los `WhatsAppFlowBindings` dos veces por ronda).
- **Test que la hace cumplir (`BoundedReaderQueryTests` en `ArchitectureTests` + `RowReadBudgetTests` en `Api.IntegrationTests`):**
  - **Estático (`ArchitectureTests/BoundedReaderQueryTests.cs` con `CallSites.Literals` y `CallSites.Calls`):**
    1. Inspecciona todos los literales SQL de `Infrastructure` y **prohíbe** caminos JSONB recursivos (`jsonb_path_query`, `'$.**'`) y expresiones regulares (`~`, `~*`) en lectores, exigiendo contención GIN (`@>`, `jsonb_path_exists` acotado por clave indexada) o tablas relacionales de referencias mantenidas al escribir.
    2. Prohíbe en lectores y repositorios llamadas a `Enumerable.Min`/`Max`/`Count`/`Where`/`OrderBy` sobre el resultado de `ToListAsync`/`ToArrayAsync` de entidades sin tope, y restringe métodos `ListAll*Async` sin `PagedRequest` ni filtro de IDs únicamente a exportación/importación masiva o tablas con tope de dominio chico declarado con motivo.
  - **Dinámico (`Api.IntegrationTests/Persistence/RowReadBudgetTests.cs` con `CountingDbDataReader`):** un `DbCommandInterceptor` envuelve cada `DbDataReader` y suma las filas totales transferidas desde PostgreSQL a .NET en un request HTTP. Con 400 opciones sembradas en catálogos, 200 formularios y 500 respuestas, exige que cualquier lectura de `pageSize = 20` o detalle/validación puntual (`GET /api/forms/catalogs?pageSize=20`, `GET /api/forms/catalogs/{id}`, `GET /api/forms/entries/{id}/options?pageSize=20`, `PUT /api/forms/person-data/{userId}`) lea en total **`<= 80` filas** y no toque `BusinessFormRecords` al listar catálogos.
  - **Control positivo:** un lector que pagina `Take(20)` en SQL y resuelve etiquetas fuente con `WHERE Id = ANY(@idsDeLaPagina)` lee `<= 40` filas aunque existan 400 sembradas, y un SQL con `FieldValuesJson @> @filter::jsonb` pasa `BoundedReaderQueryTests`.
  - **Control negativo:** (a) un lector de control en `ArchitectureTests` con un literal SQL que contiene `jsonb_path_query` o `'$.**'` es reportado por `BoundedReaderQueryTests`; (b) un lector de control que ejecuta `ToListAsync()` de las 400 filas antes de devolver 20 supera el presupuesto de 80 filas de `CountingDbDataReader` y hace fallar el test.

---

### R4 · Chequeos pesados y terceros, a pedido

- **Regla:** Los diagnósticos costosos, las agregaciones que la pantalla no muestra y las llamadas a proveedores externos se ejecutan a pedido sobre el recurso elegido o en segundo plano, nunca por fila de un listado ni en cada montaje, foco o sondeo.
- **Por qué:** Cuando un `GET` o un `POST` disparado automáticamente al abrir una página, cambiar de fila, hacer `Alt+Tab` o refrescar recalcula validaciones de publicación/corrección, cuenta facetas descartadas por la UI o golpea en vivo a Jira, Meta, OpenAI o Anthropic, multiplica el costo por cada operador conectado, degrada la salud ante `429` externos y retiene hilos HTTP.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 4).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga`, `Servicios de fondo y reposo` (sin esperas sondeadas dentro de un request HTTP) y `Caché compartido en Redis` (lecturas de terceros con `keep`).
  - **Front:** [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), secciones `Filtros y búsqueda` (sin endpoints de conteos cuando no se muestran cantidades) y `Tablas` / `Estructura de una pantalla`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Services/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/features/AGENTS.md`, `src/features/helpdesk/AGENTS.md`, `src/features/usage/AGENTS.md`, `src/features/artificial-intelligence/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md`):**
  - **Top 1** (`ListUsesAsync` ejecutado para las 20–50 filas en cada `GET /api/forms/catalogs` y en cada `GET /api/forms/catalogs/{id}`).
  - **Top 2 y 3.5.2** (`presentationCheck` sobre 10.000 filas en cada `GET /catalogs/{id}` y disparos automáticos de `recipient-maximums` / `presentation-checks` al expandir una pregunta).
  - **Top 3** (3 `CountChatsAsync` descartados y recálculo completo de elegibilidad de formularios en el hilo del chat).
  - **Top 4** (`matching.Count(...)` correlacionado por opción en `POST .../records/counts`, descartado por `ResponseFacetControl.tsx`).
  - **Top 7** (`HelpdeskPage.tsx` disparando `POST /api/helpdesk/refresh` en vivo contra Jira en cada clic de fila + invalidación ×4, y `HelpdeskRequestService.WaitForTicketAsync` reteniendo el `POST` 5 s con 11 `SELECT`).
  - **Top 8** (`GET /api/users/filter-counts` calculando 50 conteos por rol y tramos que `UsersFilterBar.tsx` descarta; `RoleReader.Project` contando usuarios por rol en consultas que sólo necesitan nombres o permisos).
  - **Top 9** (`UsagePage.tsx` con `staleTime: 0` golpeando Meta Graph API en cada montaje y `Alt+Tab`; `useAiModels.ts` golpeando OpenAI / 20 páginas de Anthropic al montar `/configuracion/ia` y tras guardar cambios que no tocan la clave; `ObserveWorkloadAsync` corriendo 8 agregaciones tras cada turno).
  - **Sección 3.4.2** (`FormsPage.tsx` pidiendo `GET /api/forms/definitions/facets` descartado y `GET /api/forms/overview` entero sólo por un contador), **3.6.2** (`GET /api/forms/records/{id}` armando todo el formulario de corrección con 20.000 ítems antes de que alguien pulse «Corregir»), **3.9.2** (`ObserveWorkloadAsync` corriendo 3 `COUNT`/`MIN` globales tras cada mensaje saliente de WhatsApp) y **3.11.2** (doble llamada SOAP `ListPointsOfSaleAsync` en ARCA).
- **Test que la hace cumplir (`BackgroundPollingTests` endurecido + `NoExternalCallsOnScreenReadTests` en `Api.IntegrationTests` + `onDemandActions.test.tsx` en Vitest/MSW):**
  - **1) `ArchitectureTests/BackgroundPollingTests.cs`:** se retira `RequestBoundWaitServices` (`DeclaredRequestBoundWaits`) y se cierra el escaneo sobre todos los tipos de `Application`, `Infrastructure` y `Api` (cubriendo también `TimeProvider.CreateTimer`, `Timer` y `Thread.Sleep`, hallazgo `V9`), prohibiendo sin excepciones esperas sondeadas dentro de un request HTTP.
  - **2) `Api.IntegrationTests/Integrations/NoExternalCallsOnScreenReadTests.cs`:** instala un `CountingHttpMessageHandler` sobre los `HttpClient` externos (Meta, Jira, OpenAI, Anthropic, Google Places, ARCA) y verifica que ningún `GET` de pantalla ni navegación invoque un proveedor externo sin pasar por `RedisCache` (segunda lectura y `focus` hacen `0` llamadas externas) y que ningún request interactivo ejecute `> 1` viaje HTTP externo sincrónico.
  - **3) Front (`Vitest + MSW`):** monta `UsagePage`, `AiSettingsPage`, `HelpdeskPage`, `FormsPage` y `FormEditorPage`, simula `focus` de ventana y navegación de filas con `↓`, y exige `0` llamadas a endpoints descartados (`/facets`), `0` `POST` de proveedores/diagnósticos sin clic explícito en su botón y `0` re-lecturas de listado al seleccionar una fila cuando no cambiaron datos.
  - **Control positivo:** un `*RoundService` invocado por un handler de Wolverine pasa `BackgroundPollingTests`; una lectura cacheada de consumo de Meta hace `1` llamada en el primer miss y `0` en lecturas posteriores dentro del TTL; pulsar «Actualizar modelos» en `/configuracion/ia` hace `1` `POST /api/ai/connection/models`.
  - **Control negativo:** `ControlPollingApplicationService` con `Task.Delay` falla `BackgroundPollingTests`; un cliente externo sin caché o un `useEffect` que dispara un `POST` al montar o en `focus` incrementa el contador del espía HTTP / MSW y hace fallar el test.

---

### R5 · Desplegables con búsqueda y carga de a 20

- **Regla:** Todo `Picker` de datos que crecen consulta al servidor recién al abrirse, con búsqueda y páginas de 20 opciones, sin bajar listas completas ni encadenar todas las páginas en segundo plano.
- **Por qué:** Montar celdas o filtros cerrados que piden sus listas al arrancar, o encadenar `fetchNextPage()` en un `useEffect` hasta agotar miles de registros, bloquea la interfaz en skeleton, multiplica consultas pesadas que el usuario quizá nunca abra y choca solo contra el rate limit de lectura (`429`).
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 5).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), sección `Presentación general y precedencia` (`Tamaño de página`: endpoints de opciones para selectores paginados de a 20 con `search` e hidratación puntual de seleccionadas con `ids`).
  - **Front:** [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md), sección `Elegir de una lista` (`Picker`), y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), sección `Formularios y selección`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/shared/ui/AGENTS.md`, `src/features/business-forms/components/AGENTS.md`, `src/test/architecture/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md`):**
  - **Top 2 y 3.5.2** (`CatalogExtraFieldInput.tsx` y `CatalogFieldSourceInput.tsx` pidiendo catálogos e ítems con el `Picker` cerrado; `rules/options` y `suggestions/options` bajando hasta 10.000 opciones de golpe en lugar de paginar por catálogo).
  - **Top 4** (`ResponseFacetControl.tsx` pidiendo opciones de facetas de todas las preguntas al abrir el panel «Filtros», antes de abrir ningún `Picker`).
  - **Top 8** (`GET /api/roles` sin paginar y con conteos/claims completos para poblar selectores).
  - **Top 10** (`FolderFormsDialog.tsx` encadenando en un `useEffect` todas las páginas de `GET /api/forms/definitions?pageSize=50&page=1..N` mientras bloquea el `Picker` en skeleton).
  - **Sección 3.8.2** (`CatalogFiltersEditorPage` pidiendo `filters/options` ansiosamente al montar).
- **Test que la hace cumplir (`pickerPagination.test.ts` en `src/test/architecture` + `pickerRemoteLoading.test.tsx` en Vitest/MSW):**
  - **1) Control estático AST (`src/test/architecture/pickerPagination.test.ts`, en `npm run lint`):** analiza el AST de TypeScript de `src/features` y `src/shared` y rechaza:
    - **`eager-infinite-pagination`:** llamar a `.fetchNextPage(` dentro de `useEffect` o `useLayoutEffect` (sólo puede llamarse desde una interacción del usuario como `onLoadMore`).
    - **`unbounded-picker-loading`:** pasar `hasNextPage` dentro de la prop `loading` de `<Picker>`.
  - **2) Control de interacción (`Vitest + MSW`):** monta los `Picker` remotos (`CatalogFieldSourceInput`, `CatalogExtraFieldInput`, `ResponseFacetControl`, `FolderFormsDialog`) cerrados con un valor seleccionado (`selectedOptions`), verifica **`0` requests HTTP mientras están cerrados**, los abre con teclado (`{Enter}`) exigiendo **`1` request con `page=1&pageSize=20`**, escribe en el buscador exigiendo **`1` request con `search=…&page=1&pageSize=20`** tras el debounce, y acciona «Mostrar más» exigiendo **`1` request con `page=2&pageSize=20`**.
  - **Control positivo:** un `Picker` con `const [open, setOpen] = useState(false)`, `enabled: open`, `pageSize: 20` y `onLoadMore={() => void query.fetchNextPage()}` pasa el AST con `0` violaciones y cumple `0 → 1 → 1 → 1` requests en MSW.
  - **Control negativo:** un snippet en memoria `useEffect(() => { if (list.hasNextPage) void list.fetchNextPage(); }, [list]);` o `<Picker loading={list.isLoading || list.hasNextPage} />` devuelve `[{ rule: "eager-infinite-pagination" }, { rule: "unbounded-picker-loading" }]`, y un hook remoto sin `enabled: open` falla el assert de `0` requests cerrado en MSW.

---

### R6 · Persistencia `async`, token hasta EF y archivos por stream

- **Regla:** En código productivo están prohibidas las llamadas síncronas a la base y copiar archivos o exportaciones grandes enteras a memoria antes de validar, y el `CancellationToken` llega hasta EF Core, Redis y HTTP salvo al confirmar un efecto externo ya ejecutado.
- **Por qué:** Una sola llamada síncrona a PostgreSQL (`ExecuteSql`, `Queryable.Count`) bajo contención bloquea hilos del ThreadPool de Kestrel sin poder cancelar aunque el navegador haya cortado; omitir el `CancellationToken` sigue consumiendo CPU y conexiones por pedidos abandonados; y copiar 100 MiB de `IFormFile` a `byte[]` antes de autenticar/deduplicar o armar un `XLWorkbook` de 100.000 filas en memoria satura el Large Object Heap con pocas peticiones simultáneas.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 6).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga`, `Locks`, `Colas transaccionales` y `Archivos privados`; más [`.editorconfig`](../../.editorconfig) (`CA2016` y `CA1849` en `warning`, que rompen el build con `TreatWarningsAsErrors`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md) y [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md), sección `Archivos, imágenes y audio` (videos reproducidos por streaming HTTP `206 Partial Content` sin descargar hasta 100 MiB enteros vía `api.blob` a RAM).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `AGENTS.md` (raíz, en `Otras reglas fijas`), `src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AGENTS.md`, `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/shared/api/AGENTS.md`, `src/features/helpdesk/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md`):**
  - **Top 5** (`AdvisoryLockExtensions.AcquireAdvisoryLocks` ejecutando `dbContext.Database.ExecuteSql` síncrono y sin `CancellationToken`, y `DurableMessageStore.TryEnqueue` llamándolo junto con `dbContext.Set<QueuedDelivery>().Count(...)` síncrono dentro de transacciones `async` de requests HTTP).
  - **Top 4** (`FormExportService` + `ClosedXmlFormWorkbookWriter` armando el libro completo de 10.000 respuestas en RAM + `MemoryStream.ToArray()`).
  - **Top 7 y Sección 3.7.2** (`FormEntriesController` / `FormEntryRequestMapping` y `HelpdeskRequestsController` copiando hasta 25–100 MiB de `IFormFile` a `byte[]` en LOH antes de validar permisos, vigencia o replay de `RequestId`, y subiendo blobs antes de validar campos; `RequestConversation.tsx` descargando videos de hasta 100 MiB enteros a un `Blob` en memoria anulando `206 Partial Content`).
  - **Sección 3.8.3** (doble subida y doble DOM `ClosedXML` en `CatalogImportDialog`) y **Sección 4.3 / 3.12.2** (`MessageOutbox.SaveAsync` sin propagar `CancellationToken` y `CancelAfter` del reloj del sistema en `LlmHttpTransport`/`GooglePlacesClient`).
- **Test que la hace cumplir (`CA2016` + `CA1849` en `.editorconfig` + `AsyncPersistenceAndStreamingTests` en `ArchitectureTests`):**
  - **1) Analizadores en `.editorconfig`:**
    ```ini
    # CA2016 y CA1849: el CancellationToken llega hasta EF, Redis y HTTP, y un método async no bloquea sincrónicamente.
    dotnet_diagnostic.CA2016.severity = warning
    dotnet_diagnostic.CA1849.severity = warning
    ```
    Con `TreatWarningsAsErrors=true`, omitir el `CancellationToken` o llamar un método síncrono existiendo su par `*Async` rompe el build. Los cierres post-efecto externo e invalidaciones post-commit pasan explícitamente su token (`closingToken` de 10 s o `CancellationToken.None`), cumpliendo `CA2016` sin supresiones.
  - **2) `ArchitectureTests/AsyncPersistenceAndStreamingTests.cs` (Mono.Cecil sobre `Application`, `Infrastructure` y `Api`):** cubre también helpers sincrónicos invocados desde código `async` (donde `CA1849` no actúa):
    - Prohíbe llamadas a métodos síncronos de EF/ADO.NET (`ExecuteSql`, `ExecuteSqlRaw`, `SaveChanges`, `BeginTransaction`, `CommitTransaction`, `RollbackTransaction`, `DbSet<T>.Find`), operadores síncronos de `System.Linq.Queryable` (`Count`, `LongCount`, `Any`, `All`, `First*`, `Single*`, `Min`, `Max`, `Sum`, `Average`), `Enumerable.ToList`/`ToArray` sobre `IQueryable<T>`, y bloqueos de `Task` (`Wait`, `get_Result`, `TaskAwaiter.GetResult`).
    - Prohíbe en `Api` que un tipo que usa `IFormFile` llame a `MemoryStream.ToArray()`.
  - **Control positivo:** un repositorio/cola que usa `ExecuteSqlAsync(..., cancellationToken)` y `CountAsync(cancellationToken)` y un controller multipart que pasa `Stream` sin `MemoryStream.ToArray()` compilan sin `CA2016`/`CA1849` y pasan `AsyncPersistenceAndStreamingTests`.
  - **Control negativo:** (a) `db.Users.CountAsync()` sin pasar el `CancellationToken` del método rompe el build con `CA2016`; (b) tres tipos de control en `ArchitectureTests` —uno que llama `RelationalDatabaseFacadeExtensions.ExecuteSql`, otro que llama `Queryable.Count(IQueryable<T>)` en un método sincrónico y un controller de control que copia `IFormFile` a `MemoryStream.ToArray()`— son detectados exactamente en `controlViolations`.

---

### R7 · Lo principal primero y lo secundario aparte

- **Regla:** Cada pantalla pide en paralelo los datos de su vista principal sin cascadas artificiales, posterga secciones, historiales y selectores cerrados hasta que se abren y sólo invalida o limpia las consultas cuyo dato o dueño cambió.
- **Por qué:** Esperar lecturas en serie cuando el identificador o el tamaño por defecto del servidor ya existen, pedir historiales o resúmenes globales al cargar la página 1, borrar cachés con `gcTime: 0` o `removeQueries` al cambiar de ruta o plegar un panel, o apagar campos editables en `isFetching` duplica la latencia percibida, genera tormentas de 15–25 pedidos por montaje/foco e interrumpe lo que la persona escribe.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 7).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Errores del framework, pipeline y JSON` (`UseGlobalRequestLimits` antes de `UseRequestLocalization`) y `Presentación general y precedencia` (el servidor aplica `DefaultPageSize` cuando la primera lectura omite `pageSize`, sin obligar al SPA a esperar `/api/settings/presentation`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), secciones `Listados`, `Rutas y sesión` (`queryClient.clear()` también en `onSessionExpired` y claves con `userId`) y `Rendimiento`; y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), secciones `Estructura de una pantalla` y `Formularios y selección`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Api/AGENTS.md`.
    - Front: `AGENTS.md` (raíz), `src/AGENTS.md`, `src/auth/AGENTS.md`, `src/shared/api/AGENTS.md`, `src/features/AGENTS.md`, `src/test/architecture/AGENTS.md`.
- **Hallazgos que cubre (`2026-12-08-antigravity-consultas-y-carga.md` y `2026-12-08-antigravity-redis.md`):**
  - **Top 2 y 3.5.1** (`CatalogEditorPage` esperando `GET /catalogs/{id}` antes de pedir `/items?page=1`; `FormEditorPage` pidiendo `rules/revisions` y `suggestions/revisions` con historiales cerrados y re-ejecutando `rules/options` y `suggestions/options` tras cada guardado de borrador por incluir `definitionRevision` en la `queryKey`).
  - **Top 3** (miniaturas de respuestas en el chat de WhatsApp con `gcTime: 0` por falta de `PrivateFormFilesScopeProvider`).
  - **Top 7** (`HelpdeskPage` invalidando lista y detalle en `onSettled` de `refresh` aunque no haya cambiado nada).
  - **Top 8 y 3.3.3** (doble `GET /api/users/{id}` en cascada al abrir `UserEditDialog` desde `/datos-de-personas`, `staleTime: 0, gcTime: 0` en `person-attributes`, invalidación de `filter-counts` en cada mutación de usuario, y cascada de 3 pasos en `ProfilePage` con borrador sembrado desde `current-user` viejo).
  - **Top 9 y 3.2.2** (`AiAssistantPage` borrando toda su caché con `removeQueries` al salir, deshabilitando el compositor con `isFetching` en cada foco y dejando `accepted` sin limpiar al terminar el turno; `useAiModels` incluyendo `revision` en `basis`; `setInterval` de 1 s permanente en `useFormComposer`).
  - **Sección 3.1.2, 3.1.3, 3.1.5 y 3.1.6 + `H1` de `redis.md`** (`FormMenuShell` en cascada en todas las rutas, contadores laterales con `gcTime: 0` + desmontaje al plegar el menú, `UseRequestLocalization` antes de `UseGlobalRequestLimits` con `OperationLog` y bypass a Redis/PostgreSQL, `onSessionExpired` sin `queryClient.clear()` y claves sin `userId`), **3.3–3.8** (cascada de listados esperando `/api/settings/presentation`), **3.8.4** (`CountMissingByAttributeAsync` acoplado a cada cambio de página u orden de `/datos-de-personas`) y **3.11.2** (cascada de 2 etapas al abrir `/configuracion/arca`).
- **Test que la hace cumplir (`queryDiscipline.test.ts` en `src/test/architecture` + `screenLoadingWaves.test.tsx` en Vitest/MSW + `GlobalRequestLimitsTests` en `Api.IntegrationTests`):**
  - **1) Control estático AST (`src/test/architecture/queryDiscipline.test.ts`, en `npm run lint`):**
    - Prohíbe `gcTime: 0` fuera de una lista explícita con motivo (archivos binarios revocables sin scope).
    - Prohíbe `.isFetching` en expresiones pasadas a `disabled` de campos editables (`Input`, `Textarea`, `Picker`, `ComposerPrimitive.Input`), exigiendo `isPending` o `mutation.isPending`.
    - Prohíbe `queryClient.removeQueries` en cleanups de desmontaje de páginas (`src/features/**/pages/*.tsx`), reservando la limpieza al cambio de cuenta/permisos (`usePrivateQueryCleanup`, `useSignOut`, `onSessionExpired`).
  - **2) Control de olas y sesión (`Vitest + MSW`):** agrupa los requests MSW por ola al montar `CatalogEditorPage`, `FormEditorPage`, `ProfilePage`, `UserEditDialog` y `AiAssistantPage`, exigiendo que las lecturas principales salgan juntas en la **Ola 1** (sin doble `GET /api/users/{id}` y con `0` llamadas a historiales o paneles cerrados), que un evento `focus` tras completar un turno no apague el compositor ni duplique `turns`, y que `401` → `onSessionExpired` limpie `queryClient`.
  - **3) Orden del pipeline (`Api.IntegrationTests`):** con Redis apagado y el cupo anónimo de `GlobalRequestLimits` agotado (`429`), 50 pedidos sin `Accept-Language` ejecutan **`0` comandos SQL y `0` logs `Handling GetSystemPresentation`**.
  - **Control positivo:** una página que dispara sus lecturas principales en paralelo desde los parámetros de la URL, pasa `enabled: sectionOpen` a secciones secundarias, mantiene `gcTime >= 60_000` y limpia sesión en `onSessionExpired` pasa el AST y el test de Ola 1.
  - **Control negativo:** un snippet `<Input disabled={userQuery.isFetching} />` o `useQuery({ queryKey: ["x"], queryFn, gcTime: 0 })` falla `queryDiscipline.test.ts`, y una página de control que retorna `<FormSkeleton />` antes de montar una segunda query independiente registra 2 olas secuenciales en MSW y falla.

---

### R8 · Locks por recurso y Redis acotado, sin permisos ni datos personales en claro

- **Regla:** Los locks transaccionales se toman por el recurso que cambia sin lecturas pesadas adentro, y `RedisCache` —nunca usado para permisos, sin secretos ni datos personales en claro, con `HMACSHA256` sobre identificadores y entradas de hasta `64 KiB` dentro de los `256 MB`— resuelve ajustes singleton, tickets cifrados y metadatos estables con versión propia y degradación limpia antes de abrir transacciones, locks o almacenamiento externo.
- **Por qué:**
  1. Un advisory lock sin id de recurso (`"forms:definitions"`, `"ai:assistant:budget"`) o un lock tomado para leer un ticket WSAA válido de 12 h serializa operaciones independientes.
  2. Cachear permisos o estado de revocación de `OpenIddictTokens` en Redis violaría la revocación inmediata del [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md) por un ahorro marginal frente a `PermissionService` memorizado por scope.
  3. Guardar datos personales en JSON en claro en Redis (`ArcaRegistryPerson` con nombre y domicilio particular) o hashear CUIT y teléfonos con `SHA-256` sin clave secreta permite revertir todo el padrón activo en milisegundos ante un volcado o captura TCP interna; y dejar entradas de `1 MiB` sin versión propia sobre un contenedor `ca-redis-<cliente>` de `--maxmemory 256mb --maxmemory-policy noeviction` provoca `OOM` que bloquea las leases de envío de WhatsApp o devuelve `500` durante la convivencia de dos revisiones.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 8), alineado con los ADR [0009](../decisions/0009-redis-como-unico-cache-de-datos.md) y [0032](../decisions/0032-sin-redis-la-app-sigue.md).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Una sola forma de guardar` (`Locks`), `Reglas de negocio en Configuración` y `Caché compartido en Redis`; [`docs/guides/agregar-cache.md`](../guides/agregar-cache.md); y el plan/revisión de Redis ([`docs/reviews/2026-12-08-antigravity-redis.md`](2026-12-08-antigravity-redis.md), y `docs/plans/2026-12-08-redis.md` al consolidarse).
  - **Front:** sin regla adicional en el front (transparente al transporte HTTP, que aprovecha `ETag`/`304`).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `AGENTS.md` (raíz, en `Otras reglas fijas › Caché`), `src/ArquitecturaBase.Infrastructure/Caching/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/Arca/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/AGENTS.md`.
- **Hallazgos que cubre:**
  - **De [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md):** **Top 6, Top 1 y Top 2** (`"forms:definitions"` global y lecturas de 10.000 opciones/`ListUsesAsync` adentro del lock), **Top 5** (`DeleteExpiredAsync` dentro de `ClaimNextAsync`), **Top 10** (`ArcaAccessTicketStore.LeaseAsync` tomando lock de escritura aunque el ticket WSAA sea válido y `BrandImageService` tocando Postgres con tracking + Azure Blob antes del `304`), **3.2.3** (`"ai:assistant:budget"` retenido en `3N + 1` consultas), **3.8.3** (`ListUsesAsync` y `DescribeAsync` adentro de locks en importación), **3.11.2** (`PreviewAsync` con tracking) y **3.12.3** (8 singletons/lecturas externas sin `RedisCache`).
  - **De [`2026-12-08-antigravity-redis.md`](2026-12-08-antigravity-redis.md):** **Sección 1.4** (confirmación de NO cachear permisos ni `OpenIddictTokens`), **H2** (`ArcaRegistryCache` dando `500` con Redis caído/`OOM` y culpando a ARCA en timeout), **H3** (nombre y domicilio particular de `ArcaRegistryPerson` en claro en Redis y `SHA-256` sin clave secreta en CUIT y teléfonos de WhatsApp), **H4** (`noeviction` sobre `256 MB` con `MaximumPayloadBytes = 1 MiB` bloqueando leases de WhatsApp ante `OOM`, y `AppHost` sin `--maxmemory 256mb`), **H5** (`RenewAsync` abortando `POST` a Meta al primer fallo transitorio a los 10 s quedando 50 s de lease), **H6** (invalidación post-commit cancelable en 3 comandos no atómicos y lock WSAA antes de mirar Redis en `ArcaRegistryPartySource`), **H8** (claves sin `:v<N>` propio, `JsonException` dando `500` entre dos revisiones y `AsyncLocal` de `ICurrentUser`/`CurrentUICulture` filtrado a la fábrica), **H9** (singletons, WSAA, marca `304`, Meta Usage, modelos IA con `Keep` y clasificación Jira) y **H10/H12** (espera de 30 s en `whatsapp-access` y cooldown sin haber llamado a Meta).
- **Tests que la hacen cumplir (`ResourceLockKeyTests` y `CacheBoundaryTests` ampliado en `ArchitectureTests` + `IndependentResourceConcurrencyTests`, `CachedSingletonAndConditionalGetTests` y `RedisFailureTests` en `Api.IntegrationTests`):**
  - **1) `ArchitectureTests/ResourceLockKeyTests.cs`:** verifica que toda clave en `AdvisoryLockKeys` y `*AdvisoryLockKeys` de módulos se construya con un método parametrizado por el id del recurso, salvo el diccionario cerrado `GlobalInvariantLocks` con motivo obligatorio (`seed:database`, `users:admins`).
  - **2) `ArchitectureTests/CacheBoundaryTests.cs` (ampliación de privacidad, HMAC, permisos y memoria):**
    - Ningún `TReader` usado en `RedisCache.GetOrCreateInOwnScopeAsync` puede depender (directa o transitivamente) de `IPermissionService`, `IPermissionReader`, `ICurrentUser`, `IRequestInfo` o `IHttpContextAccessor` (impide cachear permisos o contaminar claves compartidas con estado `AsyncLocal` del usuario/cultura).
    - Ningún `TValue` cacheado puede tener propiedades en claro de secretos o datos personales (`Password`, `ApiKey`, `PrivateKey`, `Token`, `Sign`, `Email`, `Phone*`, `Street`, `Domicile`, `FirstName`, `LastName`, `FullName` — exige sobres cifrados como `ProtectedCredentials` o `ProtectedArcaRegistryPerson`), y ningún adaptador de caché o coordinador Redis (`*Cache*`, `*DispatchCoordinator*`) puede invocar `SHA256.HashData` o `SHA256.Create` (debe usar `HMACSHA256` con secreto de la instalación).
    - Toda `RedisCacheKey` de datos exige sufijo `:v<N>`, `RedisCacheOptions.MaximumPayloadBytes` por defecto es `<= 65_536` (`64 KiB`), y toda llamada a `I*Cache.InvalidateAsync` posterior a `ExecuteInTransactionAsync` pasa `CancellationToken.None`.
  - **3) `Api.IntegrationTests` (concurrencia, ausencia de PII en bytes crudos y degradación en `OOM`/caída):**
    - `IndependentResourceConcurrencyTests`: con el lock de escritura del Formulario A retenido en otra conexión PostgreSQL, `POST /api/forms/entries/{formB}` completa en `< 500 ms`.
    - `CachedSingletonAndConditionalGetTests`: con Redis caliente, `GET /api/settings/brand/logo` con `If-None-Match` actual responde `304` con `0` SQL y `0` `OpenReadAsync`; `ArcaAccessTicketProvider` y `ArcaRegistryPartySource` ejecutan `0` `pg_advisory_xact_lock`; y al inspeccionar con `IConnectionMultiplexer` las claves (`SCAN`) y bytes crudos (`StringGetAsync`) tras consultar a Juana Pérez (`San Martín 10`), ni `"Juana"`, ni `"San Martín"`, ni la CUIT ni su `SHA-256` sin clave aparecen en Redis.
    - `RedisFailureTests`: con un contenedor `redis:8.6` en `--maxmemory 2mb --maxmemory-policy noeviction` lleno hasta `OOM`, pausado o apagado, y ante un valor JSON escrito por otra versión, ajustes, `ArcaRegistryCache` y el envío por `WhatsAppDispatchCoordinator` degradan sin responder `500` ni frenar códigos de ingreso.
  - **Control positivo:** un lock parametrizado `UserInvitation(Guid userId)` y un adaptador de caché con clave `"control:settings:v1"`, sobre cifrado `ProtectedControlPayload(string Ciphertext)`, hash `HMACSHA256`, `64 KiB` de tope, invalidación con `CancellationToken.None` y lector sin `IPermissionReader`/`ICurrentUser` pasan `ResourceLockKeyTests` y `CacheBoundaryTests`.
  - **Control negativo:** cinco clases de control en `ArchitectureTests` —(a) constante `"forms:definitions"` fuera de `GlobalInvariantLocks`, (b) fábrica que inyecta `IPermissionReader` o `ICurrentUser`, (c) DTO cacheado con `string Street` o `string Token` en claro, (d) adaptador que llama `SHA256.HashData`, y (e) clave `"settings:system"` sin `:v<N>`— fallan determinísticamente en `controlViolations`.

---

### R9 · Una pantalla no pregunta por las dudas; quien tiene la novedad avisa

- **Regla:** Ninguna pantalla pregunta al servidor con un reloj fijo por si algo cambió: quien confirma un cambio publica después del commit un aviso mínimo (`type` e `id`, sin datos) por una única conexión SSE autenticada, y la pantalla relee sólo la consulta alcanzada.
- **Por qué:** Aunque Wolverine y Hangfire ([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md)) dejaron los workers en reposo, 8 consultas con `refetchInterval` y 6 bucles imperativos (`setInterval` y `while/for + setTimeout`) siguen golpeando la API cada 1,5 a 5 s desde las pestañas abiertas (24 req/min por operador sólo en el chat de WhatsApp, revalidando token, permisos y consultas SQL sin que haya entrado ni salido nada), impidiendo que la Api y PostgreSQL descansen y demorando hasta 5 s lo que puede verse apenas confirma el commit.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md` (diseño completo en [`2026-12-08-antigravity-avisos-en-vivo.md`](2026-12-08-antigravity-avisos-en-vivo.md), `AB-305`, cortes `LV1` a `LV5`).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Borde HTTP` (`GET /api/live-notices` con `TypedResults.ServerSentEvents`, admisión previa con `ProblemDetails` y sin `ResponseCompression`), `Errores del framework, pipeline y JSON` (`[LongLivedStream]` fuera del `ConcurrencyLimiter` de pedidos cortos, cupo propio de 5 por cuenta con `event: replaced` y cierre inmediato con `ApplicationStopping`) y `Una sola forma de guardar` (`ILiveNoticeOutbox` liberado después del commit y descartado en rollback; tipos aportados por cada módulo vía `ILiveNoticeTypeSource` respetando [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md)).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), secciones `Reglas` y `Rendimiento` (`shared/api/liveNotices.ts` con `fetch` + `ReadableStream` y Bearer en memoria, diferido con pestaña `hidden`, invalidación única de consultas activas al reconectar y prohibición de `refetchInterval` y bucles HTTP con `setInterval`/`setTimeout`), y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md) (`Historial de mensajes` e `Inicio con consultas asistidas`).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Api/Controllers/AGENTS.md`, `src/ArquitecturaBase.Application/Interfaces/Channels/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md` y las guías `Services/AGENTS.md` de `WhatsApp`, `Helpdesk`, `ArtificialIntelligence`, `Arca` y `BusinessForms`.
    - Front: `AGENTS.md` (raíz), `src/shared/api/AGENTS.md`, `src/test/architecture/AGENTS.md` y las guías de `whatsapp/hooks`, `helpdesk`, `artificial-intelligence`, `arca` y `business-forms/hooks`.
- **Hallazgos que cubre:**
  - **De [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md):** **Top 3 y Sección 3.9.1** (sondeo permanente cada 5 s de bandeja + conversación en `WhatsAppChatPage.tsx` y `useChatThread.ts`), **Top 7 / Sección 3.10** (sondeo cada 2 s de lista y detalle en Soporte mientras `sending === true`, eliminando además el motivo de la espera de 5 s del alta), **Sección 3.2** (sondeo cada ~2 s de turnos, dictado de audio y documentos en Inicio), **Sección 3.5** (sondeo de publicación), **Sección 3.9** (sondeo cada 1,5 s en «Probar» del agente de WhatsApp y cada 5 s en sugerencia Manual) y **Sección 3.11** (sondeo cada 2 s del robot de ARCA).
  - **De [`2026-12-08-antigravity-avisos-en-vivo.md`](2026-12-08-antigravity-avisos-en-vivo.md):** la totalidad de los **14 puntos de sondeo HTTP** del front (las **8** consultas de TanStack Query con `refetchInterval` y los **6** hooks con bucles imperativos `setInterval` o `for/while + setTimeout`).
- **Tests que la hacen cumplir (`noPollingQueries.test.ts` en `src/test/architecture` + `LiveNoticeBoundaryTests` en `ArchitectureTests` + `LiveNoticesEndpointsTests` en `Api.IntegrationTests`):**
  - **1) Front — `src/test/architecture/noPollingQueries.test.ts` (corre en `npm run lint` y `npm run test`):**
    - Inspecciona con el AST de TypeScript (`ts.createSourceFile`) todos los `.ts` y `.tsx` de `src/` fuera de `src/test/`:
      - Falla si cualquier objeto de opciones pasado a `useQuery`, `useInfiniteQuery`, `queryOptions` o `setQueryDefaults` declara `refetchInterval` o `refetchIntervalInBackground` fuera de `ALLOWED_POLLING_FILES` (lista transitoria que falla si conserva un archivo ya migrado y queda vacía en `LV5`).
      - Falla si un `setInterval` o un bucle `for`/`while` con demora invoca métodos de `api.*` o módulos `*/api/*` para sondear estado.
    - **Control positivo:** prueba el inspector contra snippets en memoria que deben pasar: relojes visuales locales sin llamadas HTTP (`setInterval(() => setNow(Date.now()), 1000)`, `useCountdown`) y consultas normales (`useQuery({ queryKey: k, queryFn: f })`).
    - **Control negativo:** prueba el inspector contra snippets en memoria que deben fallar: `useQuery({ queryKey: k, queryFn: f, refetchInterval: 2000 })`, `refetchInterval: q => 5000`, `setInterval(() => void fetchStatus(), 2000)` y `while (pending) { await wait(2000); await api.get("/api/x"); }`.
  - **2) Back — `LiveNoticeBoundaryTests` (`ArchitectureTests`) y `LiveNoticesEndpointsTests` (`Api.IntegrationTests`):**
    - En IL (`CallSites`): sólo `UnitOfWork` llama a `LiveNoticeOutbox.Release` y `Discard`, nadie publica directo al hub salteando `ILiveNoticeOutbox`, `LiveNotice` sólo tiene `(Type, Id, Audience)` sin propiedades de texto libre ni DTOs de negocio, y cada `Type` emitido existe en `ILiveNoticeCatalog`. En integración: el evento `notice` sale tras `CommitAsync`, nunca ante `Result.Failure` ni fallo de commit (`FailingCommitUnitOfWork`), y respeta permisos efectivos y audiencia privada (`OnlyUsers` / `UsersOrPermission`).
    - **Control positivo:** un servicio de control que invoca `ILiveNoticeOutbox.Publish(new LiveNotice("whatsapp.chat", id, LiveNoticeAudience.Permitted()))` dentro de `ExecuteInTransactionAsync` pasa `LiveNoticeBoundaryTests` y entrega el frame SSE al confirmar.
    - **Control negativo:** una clase de control que llama directo al hub o agrega `string Payload` a un aviso falla `LiveNoticeBoundaryTests`, y una transacción revertida o un usuario ajeno a `OnlyUsers` recibe `0` avisos en `LiveNoticesEndpointsTests`.

---

### R10 · Verificación de cierre sobre lo commiteado, sin archivos sueltos

- **Regla:** Un corte se da por terminado sólo después de correr sus verificaciones sobre el árbol ya commiteado, sin cambios pendientes ni archivos sin seguimiento no ignorados que alteren lo que ven el compilador o los tests.
- **Por qué:** Es la lección directa de **`V1`** ([`2026-12-08-antigravity-verificacion-mw4-a-mw7.md`](2026-12-08-antigravity-verificacion-mw4-a-mw7.md)): en MW7 se corrió `ArchitectureTests` *antes* de hacer `git add`/`git commit`; como `HelpdeskRemovalGuideTests` enumeraba los archivos del repositorio con `git ls-files -z`, los archivos nuevos todavía estaban sin seguimiento (`??`), el test los ignoró y dio verde, y apenas se commitearon en `ea45da06` `main` quedó en rojo. A la inversa, un archivo `??` suelto que MSBuild o Vitest sí compilan puede hacer pasar localmente un test que falla en un checkout limpio de CI, o mezclar archivos de otra sesión en el mismo checkout.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md` (decisión 9; complementa la verificación por paso del [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
  - **Guía canónica principal:** [`docs/guides/validar-un-cambio.md`](../guides/validar-un-cambio.md), sección `## Verificación y cierre` (y ítem en `### Antes de cerrar: lo que más se repite en las revisiones`), más [`harnesses/carril/README.md`](../../harnesses/carril/README.md).
  - **Backend y Front:** [`docs/architecture/backend.md`](../architecture/backend.md) (`Revisión y validación de cada cambio` / `Tests: arquitectura y arnés`) y [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md) (`Forma de trabajo`).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `AGENTS.md` (raíz, en `Forma de trabajo`), `tests/AGENTS.md`, `tests/ArquitecturaBase.ArchitectureTests/AGENTS.md`, `harnesses/AGENTS.md`.
    - Front: `AGENTS.md` (raíz, en `Reglas generales`), `src/test/architecture/AGENTS.md`.
- **Hallazgos que cubre:**
  - **`V1` de [`2026-12-08-antigravity-verificacion-mw4-a-mw7.md`](2026-12-08-antigravity-verificacion-mw4-a-mw7.md)** (`HelpdeskRemovalGuideTests.The_final_search_finds_only_files_the_guide_tells_to_edit` roto en `main` tras `ea45da06` porque `git ls-files -z` no vio `WolverineHealthTests.cs` mientras era untracked `??`, más la interferencia de archivos `??` no commiteados observada en el checkout compartido).
- **Test y paso del carril que la hacen cumplir (doble barrera, ambas con control positivo y negativo):**
  - **1) En los tests que inspeccionan fuentes con Git (`HelpdeskRemovalGuideTests` y detectores de archivos en `ArchitectureTests` / `src/test/architecture`):**
    - Reemplazar `git ls-files -z` por **`git ls-files -z --cached --others --exclude-standard`**, que lista tanto los archivos versionados como los archivos nuevos sin seguimiento (`??`) que no estén excluidos por `.gitignore`, manteniendo afuera `.artifacts/`, `.test-artifacts/`, `wwwroot/`, `bin/`, `obj/` y `node_modules/`. Así ningún archivo nuevo escapa de las reglas de arquitectura antes del `git add`.
    - **Control positivo:** escribir temporalmente un archivo con referencias a `Modules.Helpdesk` dentro de una carpeta ignorada por `.gitignore` (`.artifacts/publish` o `.test-artifacts`) sigue siendo ignorado por `SourceFiles()`, y un archivo válido pasa en verde.
    - **Control negativo:** en un repositorio Git temporal (o carpeta rastreada de prueba), crear un archivo `.cs` **nuevo sin `git add` (`??`, no ignorado)** que contenga una referencia no documentada a `Helpdesk` o `Arca` **es incluido por `git ls-files -z --cached --others --exclude-standard` y hace fallar el test** antes del commit.
  - **2) Paso de guarda en el carril (`harnesses/carril/carril.ps1 -VerifyCommitted` + `harnesses/carril/tests/verify-committed.test.mjs`):**
    - Agregar en `carril.ps1` la opción **`-VerifyCommitted`** (con `-Paths <rutas>` opcional para acotar al alcance del ticket cuando otra sesión edita otra área del mismo checkout, y sobre todo el árbol en el cierre de corte solitario y en la corrida diaria completa):
      - Verifica con `git status --porcelain=v1 --untracked-files=normal` **antes y después** del comando que no existan cambios sin commitear (`M`, `A`, `D`, `R`) ni archivos sin seguimiento no ignorados (`??`) en el alcance verificado, e imprime el hash `HEAD` exacto sobre el que corrió la suite. Si encuentra cualquier entrada sucia o `??`, devuelve **`exit 126`** y lista las rutas fuera de `HEAD`, impidiendo dar el corte por cerrado con una corrida previa al commit.
    - **Control positivo (`verify-committed.test.mjs`):** sobre un repo Git temporal con todos sus archivos commiteados en `HEAD` y salidas ignoradas en `.artifacts/`, `carril.ps1 -VerifyCommitted -- node -e "process.exit(0)"` termina con `exit 0` e informa `verified HEAD <sha>`.
    - **Control negativo (`verify-committed.test.mjs`):** en el mismo repo Git temporal, dejar un archivo nuevo `?? NuevoTest.cs` sin seguimiento o una modificación sin commitear hace que `carril.ps1 -VerifyCommitted -- node -e "process.exit(0)"` falle con `exit 126` señalando `?? NuevoTest.cs`.

---

## 3. Borrador de los ADR (incluidos en este informe)

> **Coordinación de números en [`docs/decisions/README.md`](../decisions/README.md):**
> - El **`ADR 0043`** quedó asignado por el titular a **Avisos en vivo por SSE y pantallas sin sondeo por las dudas (`AB-305`)**, cuyo borrador completo ya está en [`2026-12-08-antigravity-avisos-en-vivo.md` §3.1](2026-12-08-antigravity-avisos-en-vivo.md) (regla **R9**).
> - El ADR transversal para las reglas **R1–R8 y R10** toma por lo tanto el número **`0044`** (o el siguiente correlativo libre al momento de aceptarse), sumando en `docs/decisions/README.md`:
>
> `| [0043](0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) | Avisos en vivo por SSE y pantallas sin sondeo por las dudas | Propuesta, 2026-12-08 |`
> `| [0044](0044-presupuesto-de-consultas-carga-redis-y-cierre.md) | Presupuesto de consultas, índices, desplegables, async, Redis seguro y cierre sobre HEAD | Propuesta, 2026-12-08 |`

```markdown
# ADR 0044: presupuesto de consultas, índices, desplegables, async, Redis seguro y cierre sobre HEAD

## Estado

**Propuesta**, 2026-12-08. Surge de las revisiones de [consultas y carga](../reviews/2026-12-08-antigravity-consultas-y-carga.md), [Redis](../reviews/2026-12-08-antigravity-redis.md) y [MW4 a MW7](../reviews/2026-12-08-antigravity-verificacion-mw4-a-mw7.md). Se articula con el [ADR 0043](0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) (avisos en vivo por SSE sin sondeo) y complementa los ADR [0001](0001-transaccion-explicita-por-caso-de-uso.md), [0008](0008-nombres-de-repositorios-y-lectores.md), [0009](0009-redis-como-unico-cache-de-datos.md), [0018](0018-robustez-proporcional-al-efecto.md), [0032](0032-sin-redis-la-app-sigue.md) y [0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md).

## Contexto

Con datos chicos de desarrollo pasaron las suites funcionales patrones que degradan bajo volumen real o en despliegues:
1. filtros, uniones y órdenes sin índice o que omiten la columna líder o el filtro parcial del índice;
2. bucles N+1 de consultas SQL, `SaveChanges` con savepoints y pedidos HTTP por pregunta, permiso, recibo o tarjeta;
3. lecturas que abren recursivamente el JSONB de tablas enteras o cargan catálogos de 10.000 opciones en memoria C# para mostrar 20 filas;
4. diagnósticos pesados, conteos que la UI no muestra (FO1-A) y llamadas en vivo a Meta, Jira u OpenAI/Anthropic en montajes, foco o clics de fila;
5. desplegables (`Picker`) que consultan cerrados o encadenan todas las páginas en un `useEffect`, y pantallas con cascadas o `gcTime: 0` / `removeQueries`;
6. llamadas SQL/LINQ síncronas en flujos `async`, omisiones de `CancellationToken` y copias de `IFormFile` o libros Excel enteros a RAM antes de validar;
7. locks globales (`"forms:definitions"`, `"ai:assistant:budget"`), singletons y tickets vigentes que saltean Redis o abren Blob antes de `304`, datos personales de ARCA en claro en Redis, hashes `SHA-256` sin clave secreta y entradas de hasta `1 MiB` sobre `256 MB` (`noeviction`);
8. tests corridos antes de `git add` que ignoraron archivos nuevos sin seguimiento (`git ls-files`) y dejaron `main` roto tras el commit (`V1`).

## Decisión

1. **Índices y viajes constantes:** toda consulta sobre una tabla que crece entra por un índice compatible (`EXPLAIN` sin `Seq Scan` con `enable_seqscan = off`), ejecuta la misma cantidad de comandos SQL, guardados y pedidos HTTP con 2 elementos que con 25 y nunca recorre el JSON de todas las filas ni carga tablas/catálogos enteros en memoria para servir una página; las relaciones que consulta un listado se mantienen indexadas al escribir.
2. **A pedido y de a 20:** diagnósticos costosos, agregaciones no mostradas y proveedores externos corren a pedido o en segundo plano; todo `Picker` sobre datos que crecen busca en el servidor recién al abrirse, de a 20 opciones y sin encadenar páginas automáticamente.
3. **`async`, cancelación y streaming:** sin SQL ni LINQ síncrono contra EF, con `CA2016` y `CA1849` como errores de compilación y subidas/exportaciones grandes procesadas por stream después de validar; cada pantalla carga en paralelo lo principal, difiere lo cerrado y sólo invalida lo que cambió.
4. **Locks por recurso y política estricta de Redis:** los locks llevan el id del recurso salvo invariantes globales declaradas, sin lecturas masivas adentro. Los permisos siguen sin cachearse en Redis (ADR 0032). En `RedisCache` nunca entran secretos ni datos personales en claro (los payloads con PII o tickets viajan cifrados), los identificadores sensibles en claves usan `HMACSHA256` con secreto de la instalación, cada clave lleva su versión `:v<N>`, el tope por entrada baja a `64 KiB` dentro del presupuesto de `256 MB` y todo consumidor degrada limpiamente ante `RedisCache.IsUnavailable` (`OOM`, pausa o caída).
5. **Cierre sobre lo commiteado:** los tests que enumeran fuentes incluyen `--others --exclude-standard`, y ningún corte se da por terminado sin correr su verificación en el carril con el árbol commiteado en `HEAD` (`carril.ps1 -VerifyCommitted`).

## Consecuencias

- Las referencias de catálogos se mantienen al escribir en una tabla indexada; selectores y opciones de filtro pasan a lecturas livianas paginadas de a 20, desacopladas de mutaciones ajenas.
- `ArcaRegistryCache` cifra su payload, `ArcaRegistryCache` y `WhatsAppDispatchCoordinator` usan `HMACSHA256` y degradan sin `500` ni bloqueo si Redis cae o se llena, y los singletons de configuración usan `RedisCache` con invalidación post-commit (`CancellationToken.None`) y caída a PostgreSQL.
- `ArchitectureTests`, `.editorconfig`, `Api.IntegrationTests`, `src/test/architecture` + MSW y `carril.ps1 -VerifyCommitted` hacen cumplir cada regla con controles positivos y negativos.

## Alternativas descartadas

- **Cachear permisos o tokens de OpenIddict en Redis:** atrasa hasta el TTL la revocación de accesos o sesiones frente a una sola lectura indexada memorizada por scope (ADR 0032).
- **Subir la RAM de Redis sin acotar payloads ni cifrar PII:** encarece cada instalación por cliente y no evita `OOM` ante colecciones sin tope ni exposición de domicilios particulares en claro.
- **Correr benchmarks pesados con millones de filas en cada tarea:** contradice el ADR 0018; `EXPLAIN` con `enable_seqscan = off`, el invariante `N = 2` vs. `N = 25` y los detectores de IL/AST atrapan el desvío en milisegundos.
```

---

## 4. Borrador de filas para `docs/architecture/premisas-de-la-plantilla.md`

Se proponen **tres filas nuevas** (consultas/persistencia/locks, avisos en vivo/carga del front y actualización de las dos filas existentes de Redis —fila 28— y verificación de cierre —fila 40/final—) en la tabla `## Decisiones que se conservan al desarrollar` de [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md):

| Premisa | Fuente completa y evidencia que la protege |
| --- | --- |
| Toda consulta, unión u orden sobre una tabla que crece entra por un índice compatible, ejecuta una cantidad constante de comandos SQL y guardados sin importar cuántas filas procesa y nunca recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces que muestra un listado se mantienen indexados al escribir. La persistencia es 100 % `async` con `CancellationToken` hasta EF, Redis y HTTP (`CA2016`, `CA1849`), archivos y exportaciones grandes por stream después de validar y locks acotados al recurso sin lecturas masivas adentro. | [Presupuesto de consultas, índices y carga](backend.md#presupuesto-de-consultas-índices-y-carga), [locks](backend.md#locks), [ADR 0044](../decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md), `.editorconfig` (`CA2016`, `CA1849`), `AsyncPersistenceAndStreamingTests`, `BoundedReaderQueryTests`, `ResourceLockKeyTests`, `QueryIndexPlanTests`, `ConstantQueryCountTests`, `RowReadBudgetTests` e `IndependentResourceConcurrencyTests`. |
| Cada pantalla carga primero y en paralelo los datos de su vista principal (el servidor aplica el tamaño general si la URL lo omite), difiere paneles, historiales y diagnósticos hasta que se abren y nunca pide conteos que no muestra ni llama a proveedores externos en montaje o foco. Todo `Picker` de datos que crecen busca en el servidor recién al abrirse, de a 20 opciones y sin encadenar páginas automáticamente; las cachés sólo se invalidan cuando cambia su dato y se limpian al cambiar o vencer la sesión, sin apagar campos editables en refetches de fondo. | [Arquitectura del front](../../../ArquitecturaBaseFront/docs/architecture.md#rendimiento), [premisas de pantallas](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md#filtros-y-búsqueda), [piezas compartidas](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md#elegir-de-una-lista), [ADR 0044](../decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md), `BackgroundPollingTests`, `NoExternalCallsOnScreenReadTests`, `pickerPagination.test.ts`, `queryDiscipline.test.ts`, `pickerRemoteLoading.test.tsx`, `screenLoadingWaves.test.tsx` y `onDemandActions.test.tsx`. |
| Ninguna pantalla sondea al servidor por las dudas: los cambios confirmados emiten un aviso mínimo (`type` e `id`, sin datos) por una única conexión SSE autenticada (`GET /api/live-notices`, `TypedResults.ServerSentEvents` leído con `fetch` y Bearer en memoria), recién después del commit y filtrado por módulo habilitado, permisos efectivos y audiencia privada. La pantalla invalida sólo la consulta alcanzada y relee una vez al reconectar. | [ADR 0043](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md), [Borde HTTP y avisos en vivo](backend.md#borde-http), [Transporte del front](../../../ArquitecturaBaseFront/docs/architecture.md#reglas), `LiveNoticeBoundaryTests`, `LiveNoticesEndpointsTests` y `noPollingQueries.test.ts` en `src/test/architecture`. |
| *(Ampliación propuesta de la fila vigente de Redis, fila 28):* Redis directo es el único caché compartido de datos; fábrica en scope propio sin estado ambiente (`AsyncLocal`), clave con versión `:v<N>`, TTL definido, entradas de hasta `64 KiB` dentro del presupuesto de `256 MB` e invalidación atómica después del commit con `CancellationToken.None`. Los permisos no se cachean; en Redis nunca van secretos ni datos personales en claro, todo identificador sensible en claves usa `HMACSHA256` con secreto de la instalación, y sin Redis (o con `OOM`) la app sigue con `/health` en Degraded y degradación limpia al origen antes de abrir locks o blobs. | [Caché](backend.md#caché-compartido-en-redis), [ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md), [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md), [ADR 0044](../decisions/0044-presupuesto-de-consultas-carga-redis-y-cierre.md), [agregar caché](../guides/agregar-cache.md), `CacheBoundaryTests`, `CachedSingletonAndConditionalGetTests`, `RedisFailureTests` y pruebas con dos hosts y Redis real. |
| *(Ampliación propuesta de la fila vigente de cierre, fila 40/final):* Un corte se da por terminado sólo con sus checks corridos sobre lo ya commiteado en `HEAD`, sin archivos sin seguimiento no ignorados ni cambios pendientes que alteren el resultado (`carril.ps1 -VerifyCommitted`). El cierre diario requiere build limpio y suites completas de ambos repositorios con Docker; si se inició Aspire, se detiene al terminar. | [Validar un cambio](../guides/validar-un-cambio.md#verificación-y-cierre), [carril](../../harnesses/carril/README.md), [checks del backend](../../AGENTS.md#forma-de-trabajo), [checks del front](../../../ArquitecturaBaseFront/AGENTS.md#reglas-generales), `HelpdeskRemovalGuideTests` (`--others --exclude-standard`) y `verify-committed.test.mjs`. |

---

## 5. Premisas y reglas actuales que chocan o entran en tensión con esta propuesta

Antes de aplicar las diez reglas, el titular debe decidir sobre **diez puntos donde las reglas o contratos vigentes piden o convalidan lo que hoy provoca el problema**:

### 5.1. «Los permisos no se cachean y sin Redis la app sigue» (ratificado e integrado en R8)
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 28), [`ADR 0032`](../decisions/0032-sin-redis-la-app-sigue.md) y [`backend.md`](../architecture/backend.md) (`Permisos` y `Caché compartido en Redis`).
- **Tensión y alineación:** **R8 conserva intacta la regla de que ni los permisos ni `OpenIddictTokens` se cachean en Redis** (evaluado también en [`2026-12-08-antigravity-redis.md` §1.4](2026-12-08-antigravity-redis.md): `PermissionService` ya resuelve los permisos con 1 consulta indexada memorizada por scope). En cambio, choca con la frase actual de `backend.md:151` y `agregar-cache.md:43` que acepta que **WhatsApp y la consulta cacheada de ARCA fallen cuando Redis no está**: bajo R8 y la revisión de Redis (`H2`, `H4`), tanto los singletons nuevos como `ArcaRegistryCache` y `WhatsAppDispatchCoordinator` deben atrapar `RedisCache.IsUnavailable` (incluido `OOM`) y degradar a lectura directa o coordinación local en modo `Solo`, cumpliendo «sin Redis la app sigue» en toda la aplicación.

### 5.2. «Una regla de negocio ajustable… se lee de la base en cada uso»
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 20), [`backend.md:134`](../architecture/backend.md) (*«Se lee de la base en cada uso o en cada corrida, no al arrancar»*) y [`formularios.md:1751`](../features/formularios.md) (*«cinco números que cada uso lee de la base»*).
- **Con qué choca:** con **R8**. Se escribió para impedir congelar ajustes al arrancar el proceso, pero tomada al pie de la letra dejó a `WhatsAppSettings`, `BusinessFormsSettings`, `HelpdeskSettings`, `AiConnections` y `AiBusinessInformation` leyendo PostgreSQL sin caché en cada pedido público y hasta 3 veces en una misma operación.
- **Ajuste requerido:** precisar en la fila 20 y en `backend.md` que «en cada uso» significa **no fijarlo al iniciar el proceso**, admitiendo lectura por `RedisCache` (TTL 300 s, invalidación post-commit con `CancellationToken.None` y lectura directa a PostgreSQL bajo lock de escritura o si Redis no responde).

### 5.3. Conteos por opción de filtro conservados en el backend e invalidados con el listado pese a FO1-A
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 2: *«facetas históricas»*), [`administracion.md:66-76`](../features/administracion.md) (*«el front no muestra el número… las cantidades siguen en el contrato… Cuesta cuatro consultas de agregación por pedido»*), [`Infrastructure/Persistence/Readers/AGENTS.md:9`](../../src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md), [`formularios.md:912`](../features/formularios.md) y [`ArquitecturaBaseFront/docs/architecture.md:144-145`](../../../ArquitecturaBaseFront/docs/architecture.md).
- **Con qué choca:** con **R4** y **R7**, y contradice la decisión del titular en [`premisas-de-desarrollo.md:108-110`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md) (*«Ningún filtro dice la cantidad de cada opción, 2026-11-22»*).
- **Ajuste requerido:** retirar el cálculo de cantidades en endpoints de opciones de filtro (`/api/users/filter-counts`, `POST .../records/counts`, `GET .../definitions/facets`, `CountChatsAsync`), dejando opciones paginadas con `queryKey` independiente de las mutaciones de filas.

### 5.4. «`GET /api/roles` es el catálogo completo, sin paginar… y sale de una sola proyección en `RoleReader`»
- **Dónde está hoy:** [`administracion.md:47, 116`](../features/administracion.md) y [`ArquitecturaBaseFront/docs/architecture.md:240`](../../../ArquitecturaBaseFront/docs/architecture.md).
- **Con qué choca:** con **R3**, **R4** y **R5**, al acoplar selectores y `PermissionDelegationGuard` a una consulta no paginada que calcula `COUNT(*)` de usuarios y lee todos los claims de todos los roles.
- **Ajuste requerido:** separar el listado administrativo (`/api/roles/paged` y `/api/roles/{id}`) de un selector liviano paginado de a 20 con `search` e `ids` (`{ id, name }`) y de una consulta interna de permisos por nombres de rol sin `UserCount`.

### 5.5. Lock global `forms:definitions` y `deletion` completo por fila en `GET /api/forms/catalogs` (`BC1-A`)
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 3 y línea 147), [`Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md:25`](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md) y [`formularios.md:831, 835-849`](../features/formularios.md) (`BC1-A`, 2026-12-08).
- **Con qué choca:** `forms:definitions` choca con **R8** al poner en fila capturas y ediciones de formularios distintos; y `BC1-A` en `formularios.md:846-848` exige `deletion` con `uses` detallados en **cada fila** de `GET /api/forms/catalogs`, chocando hoy con **R3** y **R4**.
- **Decisión para el titular:** pasar a lock por formulario (`forms:definition:{id}`) y, para `BC1-A`, mantener al escribir la tabla indexada `BusinessFormCatalogReferences` (recomendado: vuelve `deletion` una lectura B-Tree `O(1)` y conserva intacto el tacho apagado con motivo aprobado el 2026-12-08) o mover el chequeo detallado al clic de «Borrar».

### 5.6. `presentationCheck` sobre las 10.000 opciones en cada `GET /api/forms/catalogs/{id}`
- **Dónde está hoy:** [`formularios.md:968`](../features/formularios.md).
- **Con qué choca:** con **R3** y **R4** (obliga a leer y formatear 10.000 opciones + fuentes en cada lectura del detalle, endpoint que además llaman componentes plegados sólo para saber el nombre del catálogo).
- **Ajuste requerido:** persistir el resumen de `presentationCheck` y `valuesCount` al guardar/importar el catálogo y exponer lectura liviana de nombres de catálogos por lote.

### 5.7. Conteo global `missing` acoplado a cada página y orden de `GET /api/forms/person-data`
- **Dónde está hoy:** [`formularios.md:960`](../features/formularios.md).
- **Con qué choca:** con **R3** y **R7** (recalcula `Atributos × Todos los usuarios` en cada cambio de página u orden).
- **Ajuste requerido:** separar `GET /api/forms/person-data/missing?search=…` (sólo para atributos usados) como lectura secundaria cacheada por `search`.

### 5.8. Autoguardado por claim en `RoleManager`, prohibición de `ExecuteDelete` en el núcleo y purga en `ClaimNextAsync`
- **Dónde está hoy:** [`backend.md:100, 111, 160`](../architecture/backend.md) e [`Infrastructure/Persistence/AGENTS.md:9-10`](../../src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md).
- **Con qué choca:** con **R2**, **R3** y **R8** (36+ `SaveChangesAsync`/`SAVEPOINT` al guardar un rol y `ToListAsync` sin tope de blobs vencidos dentro de cada reserva de envío).
- **Ajuste requerido:** escribir `dbContext.RoleClaims` por conjunto en la `UnitOfWork`, habilitar `CoreBulkDeleteOwners` en `TransactionBoundaryTests` sólo para tablas técnicas sin `IAuditable`/`ISoftDeletable` (`QueuedDelivery`, ítems de catálogo nunca usado) y dejar la purga únicamente en `QueuedDeliveriesRetentionJob` (Hangfire).

### 5.9. Espera sondeada de 5 s en el alta de Soporte, `refresh` sincrónico contra Jira y sondeos fijos en pantallas
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 32), [`soporte.md:160-163, 296-306`](../features/soporte.md), [`ADR 0036`](../decisions/0036-soporte-como-modulo-opcional.md) (fase 2), [`BackgroundPollingTests.cs:14-15`](../../tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingTests.cs) (`RequestBoundWaitServices`) y los contratos de sondeo periódico en `whatsapp.md`, `inteligencia-artificial.md` y `formularios.md`.
- **Con qué choca:** con **R4**, **R6**, **R7** y **R9**. Con avisos en vivo por SSE (**R9**, `LV2`), cuando el ticket de Soporte pasa de `sending` a `received` el servidor avisa al instante, por lo que la espera activa de 5 s en el alta (`WaitForTicketAsync`) y el sondeo de 2 s pierden todo sentido; y en `POST /api/helpdesk/refresh`, respetar la ventana de 1 min, mover el sync pesado a Wolverine o informar `{ changed: boolean }` evita tanto los `N + 1` en el hilo HTTP como los 4 requests por clic.

### 5.10. Espera de `/api/settings/presentation` antes de pedir listados, `UseRequestLocalization` delante de `UseGlobalRequestLimits` y TLS documentado vs. desplegado en Redis
- **Dónde está hoy:** [`ArquitecturaBaseFront/docs/architecture.md:239`](../../../ArquitecturaBaseFront/docs/architecture.md), [`backend.md:76, 152, 263`](../architecture/backend.md), [`despliegue.md:124, 171`](../guides/despliegue.md) y [`provision-azure.sh:205-224, 359`](../deploy/provision-azure.sh).
- **Con qué choca:** con **R7** y **R8**. En el front frena la primera página detrás de `presentation` aunque el servidor ya aplica `DefaultPageSize` cuando se omite `pageSize` (`backend.md:267`); en el back permite que tráfico sin `Accept-Language: es|en` toque Redis/PostgreSQL antes del limitador global; y en Redis (`H7` de `2026-12-08-antigravity-redis.md`) las guías afirman TLS en producción mientras `provision-azure.sh` usa TCP interno sin TLS y saltea `PATCH` si no cambia el tag `redis:8.6`.
- **Ajuste requerido:** pedir la primera página sin esperar `presentation`, mover `UseGlobalRequestLimits` delante de `UseRequestLocalization` y alinear `provision-azure.sh` con `despliegue.md` (con cifrado en aplicación de todo payload sensible en Redis según **R8**).
