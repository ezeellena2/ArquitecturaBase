# Propuesta de reglas ejecutables de consultas, carga, async y caché

- **Fecha:** 2026-12-08
- **Alcance:** `C:\Users\ezequ\source\repos\ArquitecturaBase` (.NET 10) y `C:\Users\ezequ\source\repos\ArquitecturaBaseFront`, rama `main`.
- **Estado:** propuesta de sólo lectura para revisión y decisión del titular, basada en los hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) (pendientes de verificación independiente por Claude). No se modificaron fuentes, tests ni otros documentos, no se compiló ni se ejecutaron suites para no interferir con el desarrollo en curso en el checkout.

---

## 1. Resumen de las ocho reglas propuestas

En lugar de una regla puntual por hallazgo, todos los problemas relevados en el backend y en el front quedan cubiertos por **ocho invariantes transversales**, cada una protegida por controles automáticos con caso positivo y caso negativo ([fila 33 de las premisas](../architecture/premisas-de-la-plantilla.md)):

1. **R1 · Índices para lo que crece:** Todo filtro, unión u orden sobre una tabla que crece con el uso entra por un índice cuyas columnas líderes y filtro parcial coinciden con la consulta.
2. **R2 · Consultas y guardados constantes:** Una operación ejecuta la misma cantidad acotada de consultas SQL, guardados y pedidos HTTP con una fila que con mil, resolviendo colecciones por lote.
3. **R3 · Sin recorrer JSON ni tablas enteras al leer:** Ninguna lectura recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces y resúmenes que muestra una lista se mantienen indexados al escribir.
4. **R4 · Chequeos pesados y terceros, a pedido:** Los diagnósticos costosos, las agregaciones que la pantalla no muestra y las llamadas a proveedores externos se ejecutan a pedido sobre el recurso elegido o en segundo plano, nunca por fila de un listado ni en cada montaje, foco o sondeo.
5. **R5 · Desplegables con búsqueda y carga de a 20:** Todo `Picker` de datos que crecen consulta al servidor recién al abrirse, con búsqueda y páginas de 20 opciones, sin bajar listas completas ni encadenar todas las páginas en segundo plano.
6. **R6 · Persistencia `async`, token hasta EF y archivos por stream:** En código productivo están prohibidas las llamadas síncronas a la base y copiar archivos o exportaciones grandes enteras a memoria antes de validar, y el `CancellationToken` llega hasta EF Core, Redis y HTTP salvo al confirmar un efecto externo ya ejecutado.
7. **R7 · Lo principal primero y lo secundario aparte:** Cada pantalla pide en paralelo los datos de su vista principal sin cascadas artificiales, posterga secciones, historiales y selectores cerrados hasta que se abren y sólo invalida o limpia las consultas cuyo dato o dueño cambió.
8. **R8 · Locks por recurso y caché antes de bloquear o salir:** Los locks transaccionales se toman por el recurso que cambia, sin lecturas masivas adentro, y los ajustes singleton, tickets vigentes y metadatos estables pasan por `RedisCache` (con degradación a base) antes de abrir transacciones, locks o almacenamiento externo.

> **Cuidado del límite de 30 KB en las cadenas de instrucciones (`InstructionChainSizeTests` e `instructionChainSize.test.ts`):** los `AGENTS.md` enumerados abajo reciben únicamente **un recordatorio de una línea con el enlace** a su fuente canónica; el detalle vive en [`docs/architecture/backend.md`](../architecture/backend.md), [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md) y [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md) ([receta](../guides/instrucciones-por-carpeta.md#tamaño-de-las-guías)).

---

## 2. Detalle de cada regla, ubicación, cobertura y test ejecutable

### R1 · Índices para lo que crece

- **Regla:** Todo filtro, unión u orden sobre una tabla que crece con el uso entra por un índice cuyas columnas líderes y filtro parcial coinciden con la consulta.
- **Por qué:** Un listado o trabajador que anda en milisegundos con 50 filas de desarrollo degrada a escaneos completos (`Seq Scan`) y ordenamientos en disco cuando la tabla acumula decenas o cientos de miles de usuarios, mensajes, turnos, comprobantes o respuestas, o cuando una consulta omite la primera columna (`DefinitionId`) o el predicado parcial (`ReplacedByRecordId IS NULL`, `NOT "IsDeleted"`) del índice existente.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 1).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), nueva sección `## Presupuesto de consultas, índices y carga` y referencia en `Presentación general y precedencia` (`ApplySort` / `SortableFields`).
  - **Front:** no agrega regla propia en el front (el front ya ata `id` de columna ordenable y claves de `useFilters` al contrato del backend).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - `AGENTS.md` (raíz del backend, en `Guardar, errores y persistencia`);
    - `src/ArquitecturaBase.Infrastructure/Persistence/Configurations/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/AGENTS.md`;
    - `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 3** (`WhatsAppContacts` sin índice `(LastInboundAtUtc DESC, Id DESC)`, `WhatsAppOutgoingMessages` sin `(ContactId, WaMessageId)`, `WhatsAppAssistantRequests` sin índice parcial por `OutcomeJson IS NOT NULL`).
  - **Top 4** (`Seq Scan` global en `FormDashboardReader` y `FormResponseReader.Facets` por omitir `DefinitionId` en `ReferenceLabelSql`; `BusinessFormRecordValues` sin índices parciales por valor y sin `DefinitionId`).
  - **Top 5** (`UserInvitations` sin índices `(Channel, SentAtUtc)` ni `(SentBy, Channel, SentAtUtc)` en `EmailQuotaGuard`).
  - **Top 7** (`HelpdeskRequests` sin `(CreatedAtUtc, Id)` ni `(Origin, CreatedAtUtc)`, y búsqueda con `ILike("%…%")` ignorando el GIN `SearchText`).
  - **Top 8** (`AspNetUsers` sin índices en `CreatedAtUtc`, `IsActive`, `IsDeleted` ni búsqueda).
  - **Top 9** (`AiAssistantTurns` sin índice por `SubmittedAtUtc` en Consumo ni por `OwnerUserId` en métricas post-turno).
  - **Sección 3.1.1** (`LoginAudits` sin filtro parcial `WHERE "Succeeded"`), **3.4.3** (`BusinessFormRecords` sin `State` cubriente en `Overview`), **3.4.4** (`FormDraftChanges` sin `(DefinitionId, ConfirmedRevision DESC, Id DESC)`), **3.5.3** (`FormDocumentReadingReader` sin `ReplacedByRecordId IS NULL` y `FormRuleReader`/`FormResponseReader` sin `DefinitionId`), **3.6.2** (`BusinessFormActionRuns` sin filtro parcial `Waiting/Running`), **3.7.3** (`FormReceivedDocuments` sin índice parcial por `ExtractionRequestId IS NOT NULL`, `SenderUserId` ni GIN en `FormDocumentProposals.DocumentIds`), **3.8.3** (`ItemUses.cs` sin acotar `CatalogId`) y **3.11.2** (`ArcaVouchers` sin índices parciales para `MAX(IssuedOn) WHERE State = 'Authorized'` y desencolado `Queued`).
- **Test que la hace cumplir (`QueryIndexPlanTests` en `Api.IntegrationTests/Persistence` + aportes por `IApiTestModule`):**
  - **Cómo funciona sin sembrar cientos de miles de filas:** en PostgreSQL, con 5 filas el optimizador prefiere `Seq Scan` aunque exista índice, pero si dentro de una transacción de sólo lectura el test ejecuta `SET LOCAL enable_seqscan = off;` y luego `EXPLAIN (FORMAT JSON)` sobre la consulta real parametrizada de cada lector (con ~50 filas sembradas), PostgreSQL **usa `Index Scan`, `Index Only Scan` o `Bitmap Index Scan` sí y sólo sí existe un índice compatible** con las columnas líderes, el orden y el predicado parcial. Cuando falta el índice, se omite la columna líder o no coincide el filtro parcial, PostgreSQL se ve obligado a emitir `"Node Type": "Seq Scan"` aun con `enable_seqscan = off`. El arnés recorre las consultas de tablas que crecen declaradas por el núcleo y por cada módulo (`IApiTestModule`, [ADR 0013](../decisions/0013-composicion-de-modulos-en-tests.md)), cubriendo el orden por defecto, cada campo de `SortableFields` y cada filtro soportado, y falla si el JSON del plan contiene algún `Seq Scan` sobre una tabla no incluida en la lista blanca de tablas chicas estáticas.
  - **Control positivo:** ejecutar el verificador sobre `LoginCodes` filtrando por `(DestinationHash, Purpose)` activo o `AspNetUsers` por `NormalizedEmail` con `NOT "IsDeleted"` produce `Index Scan` y `0` nodos `Seq Scan`.
  - **Control negativo:** ejecutar el mismo verificador sobre una consulta de control en `TestFeatures` que filtra por una columna sin índice o consulta una tabla con índice compuesto `(ParentId, ChildId)` omitiendo `ParentId` (o un índice parcial `WHERE "Active"` omitiendo `"Active"`) produce `"Node Type": "Seq Scan"` pese a `enable_seqscan = off`, y el assert falla señalando la relación y el predicado.

---

### R2 · Consultas y guardados constantes

- **Regla:** Una operación ejecuta la misma cantidad acotada de consultas SQL, guardados y pedidos HTTP con una fila que con mil, resolviendo colecciones por lote.
- **Por qué:** Un `await` de base de datos, un `SaveChangesAsync` con `SAVEPOINT` o un `GET` HTTP adentro de un bucle sobre ítems, permisos, formularios, mensajes o tarjetas multiplica linealmente la latencia, agota el pool de conexiones (`MaxPoolSize = 100`), retiene locks durante decenas de viajes de red y dispara el limitador `429` por operador.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 2).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga` e `Identity y escrituras que exigen la transacción`.
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), sección `Rendimiento`, y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), sección `Tablas` / `Estructura de una pantalla`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Services/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/AGENTS.md`.
    - Front: `src/features/AGENTS.md`, `src/shared/api/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 1 y Top 2** (`CatalogQuestionName.tsx` disparando `N` `GET /api/forms/catalogs/{id}` por cada pregunta plegada; `CatalogExtraFieldInput.tsx` disparando `2 × K` `GET` por columnas extra; `FormCatalogFieldPresentation.SourcesAsync` consultando `K` catálogos fuente en bucle).
  - **Top 4** (`FormExportService` ejecutando ~500 consultas SQL secuenciales en 100 tandas de 100 respuestas y releyendo usuarios, versiones y archivos en cada tanda).
  - **Top 7** (`HelpdeskSyncService` haciendo `N + 1` llamadas HTTP secuenciales a `/comment` de Jira, y `JiraHelpdeskTicketClient` haciendo `N` llamadas a `/priority/{id}`).
  - **Top 8** (`RoleRepository.SetRolePermissionsAsync` ejecutando `36+` `SaveChangesAsync` + `SAVEPOINT` uno por permiso).
  - **Top 9 y 3.2.2 / 3.2.3** (`FormAssistantCandidatePolicy` con `150–400+` consultas SQL N+1 al evaluar formularios; `FormsProposalCard.tsx` con `N` `GET` por propuesta en el hilo; `RemoveConversationAsync` y `PurgeBatchAsync` con `3N + 1` consultas bajo lock; triple lectura del mismo usuario en `bootstrap`).
  - **Sección 3.1.1** (`GET /api/me` con 6 viajes secuenciales para una misma cuenta), **3.4.4** (`FormLifecycleReader` re-consultando las mismas 20 filas y `FormMissingRequestReader` agrupando 4 veces la misma tabla), **3.7.3** (triple lectura de `BusinessFormsSettings` en un mismo request) y **3.9.2** (`ApplyStatusesAsync` con `N + 1` `GetReceiptAsync` en lotes del webhook de Meta y doble consulta en `WhatsAppAudioContentService`).
- **Test que la hace cumplir (`ConstantQueryCountTests` en `Api.IntegrationTests` + `constantRequests.test.tsx` en Vitest/MSW):**
  - **Backend (`CountingDbCommandInterceptor`):** un `DbCommandInterceptor` del arnés de integración cuenta por operación la cantidad total de comandos SQL ejecutados y la cantidad de `SAVEPOINT`. Cada prueba de escala ejecuta el mismo caso de uso dos veces, con `N = 2` elementos y con `N = 25` elementos (2 vs. 25 filas en la página, 2 vs. 25 permisos al guardar un rol, 2 vs. 25 estados de entrega en el webhook, 2 vs. 25 formularios candidatos con catálogos compartidos, 2 vs. 15 turnos al borrar una conversación), y exige **`commands(N = 25) == commands(N = 2)`** y **`savepoints == 0`** (o constante fija cuando interviene una única operación de `UserManager`).
  - **Front (`MSW request recorder`):** monta la pantalla con `N = 2` vs. `N = 15` elementos repetidos (preguntas plegadas en `FormEditorPage`, columnas de catálogo en `CatalogEditorPage`, tarjetas de propuesta en `AiAssistantPage`) y verifica **`requests(N = 15) === requests(N = 2)`**.
  - **Control positivo:** hidratar hijos de una página con `WHERE ParentId = ANY(@pageIds)` y actualizar `RoleClaims` en lote dentro de una única `UnitOfWork` ejecutan exactamente la misma cantidad de comandos SQL con `N = 2` y con `N = 25`.
  - **Control negativo:** un servicio/componente de control que consulta un lector o llama `AddClaimAsync` / `api.get` por cada elemento del arreglo pasa de 3 comandos con `N = 2` a 26 comandos con `N = 25` y falla el assert de invarianza `O(1)`.

---

### R3 · Sin recorrer JSON ni tablas enteras al leer

- **Regla:** Ninguna lectura recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces y resúmenes que muestra una lista se mantienen indexados al escribir.
- **Por qué:** Extraer arreglos o caminos recursivos (`jsonb_path_query(..., '$.**')`, `jsonb_array_elements`, regex sobre textos largos) a lo largo de tablas operativas enteras o materializar en C# los 10.000 ítems de un catálogo (y `K × 10.000` de sus fuentes) convierte cada apertura de pantalla en segundos de CPU en PostgreSQL y decenas de megabytes en el Large Object Heap de .NET.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 3).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga` y `Nombres de repositorios y lectores` (`List…` y `Count…`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), sección `Listados` (prohibición de filtrar en cliente una página parcial del servidor, como `needsPerson` en WhatsApp).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Interfaces/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/AGENTS.md`.
    - Front: `src/features/whatsapp/hooks/AGENTS.md`, `src/features/business-forms/hooks/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 1 y Sección 2** (`FormCatalogReader.FindUsageCounts`, `CountUsageAsync` y `ListUsesAsync` abriendo JSONB y regex sobre 10 tablas enteras en cada `GET /api/forms/catalogs`, `GET /api/forms/catalogs/{id}`, importación y borrado; borrado de hasta 10.000 `BusinessFormCatalogItem` cargándolos con tracking).
  - **Top 2** (`ListAllItemsAsync` cargando 10.000 opciones + `K × 10.000` fuentes y 30.000 `JsonSerializer.Deserialize` en `FormCatalogService.GetAsync`, `ManualOptionsAsync`, `FormConditionChoicePolicy`, `FormSuggestionReader` —que además baja `SchemaJson` de todos los formularios publicados— y `FormPublicationGuard`).
  - **Top 3** (`WhatsAppChatPage.tsx` filtrando `needsPerson` en React sobre la página 1 en lugar de enviarlo a SQL).
  - **Top 5** (`DeliveryRepository.DeleteExpiredAsync` haciendo `ToListAsync()` sin tope de filas con `ProtectedPayload` grandes).
  - **Top 8** (`PermissionDelegationGuard` llamando `ListAllRolesAsync()` y filtrando nombres en C#).
  - **Top 9** (`ObserveCancellationAsync` trayendo blobs cifrados cada 500 ms en lugar de escalares).
  - **Sección 3.1.2** (`FormFolderReader` cargando toda `FormFolders` a memoria), **3.6.2** (`FormEntryCatalogPolicy.GroupValuesAsync` cargando 20.000 ítems al ver una respuesta y `FormActionRunReader.FindNextDueAtAsync` haciendo `ToArrayAsync()` para calcular `Min` en C#), **3.7.3** (`FormReceivedDocumentQuery` transfiriendo el blob `ProtectedReading` en el listado), **3.8.3** (`ItemUses.cs` recorriendo `FieldValuesJson` de todos los catálogos) y **3.8.4** (`FormPersonDataService` cargando 10.000 opciones para validar 1 `Guid` en `PUT /person-data/{userId}` y ordenando por atributo con subconsulta JSON sobre toda `AspNetUsers`).
- **Test que la hace cumplir (`BoundedReaderQueryTests` en `ArchitectureTests` + `RowReadBudgetTests` en `Api.IntegrationTests`):**
  - **Estático (`ArchitectureTests/BoundedReaderQueryTests.cs` con `CallSites.Literals` y `CallSites.Calls`):**
    1. Inspecciona todos los literales SQL de `Infrastructure` y **prohíbe** caminos JSONB recursivos (`jsonb_path_query`, `'$.**'`) y expresiones regulares (`~`, `~*`) en lectores, exigiendo que las consultas sobre JSONB usen operadores soportados por índices GIN (`@>`, `jsonb_path_exists` acotado por clave indexada) o tablas de referencias mantenidas al escribir.
    2. Prohíbe en lectores y repositorios llamadas a `Enumerable.Min`/`Max`/`Count`/`Where`/`OrderBy` inmediatamente después de `ToListAsync`/`ToArrayAsync` sobre entidades sin tope, y restringe métodos `ListAll*Async` sin `PagedRequest` ni filtro de IDs a una lista declarada de tablas con cardinalidad máxima acotada por dominio (p. ej. `<= 100`).
  - **Dinámico (`Api.IntegrationTests/Persistence/RowReadBudgetTests.cs` con `CountingDbDataReader`):** un `DbCommandInterceptor` envuelve el `DbDataReader` y suma las filas efectivamente leídas de PostgreSQL en un pedido HTTP. Sembrando 400 opciones en catálogos, 200 formularios y 500 respuestas, exige que cualquier endpoint paginado de `pageSize = 20` o de detalle/guardado puntual (`GET /api/forms/catalogs?pageSize=20`, `GET /api/forms/catalogs/{id}`, `GET /api/forms/entries/{id}/options?pageSize=20`, `PUT /api/forms/person-data/{userId}`) lea en total **`<= 80` filas** (nunca las 400 o 500 sembradas) y no consulte `BusinessFormRecords` al listar catálogos.
  - **Control positivo:** un lector que pagina `Take(20)` en SQL y resuelve etiquetas de campos fuente con `WHERE Id = ANY(@idsDeLaPagina)` lee como máximo 40 filas aunque existan 400 opciones sembradas, y un literal SQL con `FieldValuesJson @> @filter::jsonb` pasa el análisis estático.
  - **Control negativo:** (a) una clase de control en `ArchitectureTests` con un literal SQL que contiene `jsonb_path_query` o `'$.**'` aparece en las violaciones de `BoundedReaderQueryTests`; (b) un lector de control que hace `ToListAsync()` de las 400 filas antes de quedarse con 20 supera el presupuesto de 80 filas de `CountingDbDataReader` y hace fallar el test nombrando el comando SQL culpable.

---

### R4 · Chequeos pesados y terceros, a pedido

- **Regla:** Los diagnósticos costosos, las agregaciones que la pantalla no muestra y las llamadas a proveedores externos se ejecutan a pedido sobre el recurso elegido o en segundo plano, nunca por fila de un listado ni en cada montaje, foco o sondeo.
- **Por qué:** Cuando un `GET` o un `POST` disparado automáticamente al abrir una página, cambiar de fila, hacer `Alt+Tab` o sondear cada 5 s recalcula validaciones de publicación/corrección, cuenta facetas descartadas por la UI o golpea en vivo a Jira, Meta, OpenAI o Anthropic, multiplica el costo por cada operador conectado, degrada la salud ante `429` externos y deja colgados los hilos HTTP.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 4).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga`, `Servicios de fondo y reposo` (retiro de esperas sondeadas dentro de un request HTTP) y `Caché compartido en Redis` (lecturas de terceros con `keep`).
  - **Front:** [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), secciones `Filtros y búsqueda` (sin endpoints de conteos cuando no se muestran cantidades) y `Tablas` / `Estructura de una pantalla`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Application/Services/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md`, `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/features/AGENTS.md`, `src/features/helpdesk/AGENTS.md`, `src/features/usage/AGENTS.md`, `src/features/artificial-intelligence/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 1** (chequeo completo de borrado `ListUsesAsync` ejecutado para las 20–50 filas en cada `GET /api/forms/catalogs` y en cada `GET /api/forms/catalogs/{id}`).
  - **Top 2 y 3.5.2** (`presentationCheck` sobre 10.000 filas en cada `GET /catalogs/{id}` y disparos automáticos de `recipient-maximums` / `presentation-checks` al expandir una pregunta).
  - **Top 3** (3 `CountChatsAsync` descartados y recálculo completo de elegibilidad de formularios en cada sondeo de 5 s del chat de WhatsApp).
  - **Top 4** (`matching.Count(...)` correlacionado por opción en `POST .../records/counts`, descartado por `ResponseFacetControl.tsx`).
  - **Top 7** (`HelpdeskPage.tsx` disparando `POST /api/helpdesk/refresh` en vivo contra Jira en cada clic de fila + invalidación ×4, y `HelpdeskRequestService.WaitForTicketAsync` reteniendo el `POST` 5 s con 11 `SELECT`).
  - **Top 8** (`GET /api/users/filter-counts` calculando 50 conteos por rol y tramos que `UsersFilterBar.tsx` descarta; `RoleReader.Project` contando usuarios por rol en consultas que sólo necesitan nombres o permisos).
  - **Top 9** (`UsagePage.tsx` con `staleTime: 0` golpeando Meta Graph API en cada montaje y `Alt+Tab`; `useAiModels.ts` golpeando OpenAI / 20 páginas de Anthropic al montar `/configuracion/ia` y tras guardar cambios que no tocan la clave; `ObserveWorkloadAsync` corriendo 8 agregaciones tras cada turno).
  - **Sección 3.4.2** (`FormsPage.tsx` pidiendo `GET /api/forms/definitions/facets` descartado y `GET /api/forms/overview` entero sólo por un contador), **3.6.2** (`GET /api/forms/records/{id}` armando todo el formulario de corrección con 20.000 ítems antes de que alguien pulse «Corregir»), **3.9.2** (`ObserveWorkloadAsync` corriendo 3 `COUNT`/`MIN` globales tras cada mensaje saliente de WhatsApp) y **3.11.2** (doble llamada SOAP `ListPointsOfSaleAsync` en ARCA).
- **Test que la hace cumplir (`BackgroundPollingTests` ampliado + `NoExternalCallsOnScreenReadTests` en `Api.IntegrationTests` + `onDemandActions.test.tsx` en Vitest/MSW):**
  - **1) `ArchitectureTests/BackgroundPollingTests.cs`:** se retira `RequestBoundWaitServices` (`DeclaredRequestBoundWaits`), prohibiendo **sin excepciones** `Task.Delay` y `PeriodicTimer` en servicios de `Application` fuera de los `*RoundService` de Wolverine.
  - **2) `Api.IntegrationTests/Integrations/NoExternalCallsOnScreenReadTests.cs`:** registra un `CountingHttpMessageHandler` sobre todos los `HttpClient` externos (Meta, Jira, OpenAI, Anthropic, Google Places, ARCA) y verifica que: (a) ningún `GET` de pantalla inicial o navegación invoque un proveedor externo sin pasar por `RedisCache` (segunda llamada y cambios de foco hacen `0` llamadas externas), y (b) ninguna escritura o refresco de usuario ejecute `> 1` viaje HTTP externo sincrónico en el hilo del request (las sincronizaciones masivas corren en Wolverine).
  - **3) Front (`Vitest + MSW`):** monta `UsagePage`, `AiSettingsPage`, `HelpdeskPage`, `FormsPage` y `FormEditorPage`, simula `focus` de ventana y recorrido de filas con `↓`, y verifica `0` llamadas a endpoints descartados (`/facets`), `0` `POST` de proveedores/diagnósticos sin clic explícito en su botón y `0` re-lecturas de listado al seleccionar una fila cuando no cambiaron datos.
  - **Control positivo:** un `*RoundService` de Wolverine pasa `BackgroundPollingTests`; una lectura cacheada de consumo de Meta hace `1` llamada en el primer miss y `0` en lecturas posteriores dentro del TTL; pulsar «Actualizar modelos» en `/configuracion/ia` ejecuta `1` `POST /api/ai/connection/models`.
  - **Control negativo:** `ControlPollingApplicationService` con `Task.Delay` falla `BackgroundPollingTests`; un handler externo sin `RedisCache` o un `useEffect` que dispara `POST` al montar o en `focus` incrementa el contador del espía HTTP / MSW y rompe el test.

---

### R5 · Desplegables con búsqueda y carga de a 20

- **Regla:** Todo `Picker` de datos que crecen consulta al servidor recién al abrirse, con búsqueda y páginas de 20 opciones, sin bajar listas completas ni encadenar todas las páginas en segundo plano.
- **Por qué:** Montar 5 o 10 celdas/filtros cerrados que piden sus listas al arrancar, o encadenar `fetchNextPage()` en un `useEffect` hasta agotar miles de registros, bloquea la interfaz en estado de carga, multiplica consultas pesadas que el usuario quizá nunca abra y choca solo contra el rate limit de lectura (`429`).
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 5).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), sección `Presentación general y precedencia` (`Tamaño de página`: endpoints de opciones para selectores paginados de a 20 con `search` e hidratación puntual por `ids`).
  - **Front:** [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md), sección `Elegir de una lista` (`Picker`), y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), sección `Formularios y selección`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/shared/ui/AGENTS.md`, `src/features/business-forms/components/AGENTS.md`, `src/test/architecture/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 2 y 3.5.2** (`CatalogExtraFieldInput.tsx` y `CatalogFieldSourceInput.tsx` pidiendo catálogos e ítems con el `Picker` cerrado; `rules/options` y `suggestions/options` bajando hasta 10.000 opciones de golpe en lugar de paginar por catálogo).
  - **Top 4** (`ResponseFacetControl.tsx` pidiendo opciones de facetas de todas las preguntas al abrir el panel «Filtros», antes de abrir ningún `Picker`).
  - **Top 8** (`GET /api/roles` sin paginar y con conteos/claims completos para poblar selectores).
  - **Top 10** (`FolderFormsDialog.tsx` encadenando en un `useEffect` todas las páginas de `GET /api/forms/definitions?pageSize=50&page=1..N` mientras bloquea el `Picker` en skeleton).
  - **Sección 3.8.2** (`CatalogFiltersEditorPage` pidiendo `filters/options` ansiosamente al montar).
- **Test que la hace cumplir (`pickerPagination.test.ts` en `src/test/architecture` + `pickerRemoteLoading.test.tsx` en Vitest/MSW):**
  - **1) Control estático AST (`src/test/architecture/pickerPagination.test.ts`, ejecutado en `npm run lint`):** recorre el AST de TypeScript de `src/features` y `src/shared` y detecta dos infracciones:
    - **`eager-infinite-pagination`:** cualquier llamada a `.fetchNextPage(` dentro de un callback de `useEffect` / `useLayoutEffect` (sólo puede invocarse desde un handler de usuario como `onLoadMore`).
    - **`unbounded-picker-loading`:** pasar `hasNextPage` dentro de la prop `loading` de `<Picker>` (que bloquea el control hasta descargar la base entera).
  - **2) Control de integración UI (`Vitest + MSW`):** para los `Picker` remotos (`CatalogFieldSourceInput`, `CatalogExtraFieldInput`, `ResponseFacetControl`, `FolderFormsDialog`), monta el contenedor con el `Picker` cerrado y una etiqueta seleccionada conocida (`selectedOptions`), verifica **`0` requests HTTP de listado mientras está cerrado**, lo abre con teclado (`{Enter}`) verificando **`1` request con `page=1&pageSize=20`**, escribe un término verificando **`1` request con `search=…&page=1&pageSize=20`** tras el debounce, y pulsa «Mostrar 20 más» verificando **`1` request con `page=2&pageSize=20`**.
  - **Control positivo:** un `Picker` con `const [open, setOpen] = useState(false)`, `enabled: open`, `pageSize: 20` y `onLoadMore={() => void query.fetchNextPage()}` pasa el AST con `0` violaciones y cumple la secuencia `0 → 1 → 1 → 1` requests en MSW.
  - **Control negativo:** un snippet de control `useEffect(() => { if (list.hasNextPage) void list.fetchNextPage(); }, [list]);` o `<Picker loading={list.isLoading || list.hasNextPage} />` produce `[{ rule: "eager-infinite-pagination" }, { rule: "unbounded-picker-loading" }]` en el test unitario del inspector AST, y un hook sin `enabled: open` falla el assert inicial de `0` requests en MSW.

---

### R6 · Persistencia `async`, token hasta EF y archivos por stream

- **Regla:** En código productivo están prohibidas las llamadas síncronas a la base y copiar archivos o exportaciones grandes enteras a memoria antes de validar, y el `CancellationToken` llega hasta EF Core, Redis y HTTP salvo al confirmar un efecto externo ya ejecutado.
- **Por qué:** Una sola llamada síncrona a PostgreSQL (`ExecuteSql`, `Queryable.Count`) bajo contención bloquea hilos del ThreadPool de Kestrel sin poder cancelar aunque el navegador haya cortado; omitir el `CancellationToken` sigue consumiendo CPU y conexiones por pedidos abandonados; y copiar 100 MiB de `IFormFile` a `byte[]` antes de autenticar/deduplicar o armar un `XLWorkbook` de 100.000 filas en memoria satura el Large Object Heap con pocas peticiones simultáneas.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 6).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Presupuesto de consultas, índices y carga`, `Locks`, `Colas transaccionales` y `Archivos privados`; más [`.editorconfig`](../../.editorconfig) (`CA2016` y `CA1849` en `warning`, que rompen el build por `TreatWarningsAsErrors`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md) y [`docs/guides/piezas-compartidas.md`](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md), sección `Archivos, imágenes y audio` (videos grandes reproducidos por streaming/rango HTTP 206 o URL efímera sin bajar 100 MiB enteros vía `api.blob` a RAM).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `AGENTS.md` (raíz, en `Otras reglas fijas`), `src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AGENTS.md`, `src/ArquitecturaBase.Api/Controllers/AGENTS.md`.
    - Front: `src/shared/api/AGENTS.md`, `src/features/helpdesk/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 5** (`AdvisoryLockExtensions.AcquireAdvisoryLocks` ejecutando `dbContext.Database.ExecuteSql` síncrono y sin `CancellationToken`, y `DurableMessageStore.TryEnqueue` llamándolo junto con `dbContext.Set<QueuedDelivery>().Count(...)` síncrono dentro de transacciones `async` de requests HTTP).
  - **Top 4** (`FormExportService` + `ClosedXmlFormWorkbookWriter` armando el libro completo de 10.000 respuestas en RAM + `MemoryStream.ToArray()`).
  - **Top 7 y Sección 3.7.2** (`FormEntriesController` / `FormEntryRequestMapping` y `HelpdeskRequestsController` copiando hasta 25–100 MiB de `IFormFile` a `byte[]` en LOH antes de validar permisos, vigencia o replay de `RequestId`, y subiendo blobs antes de validar campos; `RequestConversation.tsx` descargando videos de hasta 100 MiB enteros a un `Blob` en memoria en vez de usar el streaming `206 Partial Content`).
  - **Sección 3.8.3** (doble subida y doble DOM `ClosedXML` en `CatalogImportDialog`) y **Sección 4.3 / 3.12.2** (`MessageOutbox.SaveAsync` sin propagar `CancellationToken` y `CancelAfter` del reloj del sistema en `LlmHttpTransport`/`GooglePlacesClient`).
- **Test que la hace cumplir (`CA2016` + `CA1849` en `.editorconfig` + `AsyncPersistenceAndStreamingTests` en `ArchitectureTests`):**
  - **1) Compilador / Analizadores en `.editorconfig`:**
    ```ini
    # CA2016 y CA1849: el CancellationToken llega hasta EF, Redis y HTTP, y un método async no bloquea sincrónicamente.
    dotnet_diagnostic.CA2016.severity = warning
    dotnet_diagnostic.CA1849.severity = warning
    ```
    Con `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` en `Directory.Build.props`, cualquier llamada async que olvide reenviar el `CancellationToken` (o un bloqueo dentro de un método `async`) rompe el build en el acto. Los tramos de cierre post-efecto externo pasan explícitamente su token de cierre (`closingToken` de 10 s), lo que satisface `CA2016` sin suprimir la regla.
  - **2) `ArchitectureTests/AsyncPersistenceAndStreamingTests.cs` (Mono.Cecil sobre `Application`, `Infrastructure` y `Api`):** cubre lo que `CA1849` no ve cuando alguien extrae el código bloqueante a un helper sincrónico (como `DurableMessageStore.TryEnqueue`):
    - Prohíbe en los tres ensamblados productivos llamadas a métodos síncronos de base de datos (`ExecuteSql`, `ExecuteSqlRaw`, `SaveChanges`, `BeginTransaction`, `CommitTransaction`, `RollbackTransaction`, `DbSet<T>.Find`), materializadores síncronos de `System.Linq.Queryable` (`Count`, `LongCount`, `Any`, `All`, `First`, `FirstOrDefault`, `Single`, `SingleOrDefault`, `Min`, `Max`, `Sum`, `Average`), `Enumerable.ToList`/`ToArray` sobre `IQueryable<T>`, y bloqueos de tareas (`Task.Wait`, `Task` `.Result`, `TaskAwaiter.GetResult`).
    - Prohíbe en `Api` que un tipo que referencia `IFormFile` llame a `MemoryStream.ToArray()`, forzando el pasaje de `Stream` acotado hacia `Application` para validar permisos e idempotencia antes de leer bytes.
  - **Control positivo:** un repositorio/cola que llama `ExecuteSqlAsync(..., cancellationToken)` y `CountAsync(cancellationToken)` y un controller multipart que pasa una fábrica de `Stream` sin `MemoryStream.ToArray()` compilan sin `CA2016`/`CA1849` y pasan `AsyncPersistenceAndStreamingTests`.
  - **Control negativo:** (a) omitir `cancellationToken` en `CountAsync()` rompe la compilación con `error CA2016`; (b) tres clases de control en `ArchitectureTests` —una que llama `RelationalDatabaseFacadeExtensions.ExecuteSql`, otra que llama `Queryable.Count(IQueryable<T>)` en un método sincrónico y un controller de control que copia `IFormFile` a `MemoryStream.ToArray()`— son detectadas exactamente en `controlViolations`.

---

### R7 · Lo principal primero y lo secundario aparte

- **Regla:** Cada pantalla pide en paralelo los datos de su vista principal sin cascadas artificiales, posterga secciones, historiales y selectores cerrados hasta que se abren y sólo invalida o limpia las consultas cuyo dato o dueño cambió.
- **Por qué:** Esperar lecturas en serie cuando el identificador o el tamaño por defecto ya existen, pedir historiales o resúmenes globales al cargar la página 1, borrar cachés con `gcTime: 0` o `removeQueries` al cambiar de ruta o plegar un panel, o apagar campos de escritura en `isFetching` duplica la latencia percibida, dispara tormentas de 15–25 pedidos por montaje/foco e interrumpe lo que la persona está escribiendo.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 7).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Errores del framework, pipeline y JSON` (`UseGlobalRequestLimits` antes de `UseRequestLocalization`) y `Presentación general y precedencia` (el servidor aplica `DefaultPageSize` cuando la primera lectura omite `pageSize`, sin obligar al SPA a esperar `/api/settings/presentation`).
  - **Front:** [`docs/architecture.md`](../../../ArquitecturaBaseFront/docs/architecture.md), secciones `Listados`, `Rutas y sesión` (`queryClient.clear()` también en `onSessionExpired` y claves con `userId`) y `Rendimiento`; y [`docs/guides/premisas-de-desarrollo.md`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md), sección `Estructura de una pantalla` / `Formularios y selección`.
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Api/AGENTS.md`.
    - Front: `AGENTS.md` (raíz), `src/AGENTS.md`, `src/auth/AGENTS.md`, `src/shared/api/AGENTS.md`, `src/features/AGENTS.md`, `src/test/architecture/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 2 y 3.5.1** (`CatalogEditorPage` esperando `GET /catalogs/{id}` antes de pedir `/items?page=1`; `FormEditorPage` pidiendo `rules/revisions` y `suggestions/revisions` con historiales cerrados y re-ejecutando `rules/options` y `suggestions/options` tras cada guardado de borrador por incluir `definitionRevision` en la `queryKey`).
  - **Top 3** (miniaturas de respuestas en el chat de WhatsApp con `gcTime: 0` por falta de `PrivateFormFilesScopeProvider`).
  - **Top 7** (`HelpdeskPage` invalidando lista y detalle en `onSettled` de `refresh` aunque no haya cambiado nada).
  - **Top 8 y 3.3.3** (doble `GET /api/users/{id}` en cascada al abrir `UserEditDialog` desde `/datos-de-personas`, `staleTime: 0, gcTime: 0` en `person-attributes`, invalidación de `filter-counts` en cada mutación de usuario, y cascada de 3 pasos en `ProfilePage` con borrador sembrado desde `current-user` viejo).
  - **Top 9 y 3.2.2** (`AiAssistantPage` borrando toda su caché con `removeQueries` al salir, deshabilitando el compositor con `isFetching` en cada foco y dejando `accepted` sin limpiar al terminar el turno; `useAiModels` incluyendo `revision` en `basis` y re-llamando al proveedor tras guardar retención; `setInterval` de 1 s permanente en `useFormComposer`).
  - **Sección 3.1.2, 3.1.3, 3.1.5 y 3.1.6** (`FormMenuShell` en cascada en todas las rutas, contadores laterales con `gcTime: 0` + desmontaje al plegar el menú, `UseRequestLocalization` antes de `UseGlobalRequestLimits`, `onSessionExpired` sin `queryClient.clear()` y claves sin `userId`), **3.3–3.8** (cascada general de listados esperando `/api/settings/presentation` para conocer `defaultPageSize`), **3.8.4** (`CountMissingByAttributeAsync` acoplado a cada cambio de página u orden de `/datos-de-personas`) y **3.11.2** (cascada de 2 etapas al abrir `/configuracion/arca`).
- **Test que la hace cumplir (`queryDiscipline.test.ts` en `src/test/architecture` + `screenLoadingWaves.test.tsx` en Vitest/MSW + `GlobalRequestLimitsTests` en `Api.IntegrationTests`):**
  - **1) Control estático AST (`src/test/architecture/queryDiscipline.test.ts`, en `npm run lint`):**
    - Prohíbe `gcTime: 0` fuera de una lista explícita con motivo (archivos binarios revocables sin scope).
    - Prohíbe `.isFetching` en expresiones asignadas a `disabled` de campos de edición (`Input`, `Textarea`, `Picker`, `ComposerPrimitive.Input`); exige `isPending` (carga inicial sin datos) o `mutation.isPending`.
    - Prohíbe `queryClient.removeQueries` en cleanups de desmontaje de páginas (`src/features/**/pages/*.tsx`), reservando la limpieza al cambio de identidad/permisos (`usePrivateQueryCleanup`, `useSignOut`, `onSessionExpired`).
  - **2) Control de olas y sesión (`Vitest + MSW`):**
    - Instrumenta MSW para agrupar pedidos por ola de microtareas/red al montar `CatalogEditorPage`, `FormEditorPage`, `ProfilePage`, `UserEditDialog` y `AiAssistantPage`: exige que todas las lecturas iniciales independientes salgan en la **Ola 1** (1 sola ola, sin doble `GET /api/users/{id}` y con `0` llamadas a historiales o paneles plegados), que al completar un turno en `AiAssistantPage` un evento `focus` no deshabilite el compositor ni duplique `turns`, y que `401` → `onSessionExpired` limpie `queryClient` antes del siguiente login.
  - **3) Orden del pipeline (`Api.IntegrationTests`):** con Redis pausado y `Accept-Language: pt-BR`, verifica que un pedido rechazado por `UseGlobalRequestLimits` (`429`) ejecute **`0` comandos SQL**.
  - **Control positivo:** una pantalla que lanza sus lecturas principales en paralelo desde los parámetros de la URL, pasa `enabled: sectionOpen` a secciones plegadas, mantiene `gcTime >= 60_000` y limpia caché al expirar la sesión pasa el AST y el test de Ola 1.
  - **Control negativo:** un snippet de control `<Input disabled={userQuery.isFetching} />` o `useQuery({ queryKey: ["x"], queryFn, gcTime: 0 })` es reportado por `queryDiscipline.test.ts`, y una página de control que hace `if (!parent.data) return <FormSkeleton />;` antes de montar un hijo cuya query sólo necesitaba `id` de la URL registra 2 olas secuenciales en MSW y falla.

---

### R8 · Locks por recurso y caché antes de bloquear o salir

- **Regla:** Los locks transaccionales se toman por el recurso que cambia, sin lecturas masivas adentro, y los ajustes singleton, tickets vigentes y metadatos estables pasan por `RedisCache` (con degradación a base) antes de abrir transacciones, locks o almacenamiento externo.
- **Por qué:** Un advisory lock sin identificador de recurso (`"forms:definitions"`, `"ai:assistant:budget"`) o un lock tomado en cada lectura de un ticket vigente de 12 horas pone en fila india a usuarios y formularios que no comparten ningún dato; y saltear `RedisCache` en ajustes singleton o abrir Azure Blob antes de comprobar `If-None-Match` multiplica la carga sobre PostgreSQL y Storage en las rutas más calientes.
- **Dónde va escrita:**
  - **ADR:** `docs/decisions/0043-presupuesto-de-consultas-y-carga.md` (decisión 8).
  - **Backend:** [`docs/architecture/backend.md`](../architecture/backend.md), secciones `Una sola forma de guardar` (`Locks`), `Reglas de negocio en Configuración` (aclarando lectura vía `RedisCache` con invalidación post-commit y fallback a base) y `Caché compartido en Redis`; más [`docs/guides/agregar-cache.md`](../guides/agregar-cache.md).
  - **Front:** sin regla nueva (transparente al cliente HTTP, que ya aprovecha `ETag` y `Cache-Control`).
  - **`AGENTS.md` con recordatorio corto y enlace:**
    - Backend: `src/ArquitecturaBase.Infrastructure/Caching/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/Repositories/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Modules/Arca/AGENTS.md`.
- **Hallazgos de [`2026-12-08-antigravity-consultas-y-carga.md`](2026-12-08-antigravity-consultas-y-carga.md) que cubre:**
  - **Top 6, Top 1 y Top 2** (`"forms:definitions"` serializando capturas, ediciones, reglas, publicaciones, aprobaciones y borrados de todos los formularios, y ejecutando lecturas de 10.000 opciones y `ListUsesAsync` adentro del lock).
  - **Top 5** (purga `DeleteExpiredAsync` compitiendo dentro de cada reserva del canal `delivery:<canal>`).
  - **Top 10** (`ArcaAccessTicketStore.LeaseAsync` abriendo transacción de escritura + `pg_advisory_xact_lock` en cada llamada a ARCA aunque el ticket WSAA ya sea válido; `BrandImageService.OpenAsync` leyendo `SystemSettings` con tracking en PostgreSQL y abriendo stream de Azure Blob antes de evaluar `If-None-Match` para `304 Not Modified`).
  - **Sección 3.2.3** (`"ai:assistant:budget"` retenido durante `3N + 1` consultas de borrado/purga de conversaciones), **3.8.3** (`ListUsesAsync` y `DescribeAsync` adentro de los locks en `FormCatalogImportRecorder`), **3.11.2** (`PreviewAsync` usando repositorios con tracking para sólo lectura) y **3.12.3** (inventario de los 8 puntos sin `RedisCache`: `WhatsAppSettings`, `BusinessFormsSettings`, metadata de `AiConnection`/`AiBusinessInformation`, `WhatsAppAssistantAgents`/`HelpdeskSettings`, consumo de Meta, `createmeta` de Jira, ticket WSAA + paramétricas de ARCA y versión de `BrandImageService`).
- **Test que la hace cumplir (`ResourceLockKeyTests` en `ArchitectureTests` + `IndependentResourceConcurrencyTests` y `CachedSingletonAndConditionalGetTests` en `Api.IntegrationTests`):**
  - **1) Estático (`ArchitectureTests/ResourceLockKeyTests.cs` con reflexión + `CallSites`):** inspecciona `AdvisoryLockKeys` del núcleo y las clases de claves de lock de los módulos (`IModuleArchitectureContribution.LockPrefixes`). Todo miembro público que construye una clave de lock debe ser un **método que reciba al menos un identificador de recurso** (`Guid`, `int`, `long` o `string` no constante) e incluirlo en la clave, salvo las constantes declaradas explícitamente con motivo en un diccionario cerrado `GlobalInvariantLocks` (por ejemplo, `seed:database` y `users:admins`, cuya invariante abarca toda la instalación).
  - **2) Concurrencia real (`Api.IntegrationTests/Persistence/IndependentResourceConcurrencyTests.cs`):** abre una conexión/transacción contra PostgreSQL que toma el lock de escritura del Formulario A (o la Conversación A), y mientras ese lock permanece retenido envía `POST /api/forms/entries/{formB}` sobre el Formulario B y verifica que responda `200/201` en **`< 500 ms`** sin esperar al Formulario A.
  - **3) Caché y `304` (`Api.IntegrationTests/Caching/CachedSingletonAndConditionalGetTests.cs`):** tras calentar Redis con una primera lectura, verifica con `CountingDbCommandInterceptor` y un doble observador de `IPrivateFileStore` que:
    - `GET /api/settings/brand/logo` con `If-None-Match` actual responda `304` con **`0` comandos SQL y `0` llamadas a `OpenReadAsync`**;
    - `GET /account/login-methods` y lecturas repetidas de configuraciones singleton y del ticket WSAA vigente ejecuten **`0` comandos SQL y `0` `pg_advisory_xact_lock`**;
    - al actualizar cualquiera de esas configuraciones, el cambio se vea de inmediato tras el commit (invalidación post-commit) y, con el contenedor de Redis en pausa (`RedisFailureTests`), los singletons internos sigan respondiendo desde PostgreSQL ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)).
  - **Control positivo:** `AdvisoryLockKeys.UserInvitation(Guid userId)` (parametrizado) y `AdvisoryLockKeys.Admins` (declarado en `GlobalInvariantLocks` con motivo) pasan `ResourceLockKeyTests`; el Formulario B graba mientras el Formulario A está bloqueado; `304` ejecuta `0` SQL y `0` Blob.
  - **Control negativo:** una constante de control `public const string AllDefinitions = "forms:definitions";` fuera de `GlobalInvariantLocks` (o con motivo vacío) falla `ResourceLockKeyTests`; dos escrituras sobre el mismo `formA` sí esperan en orden; y una lectura de `BrandImageService` que consulta Postgres o abre el blob antes de comparar el `ETag` falla con `sqlCount > 0` o `blobReads > 0`.

---

## 3. Borrador del ADR (incluido en este informe)

> Si al aprobarse otro desarrollo ya ocupó el número `0043`, toma el correlativo siguiente en [`docs/decisions/README.md`](../decisions/README.md). En el índice suma la fila:
>
> `| [0043](0043-presupuesto-de-consultas-y-carga.md) | Presupuesto de consultas, índices, desplegables, async y carga por pantalla | Propuesta, 2026-12-08 |`

```markdown
# ADR 0043: presupuesto de consultas, índices, desplegables, async y carga por pantalla

## Estado

**Propuesta**, 2026-12-08. Surge de la [revisión de consultas, carga, async y caché](../reviews/2026-12-08-antigravity-consultas-y-carga.md). Complementa los ADR [0001](0001-transaccion-explicita-por-caso-de-uso.md), [0008](0008-nombres-de-repositorios-y-lectores.md), [0009](0009-redis-como-unico-cache-de-datos.md), [0018](0018-robustez-proporcional-al-efecto.md), [0032](0032-sin-redis-la-app-sigue.md) y [0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), y precisa las reglas de conteos, catálogos, locks y lectura de ajustes donde entraban en tensión con el volumen.

## Contexto

Las pruebas funcionales y visuales usan pocas filas por tabla. Bajo ese volumen pasaron inadvertidos seis patrones que degradan fuerte cuando una instalación acumula miles de usuarios, catálogos de 10.000 opciones, decenas de miles de respuestas o veinte operadores sondeando el chat:

1. filtros, órdenes y uniones sin índice, o que omiten la columna líder o el filtro parcial del índice existente;
2. bucles N+1 de consultas SQL, `SaveChanges` con savepoints y pedidos HTTP por pregunta, permiso, tarjeta o fila;
3. lecturas que recorren recursivamente el JSONB de tablas enteras o cargan catálogos completos en memoria C# para devolver 20 filas;
4. diagnósticos pesados, conteos que la UI ya no muestra (FO1-A) y llamadas en vivo a Meta, Jira u OpenAI/Anthropic disparados al montar, enfocar o clicar una fila;
5. desplegables (`Picker`) que piden opciones cerrados o encadenan todas las páginas hasta descargar la base;
6. locks transaccionales globales que encolan recursos independientes, un `ExecuteSql`/`Count` síncrono en un flujo `async`, copias multipart completas a `byte[]` antes de validar y cascadas de pedidos al abrir pantallas.

## Decisión

Toda operación del backend y toda pantalla del front cumplen ocho reglas verificadas por tests:

1. **Índices para lo que crece:** todo `WHERE`, `JOIN` y `ORDER BY` de una tabla que crece entra por un índice compatible en columnas líderes y predicado parcial.
2. **Complejidad constante en viajes:** una operación ejecuta la misma cantidad acotada de comandos SQL, `SaveChanges` y pedidos HTTP con una fila que con mil, operando colecciones por lote.
3. **Sin recorrer JSON ni tablas enteras al leer:** ninguna lectura escanea el JSON de todas las filas ni trae tablas o catálogos completos a memoria para servir una página; las referencias y resúmenes que necesita un listado se mantienen indexados al escribir.
4. **Chequeos pesados y terceros, a pedido:** diagnósticos costosos, agregaciones no mostradas y llamadas a proveedores externos corren sólo a pedido sobre el recurso elegido o en segundo plano (Wolverine/Hangfire), nunca por fila ni en montaje, foco o sondeo.
5. **Desplegables paginados de a 20:** todo `Picker` sobre datos que crecen consulta al servidor recién al abrirse, con búsqueda y páginas de 20 opciones, sin descargar listas enteras ni encadenar páginas en un efecto.
6. **Base 100 % `async`, cancelable y por stream:** sin SQL ni LINQ síncronos contra EF en código productivo, con `CancellationToken` obligatorio hasta EF, Redis y HTTP (`CA2016`, `CA1849`) y subidas o exportaciones grandes procesadas por stream después de validar.
7. **Lo principal primero y lo secundario aparte:** cada pantalla lanza en paralelo las lecturas de su vista principal (el servidor aplica `DefaultPageSize` cuando la URL lo omite), difiere paneles e historiales cerrados y sólo invalida o limpia lo que cambió de dato o de cuenta.
8. **Locks por recurso y caché antes de bloquear:** los advisory locks llevan el id del recurso salvo invariantes globales declaradas, sin lecturas masivas adentro; ajustes singleton, tickets vigentes y metadatos estables pasan por `RedisCache` (con invalidación post-commit y caída a base según el ADR 0032) antes de abrir transacciones, locks o blobs.

## Consecuencias

- Las relaciones consultadas al listar o borrar (como los usos de un catálogo) se registran en tablas indexadas dentro de la misma `UnitOfWork` que escribe el dato, en vez de reconstruirse abriendo JSONB histórico al leer.
- Los endpoints de filtros cuyos conteos la interfaz no muestra (FO1-A) y los selectores de roles, formularios o catálogos pasan a proyecciones livianas paginadas de a 20, separadas de la invalidación de cada fila editada.
- Las configuraciones singleton de los módulos se leen a través de `RedisCache` con TTL corto, invalidación post-commit y fallback a PostgreSQL si Redis no responde; los permisos siguen sin cachearse en Redis (ADR 0032).
- `CA2016` y `CA1849` pasan a advertencia que rompe el build; `ArchitectureTests`, `Api.IntegrationTests` (`EXPLAIN` con `enable_seqscan = off` e interceptor de comandos/filas) y `src/test/architecture` + MSW bloquean regresiones con controles positivos y negativos.

## Alternativas descartadas

- **Optimizar cada hallazgo sin reglas ni detectores:** corrige la foto de hoy, pero el próximo módulo o pantalla con datos chicos de prueba vuelve a introducir N+1, locks globales o desplegables ansiosos.
- **Pruebas de carga pesadas con cientos de miles de filas en cada corte:** violan la cadencia del ADR 0018; `EXPLAIN` con `enable_seqscan = off`, el conteo invariante `N = 2` vs. `N = 25` y los controles estáticos de IL/AST atrapan la causa estructural en milisegundos.
- **Cachear permisos o agregar un caché en memoria por proceso:** ya descartados en los ADR 0009 y 0032 por coherencia entre réplicas y revocación inmediata.
```

---

## 4. Borrador de filas para `docs/architecture/premisas-de-la-plantilla.md`

Se proponen **dos filas nuevas** en la tabla `## Decisiones que se conservan al desarrollar` de [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (una para persistencia, locks, caché y `async` del backend; otra para carga por pantalla y desplegables del front), manteniendo la densidad y el formato de dos columnas del índice:

| Premisa | Fuente completa y evidencia que la protege |
| --- | --- |
| Toda consulta, unión u orden sobre una tabla que crece entra por un índice compatible, ejecuta una cantidad constante de comandos SQL y guardados sin importar cuántas filas procesa y nunca recorre el JSON de todas las filas ni carga tablas o catálogos enteros en memoria para servir una página; los cruces que muestra un listado se mantienen indexados al escribir. La persistencia es 100 % `async` con `CancellationToken` hasta EF, Redis y HTTP (`CA2016`, `CA1849`), archivos y exportaciones grandes por stream después de validar, locks acotados al recurso sin lecturas masivas adentro y ajustes singleton, tickets vigentes y metadatos externos en `RedisCache` con degradación a base antes de bloquear o abrir almacenamiento. | [Presupuesto de consultas, índices y carga](backend.md#presupuesto-de-consultas-índices-y-carga), [locks](backend.md#locks), [caché en Redis](backend.md#caché-compartido-en-redis), [ADR 0043](../decisions/0043-presupuesto-de-consultas-y-carga.md), `.editorconfig` (`CA2016`, `CA1849`), `AsyncPersistenceAndStreamingTests`, `BoundedReaderQueryTests`, `ResourceLockKeyTests`, `QueryIndexPlanTests`, `ConstantQueryCountTests`, `RowReadBudgetTests`, `IndependentResourceConcurrencyTests` y `CachedSingletonAndConditionalGetTests`. |
| Cada pantalla carga primero y en paralelo los datos de su vista principal (el servidor aplica el tamaño general si la URL lo omite), difiere paneles, historiales y diagnósticos hasta que la persona los abre y nunca pide conteos que no muestra ni llama a proveedores externos en montaje, foco o sondeo. Todo `Picker` de datos que crecen busca en el servidor recién al abrirse, de a 20 opciones y sin encadenar páginas automáticamente; las cachés sólo se invalidan cuando cambia su dato y se limpian al cambiar o vencer la sesión, sin apagar campos editables durante refetches de fondo. | [Arquitectura del front](../../../ArquitecturaBaseFront/docs/architecture.md#rendimiento), [premisas de pantallas](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md#filtros-y-búsqueda), [piezas compartidas](../../../ArquitecturaBaseFront/docs/guides/piezas-compartidas.md#elegir-de-una-lista), [ADR 0043](../decisions/0043-presupuesto-de-consultas-y-carga.md), `BackgroundPollingTests`, `NoExternalCallsOnScreenReadTests`, `pickerPagination.test.ts`, `queryDiscipline.test.ts`, `pickerRemoteLoading.test.tsx`, `screenLoadingWaves.test.tsx` y `onDemandActions.test.tsx`. |

---

## 5. Premisas y reglas actuales que chocan o entran en tensión con esta propuesta

Antes de aplicar las reglas propuestas, el titular debe decidir sobre **diez puntos donde la documentación o las premisas vigentes piden o convalidan el comportamiento que genera el cuello de botella**:

### 5.1. «Los permisos no se cachean y sin Redis la app sigue» (tensión acotada, sin revertir el ADR 0032)
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 28), [`ADR 0032`](../decisions/0032-sin-redis-la-app-sigue.md) y [`backend.md`](../architecture/backend.md) (`Permisos` y `Caché compartido en Redis`).
- **Con qué choca:** con una lectura ingenua de **R8** que quisiera mandar permisos a Redis o agregar cachés obligatorios que tumben la app si Redis cae.
- **Cómo armonizarlo:** **no se toca la prohibición de cachear permisos en Redis** (`PermissionService` ya hace 1 consulta indexada por persona y la memoriza en el scope del pedido). Lo que sí se ajusta es: (a) que todo singleton interno que se sume a `RedisCache` bajo R8 capture `RedisCache.IsUnavailable` y lea PostgreSQL como `SystemSettingsReader`, conservando «sin Redis la app sigue»; (b) que `UserReader.FindByIdAsync` se memorice por scope del request para no consultar 3 veces la misma cuenta; y (c) que `PermissionDelegationGuard` consulte sólo permisos por nombres de rol en SQL sin cargar todos los roles ni sus conteos de usuarios.

### 5.2. «Una regla de negocio ajustable… se lee de la base en cada uso»
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 20: *«se lee en cada uso»*), [`backend.md:134`](../architecture/backend.md) (*«Se lee de la base en cada uso o en cada corrida, no al arrancar»*) y [`formularios.md:1751`](../features/formularios.md) (*«cinco números que cada uso lee de la base»*).
- **Con qué choca:** con **R8**. Esa frase se escribió para prohibir congelar el valor al arrancar la Api, pero tomada literalmente dejó a `WhatsAppSettings`, `BusinessFormsSettings`, `HelpdeskSettings`, `AiConnections` y `AiBusinessInformation` pegándole directo a PostgreSQL en cada request público, cada poll de 5 s del chat y hasta 3 veces dentro de una misma búsqueda.
- **Cambio requerido en la regla actual:** aclarar en la fila 20 y en `backend.md` que «en cada uso» significa **no fijarlo al iniciar el proceso**, pudiendo leerse mediante `RedisCache` (TTL 60 s, invalidación post-commit al guardar la configuración y lectura directa de la base tanto bajo el lock de edición como cuando Redis no responde).

### 5.3. Conteos por opción de filtro mantenidos en el contrato e invalidados con el listado pese a FO1-A
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 2: *«facetas históricas»*), [`administracion.md:66-76`](../features/administracion.md) (*«el front no muestra el número… las cantidades siguen en el contrato… Cuesta cuatro consultas de agregación por pedido»*), [`Infrastructure/Persistence/Readers/AGENTS.md:9`](../../src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md) (*«Los conteos por filtro aplican los demás filtros e ignoran el propio»*), [`formularios.md:912`](../features/formularios.md) y [`ArquitecturaBaseFront/docs/architecture.md:144-145`](../../../ArquitecturaBaseFront/docs/architecture.md) (*«GET /api/users/filter-counts, bajo usersQueryKeyRoot como el listado, así una mutación invalida ambos»*).
- **Con qué choca:** con **R4** y **R7**, y contradice la propia decisión visual del titular en [`premisas-de-desarrollo.md:108-110`](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md) (*«Ningún filtro dice la cantidad de cada opción, decisión del usuario, 2026-11-22»*). Hoy el servidor ejecuta decenas de subconsultas correlacionadas en `/api/users/filter-counts`, `POST .../records/counts`, `GET .../definitions/facets` y `CountChatsAsync` de WhatsApp cuyo conteo el front descarta.
- **Cambio requerido en la regla actual:** retirar de `administracion.md`, `formularios.md`, `Readers/AGENTS.md` y `architecture.md` el cálculo de cantidades en endpoints de opciones de filtro (dejando sólo las opciones paginadas con una `queryKey` independiente de las altas/ediciones de filas; sólo se conservan conteos donde la pantalla efectivamente muestra un número, como el total de la paginación al pie o las pestañas con contador aprobado).

### 5.4. «`GET /api/roles` es el catálogo completo, sin paginar… y sale de una sola proyección en `RoleReader`»
- **Dónde está hoy:** [`administracion.md:47, 116`](../features/administracion.md) y [`ArquitecturaBaseFront/docs/architecture.md:240`](../../../ArquitecturaBaseFront/docs/architecture.md).
- **Con qué choca:** con **R3**, **R4** y **R5**. Obliga a compartir `RoleReader.Project` (que calcula `COUNT(*)` de usuarios sobre `AspNetUserRoles × AspNetUsers` y lee todos los `RoleClaims` de cada rol) entre el listado administrativo, los `Picker` de selección de rol y `PermissionDelegationGuard`, sin paginar.
- **Cambio requerido en la regla actual:** desacoplar la proyección administrativa completa (`/api/roles/paged` y `/api/roles/{id}`) de un selector liviano paginado de a 20 con `search` e `ids` (`{ id, name }`, sin `userCount` ni `permissions`).

### 5.5. Lock global `forms:definitions` y `deletion` completo en cada fila de `GET /api/forms/catalogs` (`BC1-A`)
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 3 y línea 147), [`Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md:25`](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md) (*«`forms:definitions`, el lock global que serializa borrador, publicación, reglas, diseño, sugerencias, aprobación, baja y numeración»*) y [`formularios.md:831, 835-849`](../features/formularios.md) (`BC1-A`, del 2026-12-08: *«El detalle (`GET /api/forms/catalogs/{id}`…) y cada fila de `GET /api/forms/catalogs` suman `deletion` (`canDelete`, `revision`, `itemsCount`… y `uses`…)»*).
- **Con qué choca:**
  1. `forms:definitions` choca de frente con **R8**: serializa capturas de respuestas, aprobaciones, reglas y borradores de formularios completamente distintos.
  2. `BC1-A` en `formularios.md:846-848` exige enviar `deletion` (incluyendo quién lo usó primero entre borradores borrados, versiones históricas, respuestas, reglas, sugerencias, catálogos y personas, para mostrar el motivo en el tooltip del tacho apagado de `RowActions`) en **cada fila del listado** y en cada lectura del detalle, chocando con **R3** (hoy escanea 10 tablas en JSONB) y con **R4** (diagnóstico pesado por fila).
- **Decisión requerida del titular:**
  - Para el lock: pasar a lock por formulario (`forms:definition:{definitionId}`) más `forms:catalog:{catalogId}` donde corresponda, dejando un lock global corto o índice único sólo para crear/cambiar nombre o prefijo.
  - Para `BC1-A` en el listado de catálogos, elegir una de dos:
    - **Opción recomendada (conserva intacto el tacho apagado con su motivo de `BC1-A`):** mantener al escribir una tabla relacional indexada `BusinessFormCatalogReferences` para que calcular `deletion` de las 20 filas sea una consulta indexada `O(1)` por catálogo y deje de ser un chequeo pesado (cumple R1, R2 y R3 sin cambiar la pantalla aprobada el 2026-12-08).
    - **Alternativa (estrictamente a pedido según R4):** que el listado no traiga `uses` detallados por fila y el chequeo completo corra recién al abrir «Borrar» (mostrando el bloqueo dentro del diálogo de confirmación, flujo que `BC1-A` ya tiene implementado para el `409 Forms.Catalog.InUse`).

### 5.6. `presentationCheck` sobre las 10.000 opciones incluido siempre en `GET /api/forms/catalogs/{id}`
- **Dónde está hoy:** [`formularios.md:968`](../features/formularios.md) (*«`presentationCheck.cultures` del detalle y de los recibos de guardado e importación»*).
- **Con qué choca:** con **R3** y **R4**. Exige que cada `GET /api/forms/catalogs/{id}` evalúe y formatee en ambos idiomas las 10.000 opciones activas y sus catálogos fuente (y además el front reutiliza ese mismo `GET` sólo para mostrar el nombre de un catálogo en `CatalogQuestionName` y `CatalogExtraFieldInput`).
- **Cambio requerido en la regla actual:** guardar el resultado de `presentationCheck` y `valuesCount` por campo al confirmar cambios/importaciones del catálogo (cuando ya se leen y validan sus opciones), y agregar una lectura liviana de resumen/nombres de catálogos por lote para los componentes que no editan el catálogo.

### 5.7. Conteo global `missing` acoplado a cada página y orden de `GET /api/forms/person-data`
- **Dónde está hoy:** [`formularios.md:960`](../features/formularios.md) (*«Además de la página, `GET /api/forms/person-data` devuelve `missing`: para cada dato activo… cuántas personas de todo el conjunto filtrado (la misma búsqueda, no sólo la página) no lo tienen cargado»*).
- **Con qué choca:** con **R3** y **R7**. Obliga a recalcular el cruce `Atributos × Todos los usuarios` en cada cambio de página (`page=2`, `page=3`) o de columna de orden, cuando paginar ni ordenar cambian cuántos faltantes hay en el padrón filtrado.
- **Cambio requerido en la regla actual:** mover `missing` a una consulta secundaria independiente (`GET /api/forms/person-data/missing?search=…`, sólo para atributos usados), cacheada por `search` para que paginar y ordenar lean únicamente las 20 filas de la tabla.

### 5.8. Autoguardado por claim en `RoleManager` y prohibición absoluta de `ExecuteDelete` en el núcleo + purga en `ClaimNextAsync`
- **Dónde está hoy:** [`backend.md:100, 111, 160`](../architecture/backend.md) (*«`UserManager` y `RoleManager` autoguardan (no se toca `AutoSaveChanges`) dentro de la transacción, con un savepoint por guardado»*; *«el núcleo no usa `ExecuteUpdate`/`ExecuteDelete`»*; *«Al reservar se borran los vencidos bajo `delivery-retention:expired`»*) y [`Infrastructure/Persistence/AGENTS.md:9-10`](../../src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md).
- **Con qué choca:** con **R2**, **R3** y **R8**. Genera 36+ `SaveChangesAsync` + `SAVEPOINT` al guardar un rol y obliga a cargar a memoria filas vencidas con blobs cifrados (`ToListAsync` + `RemoveRange`) dentro de cada reserva de envío de la cola.
- **Cambio requerido en la regla actual:** permitir en `RoleRepository` actualizar `dbContext.RoleClaims` por conjunto dentro de la `UnitOfWork` (un único `SaveChangesAsync`), habilitar en `TransactionBoundaryTests` una lista cerrada `CoreBulkDeleteOwners` únicamente para entidades técnicas que **no** son `IAuditable` ni `ISoftDeletable` (`QueuedDelivery`, ítems al borrar un catálogo sin uso), y retirar `DeleteExpiredAsync` de `ClaimNextAsync` dejándolo sólo en `QueuedDeliveriesRetentionJob` (Hangfire).

### 5.9. Espera sondeada de 5 s en el alta de Soporte y llamada sincrónica a Jira en `POST /api/helpdesk/refresh`
- **Dónde está hoy:** [`premisas-de-la-plantilla.md`](../architecture/premisas-de-la-plantilla.md) (fila 32), [`soporte.md:160-163, 296-306`](../features/soporte.md), [`ADR 0036`](../decisions/0036-soporte-como-modulo-opcional.md) (fase 2) y [`BackgroundPollingTests.cs:14-15`](../../tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingTests.cs) (`RequestBoundWaitServices`).
- **Con qué choca:** con **R4**, **R6** y **R7**. Retiene abierto el `POST /api/helpdesk/requests` hasta 5 s ejecutando 11 `SELECT` en bucle (pese a responder `202` y tener sondeo en el front), ejecuta en `POST /api/helpdesk/refresh` búsquedas JQL + `N + 1` llamadas a `/comment` de Jira adentro del request HTTP del usuario, y al responder `204` sin indicar si hubo novedades fuerza al front a re-pedir lista y detalle en cada clic de fila.
- **Cambio requerido en la regla actual:** quitar la espera de 5 s del alta y retirar `RequestBoundWaitServices` de `BackgroundPollingTests`; en `refresh`, respetar estrictamente la ventana de 1 min también cuando viene `requestId` en navegación de lista, encolar la sincronización pesada en Wolverine (o paginar sin N+1) y devolver `{ changed: boolean }` para que el front invalide sólo si cambió algo.

### 5.10. Espera de `/api/settings/presentation` antes de pedir listados en el front y orden de `UseRequestLocalization` en el back
- **Dónde está hoy:** [`ArquitecturaBaseFront/docs/architecture.md:239`](../../../ArquitecturaBaseFront/docs/architecture.md) (*«`shared/api/presentation.ts` consume `/api/settings/presentation`; usuarios y roles la esperan si la URL omite tamaño»*) y [`backend.md:76, 263`](../architecture/backend.md) (`UseRequestLocalization` lee `ISystemSettingsService` y en `Program.cs` corre antes de `UseGlobalRequestLimits`).
- **Con qué choca:** con **R7** y **R8**. En el front frena la primera consulta de casi todos los listados detrás de `/api/settings/presentation`, cuando [`backend.md:267`](../architecture/backend.md) ya garantiza que si el cliente omite `pageSize`, el servidor aplica `DefaultPageSize` y lo devuelve en `PagedResult<T>`. En el back, una ráfaga sin `Accept-Language: es|en` con Redis caído golpea PostgreSQL antes del limitador global de concurrencia.
- **Cambio requerido en la regla actual:** en `architecture.md`, dejar de esperar `presentation` para disparar la primera página cuando la URL no trae `pageSize` (mandar `pageSize` omitido y sincronizar el tamaño devuelto por el servidor); y en `Program.cs` / `backend.md`, ubicar `UseGlobalRequestLimits` delante de `UseRequestLocalization`.
