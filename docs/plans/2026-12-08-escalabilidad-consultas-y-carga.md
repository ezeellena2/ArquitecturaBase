# Plan maestro y épica `EC`: escalabilidad, consultas, locks, caché y carga bajo volumen

- **Fecha:** 2026-12-08
- **Estado:** EC-1 a EC-10 programados, en `main` y publicados en las instalaciones de clientes. El detalle de cada uno está en el [seguimiento](#4-seguimiento-de-tickets-de-la-épica).
- **Origen:** [Revisión independiente de consultas, carga, async y caché](../reviews/2026-12-08-antigravity-consultas-y-carga.md).
- **Diseño técnico de referencia (archivos, esquemas SQL, índices, locks, claves Redis y tests):** [`docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`](../specs/2026-12-08-escalabilidad-consultas-y-carga-design.md).
- **Repositorios alcanzados:** `ArquitecturaBase` (backend .NET 10 + EF Core 10 + PostgreSQL + Redis + Wolverine + Hangfire) y `ArquitecturaBaseFront` (SPA React 19 + TanStack Query 5).

---

## 1. La Épica (`EC` · Escalabilidad, consultas, locks, caché y carga bajo volumen)

### 1.1. Texto listo para la Épica en Jira (`AB`)

- **Título:** `EC · Escalabilidad, consultas SQL, locks, caché Redis y carga del front bajo volumen`
- **Resumen ejecutivo:**
  La plantilla hoy responde rápido en instalaciones chicas, pero el relevamiento completo sobre código real ([2026-12-08-antigravity-consultas-y-carga.md](../reviews/2026-12-08-antigravity-consultas-y-carga.md)) detectó cuellos de botella estructurales que degradan severamente los tiempos de respuesta, la memoria RAM y la concurrencia cuando una empresa acumula miles de usuarios, cientos de formularios, decenas de miles de respuestas, catálogos de 10.000 opciones y decenas de operadores conectados al mismo tiempo:
  1. Escaneos recursivos JSONB + regex sobre 10 tablas enteras (`ListUsesAsync` + `FindUsageCounts`) al listar, abrir o borrar catálogos.
  2. Materialización repetida en memoria C# de catálogos enteros (`ListAllItemsAsync` de 10.000 filas + `K × 10.000` fuentes) y ráfagas de pedidos ansiosos en editores y desplegables cerrados.
  3. Sondeo cada 5 s en el chat de WhatsApp sin índices de orden/correlación, con conteos muertos, 12–16 consultas por hilo y el filtro «Requieren persona» aplicado en memoria sobre una sola página.
  4. `Seq Scan` global en Tablero y Facetas de respuestas por omisión de `DefinitionId`, ausencia de índices por valor en `BusinessFormRecordValues`, conteos descartados en `records/counts` y exportación Excel que ejecuta ~500 consultas y arma un DOM `ClosedXML` entero en RAM.
  5. Llamadas SQL síncronas bloqueantes (`AdvisoryLockExtensions.AcquireAdvisoryLocks` + `DurableMessageStore.TryEnqueue`) sin `CancellationToken`, barrido sin tope de `QueuedDeliveries` vencidos en cada reserva y falta de índices de cuota en `UserInvitations`.
  6. Un único advisory lock global `"forms:definitions"` que serializa capturas de respuestas, aprobaciones y ediciones de todos los formularios de la instalación.
  7. Llamadas sincrónicas N+1 a Jira dentro del request HTTP del usuario en Soporte, amplificación ×4 de pedidos por clic, espera activa de 5 s en el alta y descarga completa a RAM de videos de hasta 100 MiB anulando HTTP 206.
  8. Falta de índices en `AspNetUsers`, conteos de 50 roles × N usuarios descartados en `/usuarios`, carga completa de roles en `PermissionDelegationGuard` y 36+ `SAVEPOINT` al guardar permisos de un rol.
  9. `Seq Scan` de `AiAssistantTurns` en Consumo, llamadas en vivo sin caché ni semáforo a Meta/OpenAI/Anthropic en montajes o `Alt + Tab`, 150–400+ consultas N+1 en candidatos del asistente y bloqueo del compositor de Inicio en refetches de foco.
  10. Lock de escritura en PostgreSQL en cada lectura de un ticket WSAA válido de ARCA, imágenes públicas de marca que saltean Redis y abren Azure Blob antes del `304 Not Modified`, y `FolderFormsDialog` que pagina en bucle toda la base antes de abrir.

- **Criterio de cierre de la Épica («Hecho cuando»):**
  - Cero llamadas SQL o LINQ síncronas sobre `DbContext` en toda la solución, verificado automáticamente por `ArchitectureTests`.
  - Ninguna pantalla ni desplegable carga catálogos completos (`ListAllItemsAsync`) en caminos interactivos paginados ni ejecuta escaneos JSONB de respuestas históricas para pintar grillas o cabeceras.
  - Cada formulario bloquea su propia identidad (`forms:definition:{id}`) al capturar, corregir, aprobar o editar; el lock global queda reservado exclusivamente a unicidad de nombre/prefijo.
  - Todas las consultas de listados, cuotas, tableros, chat y consumo tienen índices respaldados en `Configurations/` y pruebas de integración que acotan la cantidad de comandos SQL (`SqlCommandCounterInterceptor`) y verifican planes sin `Seq Scan` en tablas de volumen.
  - Ningún request HTTP de usuario bloquea esperando sincronizaciones N+1 de Jira, y los videos de Soporte reproducen en streaming HTTP 206 sin bajar el archivo entero a un `Blob`.
  - Los singletons de configuración de módulos y lecturas repetidas de proveedores externos (consumo Meta, `createmeta` Jira, ticket WSAA vigente y feeds paramétricos de ARCA, marca pública) usan `RedisCache` según el [ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md) con degradación limpia a base según el [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md) (manteniendo los permisos fuera de Redis).
  - Las suites completas del backend (`dotnet build` con 0 advertencias y `dotnet test`) y del front (`tsc -b`, `npm run lint`, `npm run test` y escenas visuales afectadas) quedan en verde en `main`.

### 1.2. ¿Requiere tableros nuevos en el lienzo de diseño?

**No.** Ninguno de los 10 tickets introduce pantallas nuevas ni cambia el diseño visual aprobado ([visual-baseline.md](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md)):
- Se conservan intactos `Public Sans`, colores Campo, medidas, `Surface`, `FilterBar`, `DataTable`, `SidePanelFrame`, `PhotoViewer` y la pieza única `Picker` (que **ya soporta** en `src/shared/ui/Picker.tsx` `multiple`, `selectedOptions`, `search`, `onSearchChange`, `onLoadMore` y `onOpenChange`).
- En Soporte (`EC-8`), el botón «Actualizar», la tabla y el visor `PhotoViewer` conservan exactamente su aspecto y textos aprobados (`SO1`, `SO6-A`, `SO7-A`, `SO32`); sólo cambia cómo viajan la sincronización y el stream de video por debajo.

### 1.3. Qué va a un chat y qué podría ir al bot

Siguiendo [`docs/guides/bot-de-desarrollo.md`](../guides/bot-de-desarrollo.md#qué-va-al-bot-y-qué-va-a-un-chat):
- **Van a un chat (1 ticket = 1 chat dedicado):** `EC-1` a `EC-10`, porque cruzan repositorios (`back` + `front`), incluyen migraciones de EF Core, tocan `RedisCache`, advisory locks o adaptadores externos (Jira, Meta, ARCA, Blob).
- **Subtareas opcionales aptas para el bot** si se quisiera separar algún ajuste aislado de un solo repo sin migración: p. ej. el fix puro de `QueryableExtensions` (`NULLS LAST`) o tests de arquitectura aislados; sin embargo, mantener los 10 tickets cohesivos de punta a punta en 10 chats evita choques de archivos.

### 1.4. Orden de ejecución, dependencias y paralelismo entre tickets

| Orden | Ticket | Título corto | Repos | Migración EF | Depende de | ¿Paralelizable con…? |
|---|---|---|---|---|---|---|
| 1 | **EC-1** | Núcleo async, colas durables, `/api/me`, cuotas y `304` de marca | Back + Front | Sí (índices `UserInvitations` y `LoginAudits`) | — | `EC-9` (si no se solapan migraciones al commitear) |
| 2 | **EC-2** | Usuarios y Roles a escala (`5.000+` cuentas, `0 SAVEPOINT`) | Back + Front | Sí (índices `AspNetUsers`) | `EC-1` (memoización `UserReader`) | `EC-5` |
| 3 | **EC-3** | Lock por formulario (`forms:definition:{id}`), índices base y menú | Back + Front | Sí (índices `FormDraftChanges`, `BusinessFormRecords`, `BusinessFormActionRuns`) | — | `EC-2` (coordinando cadena de migración) |
| 4 | **EC-4** | Tablero, Filtros, Detalle de respuestas y `FolderFormsDialog` paginado | Back + Front | Sí (índices por valor en `BusinessFormRecordValues`) | `EC-3` | `EC-8`, `EC-9` |
| 5 | **EC-5** | Exportación Excel en streaming (`OpenXmlWriter`) y multipart sin LOH | Back | No | `EC-3` | `EC-4`, `EC-8`, `EC-9` |
| 6 | **EC-6** | Catálogos 1: tabla `BusinessFormCatalogReferences` y fin de `ListUsesAsync` | Back + Front | Sí (tabla `BusinessFormCatalogReferences` + backfill) | `EC-3` (locks de Formularios) | `EC-8`, `EC-9`, `EC-10` |
| 7 | **EC-7** | Catálogos 2 y Datos de Personas: fin de `ListAllItemsAsync` y editores perezosos | Back + Front | Sí (columnas/metadatos livianos si aplica, o sin migración) | `EC-6` | `EC-8`, `EC-9`, `EC-10` |
| 8 | **EC-8** | Soporte y Documentos: Jira en segundo plano, caché y video streaming 206 | Back + Front | Sí (índices `HelpdeskRequests` y `FormReceivedDocuments`) | — (usa Wolverine/Hangfire de MW5–MW7 ya cerrados) | `EC-4`, `EC-5`, `EC-6` |
| 9 | **EC-9** | Chat y Asistente de WhatsApp bajo carga de operadores | Back + Front | Sí (índices `WhatsAppContacts`, `WhatsAppOutgoingMessages`, `WhatsAppAssistantRequests`) | — | `EC-4`, `EC-5`, `EC-6` |
| 10 | **EC-10** | Asistente de IA, Consumo y ARCA (índices, loteo N+1 y caché Redis) | Back + Front | Sí (índices `AiAssistantTurns` y `ArcaVouchers`) | `EC-7` (reúsa catálogos por lote en `FormAssistantCandidatePolicy`) | `EC-8`, `EC-9` |

> **Regla para migraciones en paralelo:** todas las migraciones viven en la cadena única de `Infrastructure/Persistence/Migrations/` (`ApplicationDbContextModelSnapshot.cs`). Nunca dos chats generan una migración al mismo tiempo: si dos chats corren en paralelo, sólo uno tiene migración EF o el segundo la genera después del commit del primero.

---

## 2. Decisiones transversales (`EC-D1` a `EC-D10`) y ADR propuestos (`0044` y `0045`)

### 2.1. Decisiones transversales

- **`EC-D1` · Prohibición total de SQL y LINQ síncrono en persistencia:** se retira `AdvisoryLockExtensions.AcquireAdvisoryLocks` (síncrono) y `IEmailQueue`/`IWhatsAppSendQueue` pasan a `TryEnqueueAsync(..., CancellationToken)`. Un test nuevo en `ArchitectureTests` (`SynchronousPersistenceCallTests`) prohíbe `Database.ExecuteSql`, `ExecuteSqlRaw`, `SaveChanges(` y operadores `System.Linq.Queryable` síncronos (`Count`, `LongCount`, `Any`, `All`, `First*`, `Single*`, `ToList`, `ToArray`) fuera de árboles de expresión `Expression<Func<...>>`.
- **`EC-D2` · Partición de locks en Formularios:**
  - `FormAdvisoryLockKeys.Definitions` (`"forms:definitions"`) queda **únicamente** para reservar unicidad global de nombre o prefijo al crear un borrador, renombrar o cambiar prefijo, y en la purga de tombstones huérfanos.
  - Nuevo `FormAdvisoryLockKeys.Definition(Guid definitionId)` (`$"forms:definition:{definitionId:N}"`) para serializar numeración (`NextRecordNumber`), captura, corrección, anulación, decisiones de aprobación, guardado de borrador/reglas/PDF/sugerencias, publicación y ciclo de vida **de ese formulario**, sin bloquear a los demás formularios.
  - Orden determinista obligatorio cuando una transacción necesite varios locks (`FormsTransactionContribution`): `forms:request:*` → `forms:definitions` (sólo si cambia nombre/prefijo) → `forms:definition:{id}` (ordenados por `Ordinal` si hubiera más de uno) → `forms:catalog-key:*` → `forms:catalog:{id}` (ordenados) → `forms:capture:*` → `forms:folders`.
- **`EC-D3` · Tabla indexada `BusinessFormCatalogReferences` con backfill idempotente:**
  - En lugar de abrir JSONB recursivos sobre formularios, reglas y respuestas en cada `GET`, una tabla `BusinessFormCatalogReferences` registra qué objetos apuntan a cada catálogo (`CatalogId`, `TargetKind`, `TargetId`, `SubTargetId`, `CountsAsActiveUsage`, `FieldId`).
  - Se mantiene transaccionalmente dentro del mismo `IUnitOfWork.ExecuteInTransactionAsync` de cada escritura dueña (para respuestas capturadas, basta una referencia idempotente `ON CONFLICT DO NOTHING` por `(CatalogId, TargetKind='FormRecord', TargetId=DefinitionId)` más el campo/catálogo usado, porque una vez que un formulario tiene respuestas con ese catálogo, el catálogo nunca vuelve a ser «nunca usado»).
  - Un participante `IDatabaseSeedParticipant` (`FormCatalogReferenceBackfillSeeder`) puebla de forma idempotente cualquier instalación existente al arrancar, cubriendo también convivencia durante un despliegue.
- **`EC-D4` · Prohibición de `ListAllItemsAsync` en caminos interactivos o paginados:** `IFormCatalogReader.ListAllItemsAsync` sólo puede usarse en la exportación completa del catálogo (`/export`) y en la aplicación de una importación completa (`/imports`). Para páginas de opciones, validaciones puntuales, grupos y editores se agregan métodos acotados en `IFormCatalogReader`: `ListItemsByIdsAsync(catalogId, itemIds)` / `ListItemsByIdsAsync(itemIds)` y `ExistsActiveItemAsync(catalogId, itemId)`.
- **`EC-D5` · Conteos de filtros que la UI no muestra (`FO1-A`):** donde el diseño vigente eliminó las cantidades de los desplegables (`UsersFilterBar`, `ResponseFacetControl`, chips de bandeja de `WhatsAppChatPage`, `facets` no consumido de `FormsPage`), el backend **no ejecuta** los `COUNT(*)` correlacionados muertos. Si un contrato existente expone una propiedad requerida por compatibilidad temporal con cohortes, se reemplaza junto con el guard Zod y las cohortes exportadas del front en el mismo ticket (regla de `AGENTS.md`: producto propio sin consumidores externos).
- **`EC-D6` · Caché compartido en Redis con degradación limpia ([ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md) + [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)):**
  - Todo caché nuevo usa exclusivamente `RedisCache.GetOrCreateInOwnScopeAsync`.
  - **Singletons de configuración interna** (`WhatsAppSettings`, `BusinessFormsSettings`, metadata no secreta de `AiConnection`, `AiBusinessInformation`, `WhatsAppAssistantAgent` principal, `HelpdeskSettings`): TTL 60–300 s, invalidación post-commit en su `*Service.UpdateAsync`, y `catch (Exception ex) when (RedisCache.IsUnavailable(ex))` con lectura directa a PostgreSQL para que sin Redis la app siga funcionando (ADR 0032). Las escrituras bajo lock siguen leyendo del repositorio en PostgreSQL.
  - **Lecturas repetidas de proveedores externos** (consumo mensual de Meta `WhatsAppPricingAnalyticsClient`, `createmeta`/prioridades de Jira, ticket WSAA vigente de ARCA, feeds paramétricos WSFEv1 `ArcaStructuredCatalogFeed` y listado corto de puntos de venta): usan la sobrecarga con predicado `keep` para no cachear fallas transitorias; si Redis no responde, caen al camino actual o lectura `AsNoTracking` (`FindTicketAsync` en WSAA).
  - **Permisos de usuarios:** siguen **sin caché en Redis** (ADR 0032), memorizados por scope HTTP en `PermissionService`. Se agrega memorización análoga por scope HTTP para `ActorStatus` / lectura repetida del usuario actual (`UserReader`) fuera de transacciones de escritura.
- **`EC-D7` · Exportación XLSX en streaming:** `ClosedXmlFormWorkbookWriter` migra de construir un `XLWorkbook` entero en memoria a escritura secuencial forward-only con `DocumentFormat.OpenXml.OpenXmlWriter` (`DocumentFormat.OpenXml` ya es dependencia transitiva de `ClosedXML`, fijando versión explícita en `Directory.Packages.props` si se referencia directo), recibiendo un flujo/enumerador de lotes desde `FormExportService` hacia un archivo temporal o `FileStream`/`Pipe` acotado, manteniendo memoria constante `O(tamaño de lote)` incluso para 100.000 filas.
- **`EC-D8` · Sincronización con Jira fuera del request HTTP (enmienda del ADR 0036 fase 2):**
  - `POST /api/helpdesk/refresh` deja de llamar a Jira sincrónicamente con N+1 llamadas en el hilo del usuario.
  - Se incorpora una cola local secuencial de Wolverine `helpdesk-sync` (`HelpdeskSyncPending`) más un job recurrente liviano en Hangfire (`helpdesk-jira-sync`, cada 2 minutos cuando el módulo está activo y hubo actividad o tickets abiertos).
  - `POST /api/helpdesk/refresh` pasa a ser no bloqueante: si la ventana de 1 minuto está vencida (o el `requestId` abierto venció su minuto), agenda `HelpdeskSyncPending` en Wolverine y devuelve de inmediato `{ syncRevision, pending: true }`; `HelpdeskPage` sólo invalida lista/detalle cuando `syncRevision` sube, eliminando tanto el bloqueo contra Jira como los 4 requests por clic.
- **`EC-D9` · Streaming HTTP 206 de videos en Soporte sin tokens en URL ni SAS al navegador:**
  - Para que `<video>` use `Range: bytes=...` (HTTP 206) sobre `'self'` (permitido por `media-src 'self' blob:` en `SecurityHeadersExtensions.cs:65`) sin exponer el Bearer token en la URL ni entregar un SAS de lectura de Azure Blob:
  - Al abrir un video en el visor, el front pide `POST /api/helpdesk/requests/{id}/captures/{fileId}/playback` (autenticado con `Authorization: Bearer`). El servidor autoriza con `HelpdeskAccessPolicy` y emite una cookie `HttpOnly; Secure; SameSite=Strict; Path=/api/helpdesk/requests/{id}/captures/{fileId}; Max-Age=600` firmada con `IDataProtectionProvider` (`Purpose: "Helpdesk.VideoPlayback.v1"`, atada a `(ActorUserId, RequestId, FileId, ExpiresAtUtc)`).
  - `GET /api/helpdesk/requests/{id}/captures/{fileId}` acepta autenticación Bearer habitual (para capturas PNG/JPG y botón «Descargar») **o**, exclusivamente para el video de esa ruta exacta, la cookie de reproducción vigente revalidando `HelpdeskAccessPolicy` e `IPermissionService` en cada chunk `206 Partial Content`.
- **`EC-D10` · Guardias automáticas de consultas y pedidos:**
  - En `tests/ArquitecturaBase.Api.IntegrationTests/Support/`: `SqlCommandCounterInterceptor` (`DbCommandInterceptor` que cuenta comandos ejecutados y captura SQL por scope de request) y helper `ExplainPlanAssert` (`EXPLAIN (FORMAT JSON)` prohibiendo `Seq Scan` en tablas sembradas por encima del umbral del planificador).
  - En `ArquitecturaBaseFront/src/test/`: contador de requests MSW por ruta para fijar presupuestos máximos de llamadas HTTP al montar páginas y abrir diálogos.

---

### 2.2. Borradores de ADR estructurales (se guardan en `docs/decisions/` al abrir sus tickets)

#### ADR 0044 (aceptada en `EC-3`, rige desde `EC-3` y `EC-6`) — Índice transaccional de referencias de catálogos, locks por definición y lecturas acotadas en Formularios

- **Estado:** Aceptada, 2026-12-08 ([ADR 0044](../decisions/0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md); complementa el [ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md), el [ADR 0008](../decisions/0008-nombres-de-repositorios-y-lectores.md) y el [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
- **Contexto:** Formularios concentró todas sus escrituras bajo un único advisory lock `"forms:definitions"`, calculó el uso y la posibilidad de borrado de catálogos escaneando recursivamente columnas JSONB y textos de 10 tablas en cada lectura (`FindUsageCounts` y `ListUsesAsync`), y materializó catálogos completos de hasta 10.000 opciones (`ListAllItemsAsync`) para resolver etiquetas de catálogos fuente, chequeos de presentación y opciones de reglas/sugerencias. Con miles de respuestas y decenas de usuarios concurrentes, las lecturas degradan a `O(toda la base)` y las capturas de distintos formularios se bloquean entre sí.
- **Decisión:**
  1. Particionar la concurrencia de Formularios por agregado: `"forms:definitions"` protege sólo nombres y prefijos globales; `"forms:definition:{id}"` serializa numeración, captura, aprobaciones, reglas y versiones de cada formulario individual.
  2. Persistir y mantener transaccionalmente la tabla `BusinessFormCatalogReferences` en cada escritura que vincule o desvincule un catálogo (con backfill idempotente en arranque mediante `IDatabaseSeedParticipant`), resolviendo conteos de uso y bloqueos de borrado por índices B-Tree sin abrir JSONB históricos en lecturas.
  3. Prohibir la carga completa de opciones (`ListAllItemsAsync`) fuera de exportación e importación masiva: toda página, combo, vista previa o validación resuelve únicamente los identificadores requeridos o delega en búsqueda paginada en servidor.
- **Consecuencias:** las lecturas de catálogos, editores y carga de respuestas pasan a tiempo y memoria `O(página)`; las capturas concurrentes en distintos formularios escalan en paralelo; cada nuevo consumidor que guarde una referencia a un catálogo debe actualizar `BusinessFormCatalogReferences` a través de `FormCatalogReferenceRecorder` (verificado por tests de paridad de usos).

#### ADR 0045 (aceptada, rige desde `EC-8`) — Sincronización de Jira en segundo plano y streaming HTTP 206 de videos en Soporte

- **Estado:** Aceptada, 2026-12-09 ([ADR 0045](../decisions/0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md)). Enmienda la fase 2 y la fase 3 del [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md) y aplica el [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md).
- **Contexto:** La fase 2 del ADR 0036 ejecutaba la sincronización con Jira (búsqueda JQL más N+1 lecturas de comentarios) de forma sincrónica dentro de `POST /api/helpdesk/refresh` en cada apertura de `/soporte` y en cada clic de fila, y el alta retenía el POST HTTP durante 5 s sondeando PostgreSQL. A su vez, el visor del front descargaba videos de hasta 100 MiB completos a un `Blob` en memoria porque `<video>` no envía `Authorization: Bearer`, anulando el soporte `206 Partial Content` del backend.
- **Decisión:**
  1. Mover toda llamada de sincronización con Jira a la cola secuencial `helpdesk-sync` de Wolverine (despertada a pedido por `POST /api/helpdesk/refresh` respetando la ventana mínima de 1 minuto) más un job recurrente de Hangfire (`helpdesk-jira-sync`), devolviendo al cliente `syncRevision` para refrescar queries únicamente cuando cambiaron datos persistidos, y retirar la espera activa `WaitForTicketAsync` del alta.
  2. Habilitar reproducción de video en streaming `206 Partial Content` sobre `'self'` mediante una cookie `HttpOnly` firmada con Data Protection, acotada al `Path` exacto del adjunto y de corta duración (10 min), emitida por `POST .../playback` bajo autorización Bearer y revalidada con `HelpdeskAccessPolicy` en cada rango, sin exponer tokens en URLs ni SAS de lectura de Azure Blob.
- **Consecuencias:** abrir o recorrer pedidos en `/soporte` nunca espera a Jira ni duplica lecturas sin cambios; el alta responde `202 Accepted` de inmediato; y un video de 100 MiB comienza a reproducirse desde el primer rango sin cargarse entero en la RAM del navegador.

---

## 3. Mapa de Features, Reglas, Premisas y Documentos a actualizar

Siguiendo [`docs/AGENTS.md`](../AGENTS.md) y [`auditar-documentacion.md`](../guides/auditar-documentacion.md), **las reglas funcionales, premisas e instrucciones por carpeta no se modifican antes que el código**: cada ticket actualiza sus fuentes canónicas **en el mismo cambio en que deja implementado y probado el comportamiento**.

| Fuente documental | Qué se actualiza y en qué ticket |
|---|---|
| `docs/decisions/0044-*.md`, `0045-*.md` y `docs/decisions/README.md` | Guardar y marcar `Aceptada` la `0044` en **EC-3 / EC-6** y la `0045` en **EC-8** (actualizando la nota de enmienda en la fila de `0036` y `0039`). |
| `docs/architecture/backend.md` | **EC-1:** prohibición explícita de SQL/LINQ síncrono (`SynchronousPersistenceCallTests`), orden de `UseGlobalRequestLimits` antes de localización y memorización scoped de usuario activo. **EC-3:** orden de locks por agregado vs. lock global de unicidad. **EC-5:** regla de streaming en exportaciones y validación previa a I/O de archivos multipart. |
| `docs/architecture/premisas-de-la-plantilla.md` | **EC-1 / EC-3 / EC-6 / EC-7 / EC-8 / EC-10:** actualizar filas de persistencia/paginado (prohibición de materializar catálogos completos en lecturas, `NULLS LAST` sin subconsulta doble), caché Redis de singletons/proveedores externos con fallback a BD (ADR 0009 + 0032), locks por definición y streaming de archivos/exportaciones. |
| `docs/features/identidad.md` y `docs/features/administracion.md` | **EC-1:** índices de cuotas en `UserInvitations`/`LoginAudits`, encolado `TryEnqueueAsync`, purga horaria exclusiva en Hangfire y `304` de marca desde Redis. **EC-2:** índices de `AspNetUsers`, opciones livianas de filtros sin conteos muertos y guardado atómico de permisos de un rol sin savepoints por claim. |
| `docs/features/formularios.md`, `formularios-persistencia.md`, `formularios-servicios.md`, `formularios-borde-http.md`, `formularios-pruebas-*.md` | **EC-3:** `forms:definition:{id}` vs. `forms:definitions` e índices de borradores/respuestas/acciones. **EC-4:** índices por valor en `BusinessFormRecordValues`, facetas sin conteos muertos y detalle `canCorrect` liviano. **EC-5:** exportación XLSX en streaming y subida multipart diferida. **EC-6:** `BusinessFormCatalogReferences`, backfill y endpoint de nombres de catálogos. **EC-7:** carga de `sourceIds` por página, `ValuesCount`/`PresentationCheck` sin `ListAllItemsAsync`, opciones paginadas en reglas/sugerencias y validación por PK en datos de personas. |
| `docs/features/soporte.md` | **EC-8:** consulta a Jira en segundo plano (`helpdesk-sync` + `helpdesk-jira-sync`), contrato `syncRevision` de `POST /api/helpdesk/refresh`, retiro de la espera de 5 s del alta, caché Redis de opciones de clasificación y endpoint `POST .../playback` para streaming 206 de video. |
| `docs/features/whatsapp.md` y `whatsapp-servicios.md` | **EC-9:** índices de bandeja/salientes/eventos, no leídos por secuencia, caché Redis de `WhatsAppSettings` y `WhatsAppAssistantAgent`, loteo de recibos en webhook y muestreo de métricas. **EC-10:** caché Redis con `keep` y semáforo en consumo de Meta (`GET /api/whatsapp/usage`). |
| `docs/features/inteligencia-artificial.md` y `docs/features/arca.md` | **EC-10:** índices de `AiAssistantTurns` (`SubmittedAtUtc` y `OwnerUserId`), caché Redis de metadata de conexión/negocio, sondeo escalar de cancelación, loteo de candidatos/purga; en ARCA, lectura rápida en Redis/`AsNoTracking` del ticket WSAA vigente, caché de feeds WSFEv1 e índices de secuencia/`IssuedOn` en `ArcaVouchers`. |
| `../ArquitecturaBaseFront/docs/architecture.md`, `docs/guides/premisas-de-desarrollo.md`, `docs/features/formularios-*.md`, `whatsapp-*.md`, `inteligencia-artificial-area.md` | **EC-1:** limpieza de `queryClient` en `onSessionExpired` y claves con `userId`. **EC-2:** apertura paralela en `UserEditDialog`. **EC-4 / EC-7:** regla transversal de `Picker` conectado a servidor (`onOpenChange` obligatorio antes de disparar queries de opciones en celdas, editores y facetas; búsqueda paginada en `FolderFormsDialog`). **EC-8:** reproducción de video por streaming en `PhotoViewer`/`RequestConversation` y refresco por `syncRevision`. **EC-9:** `?needsPerson=true` en servidor y `PrivateFormFilesScope` en chat. **EC-10:** `isPending` en compositor, limpieza de `accepted` y estabilidad de `useAiModels`. |
| `AGENTS.md` locales (ambos repos) y mapas de instrucciones | Actualizar en cada ticket los `AGENTS.md` cuyas responsabilidades cambian (cuidando el tope de 30 KB verificado por `InstructionChainSizeTests` e `instructionChainSize.test.ts`). |
| `docs/plans/README.md` y retiro final | Esta fila se agrega hoy; cada ticket marca su estado en la tabla de seguimiento de este plan; al cerrar `EC-10`, se ejecuta `docs/guides/auditar-documentacion.md` y este plan + su spec pasan a `docs/history/README.md`. |

---

## 4. Seguimiento de tickets de la Épica

| Ticket | Estado | Resumen |
|---|---|---|
| **EC-1** | Programado (2026-12-08) | Núcleo async, colas durables, `/api/me`, cuotas, orden de límites, `304` de marca y caché de sesión en front |
| **EC-2** | Programado (2026-12-08) | Usuarios y Roles a escala: índices `AspNetUsers`, fin de conteos muertos, `PermissionDelegationGuard` liviano y `0 SAVEPOINT` en roles |
| **EC-3** | Implementado y verificado localmente (2026-12-09) | Formularios: lock por definición (`forms:definition:{id}`), índices base, `NULLS LAST`, `FormSettingsCache` y menú/contadores. El caso de relecturas que también vence antes de EC-3 sigue con MW4 (AB-297). |
| **EC-4** | Verificado localmente (2026-12-09); el tablero y la búsqueda, arreglados el 2026-12-12 (AB-327) | Facetas al abrir, opciones sin conteo, etiquetas por definición, índices parciales por valor, selector de carpetas paginado y aviso del listado. El detalle VF1-A pasa el máximo de seis sentencias en Redis caliente. La revisión integral del 2026-12-12 (A4) midió que el tablero y la búsqueda de texto recorrían las respuestas y los valores de todos los formularios. Ahora cada junta del tablero y el `EXISTS` de la búsqueda llevan `DefinitionId`, con los índices que ya había. `FormDashboardQueryTests` lo exige con 2.000 respuestas propias mientras otro formulario pasa de 10.000 a 20.000, y el front ya no relee el tablero al volver el foco. |
| **EC-5** | Verificado localmente | Exportación paginada `63e943f9`, ZIP incremental `a28955f7` y multipart `b803de7f`. La exportación de 2.000 respuestas pasó el tope de 20 SQL y omitió las tablas de archivos para esa variante. El escritor emite bytes antes de consumir todas las filas. Las pruebas de multipart confirman el reintento idempotente y la validación previa de obligatorios. El aumento máximo observado de RAM residente durante una descarga fue de 5,00 MiB con 2.000 respuestas y de 7,66 MiB con 10.000. |
| **EC-6** | Verificado localmente | Índice de referencias `beb746db` y nombres en el detalle `76d7a6a2` / `b35a5871`, con el mapeo HTTP en `e8b5869a5`. PostgreSQL verificó backfill repetido y reversión conservando los datos. El listado y detalle pasaron el tope de 4 SQL con 200 formularios y 2.000 respuestas en el fixture integrado. `45c07795` conserva el seguimiento de EF para borrar entidades auditables bajo el lock del catálogo. |
| **EC-7** | Verificado localmente | Opciones paginadas por pregunta, historiales al abrir, apertura paralela por revisión y diseño PDF en una lectura. `950e4b518` y `af0e0fcdd` aplican el resumen SQL al chequeo de presentación y a la publicación. `636c47bb` acota la lectura de etiquetas fuente. Las cuatro rutas medidas con 5.000 opciones por catálogo quedaron entre 2 y 24 filas de resultado. Datos de Personas conserva los totales de faltantes al paginar. |
| **EC-8** | Verificado localmente | Confirmación local `aed5a46f`, capturas por stream `35081c22`, Jira en cola, `syncRevision` y video 206 `1993a0d6` / `53225980`. Pasaron 127 integraciones de Soporte y Documentos recibidos. `de66b34a` verificó el índice de relecturas. El refresco medido con Jira demorado en TestServer, PostgreSQL y Redis quedó por debajo de 50 ms en 240 solicitudes autenticadas calientes. La más lenta tardó 40,34 ms. |
| **EC-9** | Verificado localmente; la bandeja sin conteos y los avisos acotados, el 2026-12-12 (A2, AB-305) | `0abd3201` ejecuta un SELECT de recibos por lote de 50. `a9139da1` unifica el resumen de la bandeja. Pasaron la prueba de hasta seis SQL para el hilo de texto caliente, los planes de los índices, la lectura caliente de métodos de ingreso sin SQL y las 102 integraciones de WhatsApp. `dc14f211` ordena el arranque y cierre de la base del asistente en el arnés. Front `727b15e6` verifica el filtro paginado y `0ea06e6b` comparte miniaturas del alcance autorizado. A2 retiró `CountChatsAsync` y el `COUNT` del total: la bandeja lee una fila de más y devuelve `hasNext` (tablero PG1-A), con un solo SQL por página que lee a lo sumo 21 de 10.000 contactos; los avisos llegan sólo a quien le cambian la pantalla (`whatsapp.chat`, `whatsapp.thread` y `whatsapp.read-state`) y el front los agrupa en ventanas de 300 ms (front `bbaf194f`). |
| **EC-10** | Verificado localmente | Candidatas `b9a9bf4e`, de 124 SQL a un máximo de 12 en PostgreSQL para 30 formularios y tres catálogos. IA agrupa borrado y retención (`33091e3b`) y sondea cancelación con tres columnas (`98587766`). ARCA reutiliza puntos de venta (`4b20a42f`) y verificó planes reales. Meta acota concurrencia (`5737cb6d`). Front conserva datos y compositor al recuperar el foco. Pasaron 102 integraciones de IA y ARCA. |

La verificación conjunta de EC-5 a EC-10 compiló el backend con cero advertencias. Pasaron 276 pruebas de arquitectura,
8.837 unitarias y 768 integraciones seleccionadas, incluidas las de migraciones y de inventario de rutas. La pasada de
Formularios, Soporte e IA/ARCA se hizo en `af0e0fcd`, y la de WhatsApp con el arnés corregido en `dc14f211`. En el front,
`4ba74ed8` pasó TypeScript, lint, 65 pruebas de arquitectura, 804 pruebas funcionales y 19 escenas de navegador.

### Memoria de la exportación Excel (EC-5)

El 10/12/2026 se midieron tres descargas HTTP por tamaño sobre `5ee50617a`, en Release con TestServer, .NET 10.0.11 y
PostgreSQL/Redis de prueba. La ventana va desde antes del `POST` hasta el fin de la descarga. La preparación de los datos,
el calentamiento, la recolección previa y la reapertura del XLSX quedan fuera de la muestra. La RAM residente (RSS)
corresponde al proceso compartido de TestServer y el arnés. PostgreSQL y Redis se ejecutan en sus propios procesos.

| Respuestas | Filas de hoja | Pico de RSS muestreado | Mayor aumento de RSS desde el inicio de una descarga | SQL por descarga |
|---:|---:|---:|---:|---:|
| 2.000 | 4.000 | 396,25 MiB | 5,00 MiB | 20 |
| 10.000 | 20.000 | 410,32 MiB | 7,66 MiB | 60 |

Las seis descargas abrieron correctamente con ClosedXML. En este caso el libro no incluye columnas de archivos y no
hubo lecturas de las tablas de adjuntos. El arnés, las muestras de cada descarga y el log están en
`.artifacts/ec-cierre-mediciones/` (`run-ec5.ps1`, `ec5-results/ec5-{2000,10000}.json` y `ec5-run.log`).

### Filas devueltas por las consultas de catálogos (EC-7)

El 10/12/2026 se repitieron los cuatro recorridos HTTP con el mismo catálogo de 5.000 opciones y dos catálogos fuente de
5.000 cada uno. Cada opción propia apunta a etiquetas distintas de las dos fuentes. `FormEntryCatalogBudgetTests` captura
los comandos de cada petición que referencian `BusinessFormCatalogItems` y obtiene las filas de resultado con
`EXPLAIN (ANALYZE, FORMAT JSON, TIMING OFF)`. Se incluyen las filas devueltas a .NET por conteos y agregados. Las visitas
internas de PostgreSQL quedan fuera de esa métrica.

| Recorrido | `5ee50617a` | `636c47bb` | Tope |
|---|---:|---:|---:|
| `GET /api/forms/catalogs/{id}` | 3 | 3 | 50 |
| `GET /api/forms/entries/{formId}` | 8 | 6 | 50 |
| `GET .../options?page=1&pageSize=20` | 62 | 24 | 50 |
| `PUT /api/forms/person-data/{userId}` | 2 | 2 | 50 |

El exceso de la página venía de devolver 40 opciones fuente completas para sus textos. La proyección recupera sólo los
IDs y los textos de ambos idiomas, en una fila por fuente. La prueba comprueba las 20 opciones, sus etiquetas y el valor
guardado. `CatalogFullLoadBoundaryTests` protege los recorridos de lectura contra cargas completas.
El commit `636c47bb` compiló sin advertencias y pasó 70 integraciones, 8.837 pruebas unitarias y las 276 de arquitectura.
Los comandos de ejecución y las salidas están en `.artifacts/ec-cierre-mediciones/` (`run-ec7.ps1`,
`ec7-filas-baseline.log` y `ec7-results/filas.log`). Para reproducir ambos ensayos sobre los commits históricos, la
restauración usó `-p:NuGetAudit=false` sólo en los clones de prueba, ante avisos de NuGet publicados después del corte.

---

## 5. Detalle de cada Ticket y pedido listo para cada chat

### Ticket EC-1 · Núcleo async, colas durables, `/api/me`, cuotas, orden de límites, `304` de marca y caché de sesión

- **Hallazgos del informe que cierra:** Top 5 completo, Top 10 (imágenes de marca) y Sección 3.1 (#1, #4, #5, #6) + Sección 3.3 (#2, #3 parcial).
- **Problema:**
  1. `DurableMessageStore.TryEnqueue` bloquea hilos de Kestrel con `AdvisoryLockExtensions.AcquireAdvisoryLocks` (`ExecuteSql` síncrono sin `CancellationToken`) y `.Count(...)` síncrono bajo el lock global del canal (`delivery:email` / `delivery:whatsapp`).
  2. `DeliveryQueueService.ClaimNextAsync` ejecuta en cada reclamo `DeliveryRepository.DeleteExpiredAsync` (`ToListAsync()` sin tope cargando adjuntos cifrados), pese a que MW6 ya agregó `QueuedDeliveriesRetentionJob` en Hangfire.
  3. `UserInvitations` carece de índices `(Channel, SentAtUtc)` y `(SentBy, Channel, SentAtUtc)` para `EmailQuotaGuard` (y `(SentAtUtc)` para retención), y `LoginAudits` recorre intentos fallidos al buscar el último exitoso en `/api/me`.
  4. `GET /api/me` hace 6 consultas secuenciales y `UserReader.FindByIdAsync` se repite 2–3 veces por request en servicios que validan actor activo.
  5. `UseRequestLocalization` corre antes de `UseGlobalRequestLimits` en `Program.cs`, golpeando Redis/BD ante ráfagas sin `Accept-Language: es|en`.
  6. `GET /api/settings/brand/logo` e `/icon` leen PostgreSQL con tracking (salteando `SystemSettingsCache` en Redis) y abren el stream de Azure Blob **antes** de devolver `304 Not Modified`.
  7. En el front, `onSessionExpired` no limpia `queryClient`, `currentUserQueryKey` y `whatsAppChatQueryKey` no incluyen identidad del usuario, y `/perfil` encadena 3 requests en cascada usando un `current-user` de hasta 5 min de antigüedad.
- **Solución y alcance:**
  - **Back:**
    - Migrar `IEmailQueue`, `IWhatsAppSendQueue` y `DurableMessageStore` a `TryEnqueueAsync(..., CancellationToken)` con `AcquireAdvisoryLocksAsync` y `CountAsync`; eliminar `AdvisoryLockExtensions.AcquireAdvisoryLocks` síncrono.
    - Agregar `SynchronousPersistenceCallTests` en `ArchitectureTests` y `SqlCommandCounterInterceptor` + `ExplainPlanAssert` en `Api.IntegrationTests/Support/`.
    - Quitar `DeleteExpiredAsync` de `DeliveryQueueService.ClaimNextAsync` y acotar `DeliveryRepository.DeleteExpiredAsync(nowUtc, batchSize, ct)` con `ExecuteDeleteAsync` o `.Select(Id)` acotado en `QueuedDeliveriesRetentionJob`.
    - Migración EF aditiva: índices `(Channel, SentAtUtc)`, `(SentBy, Channel, SentAtUtc)` y `(SentAtUtc)` en `UserInvitations`; índice parcial `(UserId, OccurredAtUtc DESC) WHERE "Succeeded"` en `LoginAudits`.
    - Proyectar `GET /api/me` en `UserReader.FindProfileAsync` (1 consulta SQL para usuario + roles + login Google + último ingreso exitoso, bajando `/api/me` de 6 a 3 comandos SQL contando OpenIddict y `PermissionReader`) y memorizar por scope `FindActiveActorAsync` / lectura repetida en `UserReader` fuera de transacciones.
    - Mover `app.UseGlobalRequestLimits()` antes de `app.UseRequestLocalization()` en `Program.cs`.
    - En `SettingsController` + `BrandImageService`, resolver `Version` y clave desde `ISystemSettingsReader` (Redis) y cortar con `304 Not Modified` si `Request.Headers.IfNoneMatch` coincide con el ETag **antes** de abrir `IPrivateFileStore.OpenReadAsync` (y sin usar `SystemSettingsRepository` con tracking).
  - **Front:**
    - Ejecutar `queryClient.clear()` en `onSessionExpired` (`AuthProvider.tsx`), incluir `sub` en `currentUserQueryKey` y `userId` en `whatsAppChatQueryKey`.
    - En `ProfilePage.tsx`, refrescar `current-user` al montar (`refetchOnMount: "always"`) para no editar sobre `revision` vieja y lanzar `/account/login-methods` y `/api/me/whatsapp` en paralelo con esqueletos por tarjeta.
- **Criterios de aceptación:**
  - `SynchronousPersistenceCallTests` pasa en verde (con sus controles positivos/negativos).
  - `GET /api/me` ejecuta `<= 3` comandos SQL (`SqlCommandCounterInterceptor`).
  - `GET /api/settings/brand/logo` con `If-None-Match` vigente responde `304` con `0` consultas SQL y `0` llamadas a `IPrivateFileStore.OpenReadAsync`.
  - `EmailQuotaGuard` usa `Index Scan` en `UserInvitations`.
  - En `ProfilePage` y `AuthProvider`, tests Vitest+MSW verifican paralelismo al montar y limpieza total de caché ante `401`.

#### Pedido listo para el chat de `EC-1`

```markdown
## Ticket EC-1 · Núcleo async, colas durables, `/api/me`, cuotas, orden de límites, `304` de marca y caché de sesión

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `../ArquitecturaBaseFront/docs/architecture.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api`, `Api/Controllers`, `Api/Hosting`, `Application`, `Application/Services/{Auth,Delivery,Settings,Users}`, `Infrastructure`, `Infrastructure/{Caching,Delivery,Emails,Identity,Persistence}`, `Infrastructure/Modules/WhatsApp`, `tests/AGENTS.md`, `ArchitectureTests`, `Api.IntegrationTests`, y en el front `src/auth`, `src/features/profile`, `src/shared/api`).
4. La sección **Ticket EC-1** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-1** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD (tests en rojo primero) todo el alcance de **EC-1** (back, migración aditiva de índices, guardias `SynchronousPersistenceCallTests` y `SqlCommandCounterInterceptor`, front y actualización de `docs/architecture/backend.md`, `docs/features/{identidad,administracion}.md`, `AGENTS.md` afectados y la fila `EC-1` del plan). Cuidá `git status` en el checkout compartido: commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-2 · Usuarios y Roles a escala (`5.000+` cuentas, sin conteos muertos y `0 SAVEPOINT` en roles)

- **Hallazgos del informe que cierra:** Top 8 completo y Sección 3.3 (#1).
- **Problema:**
  1. `AspNetUsers` no tiene índices en `CreatedAtUtc`, `IsActive` ni `IsDeleted` (pese al comentario erróneo de `UserReader.cs:274`).
  2. `GET /api/users/filter-counts` corre 4 consultas pesadas de tabla entera (incluidas 50 subconsultas `COUNT(*)` por rol) para conteos que `UsersFilterBar.tsx` descarta por completo (`FO1-A`), y se re-ejecuta tras cada mutación de usuario por compartir el prefijo `["users"]`.
  3. `RoleReader.Project` calcula siempre `UserCount` sobre todos los usuarios y trae todos los `RoleClaims`; `PermissionDelegationGuard` llama `ListAllRolesAsync()` y filtra nombres en C# dentro de transacciones `POST/PUT /api/users` (y cuenta dos veces el rol `"User"`).
  4. `RoleRepository.SetRolePermissionsAsync` llama `RemoveClaimAsync`/`AddClaimAsync` en bucle con `AutoSaveChanges = true`, disparando 36+ `SaveChangesAsync`/`SAVEPOINT` (~110 comandos SQL) bajo `FOR UPDATE`, además de leer `GetClaimsAsync` dos veces; y `UserRepository.SetDisplayNameAsync` hace `UpdateAsync` aunque el nombre no haya cambiado.
  5. `UserDataSectionShell` + `UserEditDialog` piden dos veces `GET /api/users/{id}` en cascada y bloquean el montaje de `RolesField` (que pide `GET /api/roles` completo con conteos) y `PersonDataSection` (`person-attributes` con `gcTime: 0`).
- **Solución y alcance:**
  - **Back:**
    - Migración EF aditiva: índices parciales en `AspNetUsers`: `(CreatedAtUtc DESC, Id ASC) WHERE NOT "IsDeleted"` e `(IsActive, CreatedAtUtc DESC, Id ASC) WHERE NOT "IsDeleted"`.
    - Simplificar `GET /api/users/filter-counts` (o opciones de filtro) para devolver nombres de roles ordenados y `[7, 30]` en 1 sola consulta liviana a `AspNetRoles` sin escanear `AspNetUsers` (ajustando contrato + guard + cohortes del front).
    - Separar en `RoleReader` métodos livianos sin `UserCount`: `ListRolePermissionsByNamesAsync(names)` y `FindPermissionsByNameAsync(name)` para `PermissionDelegationGuard` (y en `GET /api/roles/paged` proyectar `PermissionCount` o códigos sin recalcular `UserCount` dos veces al ordenar).
    - En `RoleRepository.SetRolePermissionsAsync`, operar en lote sobre `dbContext.RoleClaims` (`RemoveRange` + `AddRange`) sin `AutoSaveChanges` por claim, dejando que el único `SaveChangesAsync` lo ejecute `UnitOfWork` (0 `SAVEPOINT`, 1 lectura de claims).
    - En `UserRepository.SetDisplayNameAsync`, no llamar `userManager.UpdateAsync` si `user.DisplayName == displayName`.
  - **Front:**
    - Cambiar la clave de opciones de filtro de usuarios a `["user-filter-options"]` (invalidada sólo al crear/renombrar/borrar roles, nunca al editar usuarios) y no bloquear `GET /api/users` detrás de `presentation` cuando `pageSize` o default ya está disponible.
    - En `UserDataSectionShell` y `UserEditDialog`, eliminar el doble `GET /api/users/{id}`, usar un catálogo liviano de roles y permitir `staleTime: 30_000, gcTime: 60_000` en `person-attributes` (acotado por actor/permisos/cultura).
- **Criterios de aceptación:**
  - `PUT /api/roles/{id}` con 35 permisos ejecuta `<= 8` comandos SQL y `0` `SAVEPOINT` (`SqlCommandCounterInterceptor`).
  - `GET /api/users/filter-counts` ejecuta `1` sola consulta SQL sobre `AspNetRoles` (`0` lecturas de `AspNetUsers`).
  - `GET /api/users?page=1&pageSize=20&sort=-createdAtUtc` usa `Index Scan` sobre `IX_AspNetUsers_Active_CreatedAtUtc_Id` sin `Seq Scan`.
  - Abrir «Editar usuario» desde `/datos-de-personas` hace `1` solo `GET /api/users/{id}` en Vitest+MSW.

#### Pedido listo para el chat de `EC-2`

```markdown
## Ticket EC-2 · Usuarios y Roles a escala (`5.000+` cuentas, sin conteos muertos y `0 SAVEPOINT` en roles)

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/features/administracion.md`, `../ArquitecturaBaseFront/docs/architecture.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Controllers`, `Api/Contracts`, `Application/Services/{Users,Roles}`, `Application/Interfaces/Persistence`, `Infrastructure/Persistence/{Configurations,Readers,Repositories,Migrations}`, `Api.IntegrationTests`, y en el front `src/app`, `src/features/users`, `src/features/roles`, `src/features/business-forms/hooks`).
4. La sección **Ticket EC-2** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-2** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD todo el alcance de **EC-2** (índices parciales en `AspNetUsers`, eliminación de conteos muertos en filtros de usuarios y `queryKey` desacoplada, proyecciones sin `UserCount` para `PermissionDelegationGuard`, escritura en lote de `RoleClaims` con `0 SAVEPOINT`, optimización de `UserEditDialog`/`UserDataSectionShell`, re-exportación de fixtures HTTP si cambia el contrato de `filter-counts`, y actualización de `docs/features/administracion.md`, `AGENTS.md` y fila `EC-2`). Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-3 · Formularios: candado por definición (`forms:definition:{id}`), índices base, `NULLS LAST` y menú/contadores

- **Hallazgos del informe que cierra:** Top 6 completo, Sección 3.1 (#2, #3), Sección 3.4 (#3, #4), Sección 3.5 (#3) y Sección 3.6 (#2 parcial: worker de acciones).
- **Problema:**
  1. `"forms:definitions"` serializa globalmente capturas de respuestas, correcciones, anulaciones, aprobaciones, borradores, reglas, PDF, sugerencias, publicación y ciclo de vida de **todos** los formularios entre sí, y ejecuta lecturas masivas adentro del lock.
  2. `QueryableExtensions.OrderBy` evalúa dos veces cualquier subconsulta escalar en órdenes descendentes anulables (`IS NULL` + `DESC`).
  3. Faltan índices o predicados líderes en `FormDraftChanges(DefinitionId, ConfirmedRevision DESC, Id DESC)`, `IX_BusinessFormRecords_Current_DefinitionId_Number` (sin `IncludeProperties(State)`), `FormDocumentReadingReader` (omite `ReplacedByRecordId IS NULL`), `FormRuleReader`/`FormResponseReader` (omiten `DefinitionId` en `Any(VersionId)`), y `BusinessFormActionRuns` (carga todos los `Waiting`/`Running` en memoria C# sobre un índice no parcial).
  4. `FormOverviewReader` proyecta 4 subconsultas `LIMIT 1` separadas para la última respuesta, `FormLifecycleReader` re-consulta `FormDefinitions` y versiones en cada página, `FormMissingRequestReader` agrupa 4 veces la misma tabla, `FormMenuShell` golpea PostgreSQL en cada ruta autenticada cargando toda `FormFolders` en C#, y `FormOverviewShell` pierde su caché en cada cierre de panel por `gcTime: 0`.
- **Solución y alcance:**
  - **ADR 0044:** guardar `docs/decisions/0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md` y registrarlo en `docs/decisions/README.md`.
  - **Back:**
    - Agregar `FormAdvisoryLockKeys.Definition(Guid definitionId)` y `LockDefinitionAsync(Guid definitionId, ct)` en `IFormDefinitionRepository` / repositorios correspondientes; actualizar `FormsTransactionContribution` en `ArchitectureTests`.
    - Cambiar capturas (`BusinessFormRecordRecorder`), correcciones, anulaciones (`FormRecordVoidService`), aprobaciones (`FormApprovalService`), reglas (`FormRuleService`), diseño PDF (`FormPdfDesignService`), sugerencias (`FormSuggestionService`), publicación (`FormPublicationAcceptanceService`, `FormPublicationDispatchService`) y baja/eliminación (`FormLifecycleService`) para tomar `Definition(id)` (tomando `Definitions` **sólo** cuando `FormDraftService` crea un formulario o cambia nombre/prefijo). Sacar las validaciones de lectura de catálogos fuera del tramo global.
    - En `QueryableExtensions`, evitar duplicar subconsultas en órdenes anulables (proyectando la clave antes de ordenar o usando `NULLS LAST` soportado por Npgsql EF Core).
    - Migración EF aditiva: índice `(DefinitionId, ConfirmedRevision DESC, Id DESC)` en `FormDraftChanges`; `IncludeProperties(x => x.State)` en `IX_BusinessFormRecords_Current_DefinitionId_Number`; índice parcial `(State, NextCheckAtUtc, AcceptedAtUtc) WHERE "State" IN ('Waiting', 'Running')` en `BusinessFormActionRuns` + cálculo SQL de `MIN` en `FormActionRunReader.FindNextDueAtAsync`.
    - Agregar predicados `ReplacedByRecordId == null` en `FormDocumentReadingReader` y `DefinitionId == id` en `FormRuleReader`/`FormResponseReader`; unificar las 4 subconsultas de última respuesta en `FormOverviewReader`, eliminar lecturas duplicadas de `FormLifecycleReader.ListFactsAsync` y unificar las agregaciones de `FormMissingRequestReader`.
    - Cachear `BusinessFormsSettings` en `RedisCache` (`FormSettingsCache`, TTL 60 s + invalidación post-commit + fallback a BD).
  - **Front:**
    - En `FormOverviewShell` + `useApprovalQueries` + `useReceivedDocuments`, mantener caché corta (`staleTime: 30_000`, `gcTime: 60_000`) limpia al cambiar `owner` para que plegar/desplegar el menú lateral no re-ejecute `COUNT(*)` en cada clic; y en `FormMenuShell`, evitar refetch innecesario en foco cercano.
- **Criterios de aceptación:**
  - Test de concurrencia en PostgreSQL: con una transacción abierta que bloquea el Formulario A (`LockDefinitionAsync(formA)`), `POST /api/forms/entries/{formB}` completa sin esperar al Formulario A.
  - `FormsTransactionContribution` y todos los `ArchitectureTests` pasan en verde.
  - `FormOverviewReader` no duplica `LastSubmittedAtUtc` en el SQL generado. El índice cubre el conteo de respuestas vigentes y la prueba verifica que PostgreSQL puede usarlo con `Index Only Scan`.
  - Plegar y reabrir el panel lateral de Formularios dentro de 30 s en Vitest+MSW no repite `/approvals/count` ni `/documents/count`.

#### Pedido listo para el chat de `EC-3`

```markdown
## Ticket EC-3 · Formularios: candado por definición (`forms:definition:{id}`), índices base, `NULLS LAST` y menú/contadores

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/features/formularios.md`, `docs/features/formularios-persistencia.md`, `docs/features/formularios-servicios.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Application/Modules/BusinessForms/{Services,Interfaces/Persistence}`, `Infrastructure/Persistence/Extensions`, `Infrastructure/Caching`, `Infrastructure/Modules/BusinessForms/Persistence/{Configurations,Readers,Repositories}`, `ArchitectureTests/Modules/BusinessForms`, `Api.IntegrationTests/Modules/BusinessForms`, y en el front `src/app`, `src/features/business-forms/hooks`).
4. El borrador del **ADR 0044** y la sección **Ticket EC-3** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`, más la sección **EC-3** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Guardá primero el ADR `0044` e implementá con TDD todo el alcance de **EC-3** (partición de `forms:definition:{id}`, `FormSettingsCache` en Redis con fallback a BD, migración aditiva de índices, `QueryableExtensions`, `FormActionRunReader`, optimización de lectores y contadores del menú, y actualización documental). Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-4 · Formularios: Tablero y Facetas sin `Seq Scan` global, índices por valor, detalle liviano y `FolderFormsDialog` paginado

La migración de índices añade los cuatro parciales y mantiene el índice general. El escenario de PostgreSQL con 5.000 respuestas verifica que los filtros selectivos usan cada índice, y que bajar la migración conserva la estructura general. Con 72 respuestas del formulario y 4.000 de otro, el plan del tablero confirma que distribuciones y etiquetas acotan los recorridos a las tablas necesarias e indexadas. La consulta de opciones está separada de los conteos publicados. Con la misma distribución, el plan del total y el de la página de opciones acotan las etiquetas históricas al formulario y al propietario, sin recorrido secuencial de respuestas o referencias y sin abrir la tabla de valores.

El detalle conserva `entry` y filtra las respuestas propias antes de cargar el cuerpo. El caso agrupado Manual de origen App pasó de 35 a un máximo de seis sentencias con Ajustes en Redis caliente. El presupuesto cubre permisos, la cabecera con contexto de presentación, las colecciones del registro, los metadatos de catálogos, los datos de quien respondió y las opciones y etiquetas guardadas. Se conservan el detalle histórico, los permisos, el origen y la información de las correcciones y anulaciones. La prueba de Excel con 10.001 respuestas y filtro decimal pasó con los índices tipados y el timeout habitual.

La validación del 09/12/2026 pasó build sin advertencias, 1.604 pruebas de dominio, 7.230 de aplicación y 275 de arquitectura en un clon limpio de `d6183653`. En un clon limpio de `eca92527` pasaron las cinco pruebas de detalle y catálogo Manual y 234 integraciones de Formularios. Ese commit ajusta la prueba de purga al procesamiento por lotes. El inventario OpenAPI incluye las 129 operaciones de Formularios, con las dos rutas que agregó EC-4.

El listado de definiciones devuelve por pedido el contador de formularios dados de baja con decisiones para la persona, así la pantalla de diseño evita consultar Overview. Se conserva el filtro de búsqueda y la validación de permisos. El conteo de EC-3 quedó verificado en PostgreSQL de prueba dedicado con 256 respuestas vigentes del formulario, 4.096 de otro y una anulada por cada uno. Con páginas visibles, el `Index Only Scan` usa el índice cubriente con cero lecturas del heap. Esa prueba verifica la elegibilidad del índice con secuencial y bitmap desactivados para la transacción de prueba.

- **Hallazgos del informe que cierra:** Top 4 (Tablero, índices de valores y `records/counts`), Top 10 (`FolderFormsDialog`), Sección 3.4 (#1, #2) y Sección 3.6 (#1, #2).
- **Problema:**
  1. `FormDashboardReader.ListCatalogLabelsAsync` y `FormResponseReader.Facets.cs` (`CatalogOptions`) omiten `label.DefinitionId == definition.Id` sobre `ReferenceLabelSql`, provocando **`Seq Scan` de todas las respuestas y referencias de todos los formularios de la base**.
  2. `BusinessFormRecordValues` carece de índices por `(DefinitionId, FieldId, <valor>)` y las consultas `Matching` / `Matches` tampoco filtran `value.DefinitionId == definitionId`.
  3. `POST .../records/counts` ejecuta un `matching.Count(...)` correlacionado por opción (con cast `ChoiceId::text`) al abrir el panel «Filtros» antes de abrir ningún desplegable, cuando `ResponseFacetControl.tsx` descarta todos los conteos.
  4. `FormsPage.tsx` dispara `GET /api/forms/definitions/facets` (descartado) y `GET /api/forms/overview` entero en cada montaje y búsqueda sólo por un contador de aviso.
  5. `FolderFormsDialog.tsx` descarga secuencialmente **todas** las páginas de formularios activos manteniendo el `<Picker>` bloqueado en skeleton hasta terminar (chocando con `429` a partir de 6.000 formularios).
  6. `GET /api/forms/records/{id}` ejecuta ~12+ consultas SQL re-armando todo el editor de carga y cargando hasta 20.000 ítems en preguntas con `GroupBy` sólo para informar si la respuesta se podría corregir.
- **Solución y alcance:**
  - **Back:**
    - Filtrar `label.DefinitionId == definition.Id` en `FormDashboardReader.ListCatalogLabelsAsync` y `FormResponseReader.Facets.cs:83` (e inyectar `WHERE reference."DefinitionId" = ... AND record."DefinitionId" = ...` directo en `ReferenceLabelSql`).
    - Migración EF aditiva: índices parciales en `BusinessFormRecordValues` sobre `(DefinitionId, FieldId, ChoiceId) WHERE "ChoiceId" IS NOT NULL`, `(DefinitionId, FieldId, DecimalValue) WHERE "DecimalValue" IS NOT NULL`, `(DefinitionId, FieldId, DateValue) WHERE "DateValue" IS NOT NULL` y `(DefinitionId, FieldId, BooleanValue) WHERE "BooleanValue" IS NOT NULL`; y agregar `value.DefinitionId == definitionId` en `FormResponseQuery` y `FormReceivedDocumentReader.Matches`.
    - En `FormResponseReader.ListFacetsAsync`, dejar de calcular `matching.Count(...)` por opción (devolviendo opciones paginadas/buscables sin subconsultas de conteo sobre `matching` y comparando `Guid` sin `.ToString()`).
    - Sumar `DeactivatedPendingCount` opcional/liviano en `GET /api/forms/definitions` cuando quien consulta decide aprobaciones, y agregar un endpoint liviano `GET /api/forms/folders/form-choices` (o proyección liviana `{ id, name, isDraft }` paginada + nombres de los `formIds` ya asignados a la carpeta) sin las 6 subconsultas de `FormLifecycleReader` ni `channelState`.
    - En `FormResponseService.GetAsync` (`GET /api/forms/records/{id}`), calcular `canCorrect` sin llamar a `ManualOptionsAsync` ni `GroupValuesAsync` de 10.000 filas (el formulario completo de edición para corregir se pide/usa desde `GET /api/forms/entries/{formId}` o endpoint de corrección sólo cuando la persona toca «Corregir», o resolviendo únicamente el `itemId` elegido por PK).
  - **Front:**
    - En `ResponseFacetControl.tsx`, pasar `onOpenChange` al `<Picker>` para habilitar `useResponseFacet` recién cuando el usuario abre ese filtro (o si ya tiene un valor elegido sin etiqueta).
    - En `useFormQueries.ts` / `FormsPage.tsx`, eliminar el pedido muerto a `/definitions/facets` y el pedido completo a `/overview`.
    - En `FolderFormsDialog.tsx`, eliminar el `useEffect` que recorre `fetchNextPage()` en bucle: mostrar la primera página de inmediato, usar `search` + `onSearchChange` + `onLoadMore` + `selectedOptions` nativos de `Picker` (con los formularios ya pertenecientes a la carpeta cargados arriba).
- **Criterios de aceptación:**
  - `ExplainPlanAssert` confirma `0` `Seq Scan` sobre `BusinessFormRecords`, `BusinessFormRecordReferences` y `BusinessFormRecordValues` en `dashboard/search`, `records/search` con filtro por pregunta y `records/counts`.
  - Abrir el panel «Filtros» en `FormResponsesPage` con 6 preguntas filtrables hace `0` `POST .../records/counts` hasta abrir un `<Picker>`.
  - Abrir `FolderFormsDialog` con 500 formularios activos hace `1` request de membresía + `1` página inicial de opciones y queda interactivo al instante.
  - `GET /api/forms/records/{id}` en un formulario con `GroupBy` ejecuta `<= 6` comandos SQL sin `ListAllItemsAsync`.

#### Pedido listo para el chat de `EC-4`

```markdown
## Ticket EC-4 · Formularios: Tablero y Facetas sin `Seq Scan` global, índices por valor, detalle liviano y `FolderFormsDialog` paginado

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/features/formularios.md`, `docs/features/formularios-persistencia.md`, `docs/features/formularios-servicios.md`, `../ArquitecturaBaseFront/docs/features/formularios-{api,hooks,componentes,paginas}.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Modules/BusinessForms/{Controllers,Contracts}`, `Application/Modules/BusinessForms/Services`, `Infrastructure/Modules/BusinessForms/Persistence/{Configurations,Readers}`, `Api.IntegrationTests/Modules/BusinessForms`, y en el front `src/features/business-forms/{api,hooks,components,pages}`).
4. La sección **Ticket EC-4** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-4** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD todo el alcance de **EC-4** (`DefinitionId` en `ReferenceLabelSql`, migración aditiva de índices por valor en `BusinessFormRecordValues`, facetas sin `COUNT(*)` muerto y perezosas al abrir el `Picker`, limpieza de `facets`/`overview` en `FormsPage`, `FolderFormsDialog` paginado en servidor sin bucle de páginas, y `GET /api/forms/records/{id}` liviano). Actualizá cohortes HTTP afectadas y documentación. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-5 · Formularios: exportación Excel en streaming (`OpenXmlWriter`) y subidas multipart sin buffers LOH previos

- **Hallazgos del informe que cierra:** Top 4 (exportación Excel) y Sección 3.7 (#2: subidas multipart de respuestas y correcciones).
- **Problema:**
  1. `FormExportService` procesa 10.000 registros en 100 lotes de 100 ejecutando **~500 consultas SQL secuenciales**: verifica `AspNetUsers` 102 veces, lee `BusinessFormRecords` **dos veces por lote** (`FormResponseReader.ListByReceiptIdsAsync` + `FormRecordReader.FindBatchAsync`), relee `BusinessFormVersions.SchemaJson` 100 veces (aunque ya los tenía en `definition.Schemas`), hace `JOIN` a `BusinessFormRecordFiles` + `StoredFile` aunque el Excel no exporta archivos, acumula hasta `100.000` listas de celdas en memoria y construye un `XLWorkbook` entero de `ClosedXML` + `stream.ToArray()` (~400 MB a >1,5 GB de RAM por exportación).
  2. `FormEntriesController` (`FormEntryRequestMapping.FilesAsync`) copia todos los `IFormFile` de una subida de hasta 100 MiB a `MemoryStream.ToArray()` (`byte[]` en LOH) **antes** de autenticar permisos finos, validar el formulario, verificar replay idempotente por `RequestId` o validar campos escalares, y sube blobs a `IPrivateFileStore` antes de validar el resto de las respuestas.
- **Solución y alcance:**
  - **Back:**
    - Agregar un lector especializado `FormExportRecordReader` (o método `ListForExportAsync` en `IFormResponseReader`) que traiga en lotes de **500–1.000 registros** en **2 consultas por lote** (`BusinessFormRecords` directo + `BusinessFormRecordReferences`), reutilizando `definition.Schemas` sin releer versiones ni `BusinessFormRecordFiles` y revalidando `StillAllowedAsync` una vez al inicio y una vez antes de entregar el stream.
    - Reemplazar la escritura DOM de `ClosedXmlFormWorkbookWriter` por escritura secuencial forward-only con `DocumentFormat.OpenXml.OpenXmlWriter` (`StreamingOpenXmlFormWorkbookWriter` detrás de `IFormWorkbookWriter`, conservando exactamente formatos numéricos, fechas, estilos de encabezado, anchos estimados en una pasada y bordes de grupos de renglones `groupStarts`), volcando a un `FileStream` temporal `DeleteOnClose` (o stream paginado) devuelto con `FileStreamResult` sin `byte[]` gigante en memoria.
    - En `FormEntriesController` / `FormEntryRequestMapping`, envolver cada `IFormFile` en un descriptor con `Func<Stream>` (`OpenReadStream`) y longitud declarada sin copiar a `byte[]` en el controller; en `FormEntryService` / `BusinessFormRecordRecorder`, comprobar primero permisos, estado del formulario, replay idempotente del `RequestId` y validez de todas las respuestas no binarias + metadatos/límites de archivos, y recién entonces inspeccionar firmas y subir en streaming a `IPrivateFileStore` (sumando un limitador de slots de subida concurrente análogo a `AiAssistantUploadSlot`).
- **Criterios de aceptación:**
  - Exportar 2.000 respuestas con bloques repetidos ejecuta `<= 20` consultas SQL (`SqlCommandCounterInterceptor`), `0` consultas a `BusinessFormRecordFiles`/`StoredFiles`, y genera un `.xlsx` válido que ClosedXML puede abrir y verificar celda por celda en los tests existentes de exportación.
  - Enviar un `POST /api/forms/entries/{id}` con `RequestId` repetido o con un campo obligatorio faltante rechaza o responde el replay **sin invocar `OpenReadStream()`** sobre los archivos adjuntos ni escribir blobs huérfanos en `IPrivateFileStore`.

#### Pedido listo para el chat de `EC-5`

```markdown
## Ticket EC-5 · Formularios: exportación Excel en streaming (`OpenXmlWriter`) y subidas multipart sin buffers LOH previos

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/features/formularios.md`, `docs/features/formularios-servicios.md`, `docs/features/formularios-borde-http.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Modules/BusinessForms/{Controllers,Contracts}`, `Application/Modules/BusinessForms/{Services,Models,Interfaces}`, `Infrastructure/Modules/BusinessForms`, `Infrastructure/Modules/BusinessForms/Persistence/Readers`, `Infrastructure/Files`, `Api.IntegrationTests/Modules/BusinessForms`).
4. La sección **Ticket EC-5** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-5** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD todo el alcance de **EC-5** (lector por lotes de exportación sin consultas duplicadas ni archivos, escritor XLSX en streaming con `OpenXmlWriter` manteniendo paridad exacta del libro exportado, y subida multipart sin `MemoryStream.ToArray()` previo a validación/replay). Actualizá documentación y la fila `EC-5` del plan. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-6 · Catálogos parte 1: tabla indexada `BusinessFormCatalogReferences`, backfill y retiro de escaneos JSONB de 10 tablas

- **Hallazgos del informe que cierra:** Top 1 completo, Sección 2 completa y Sección 3.8 (#1 y #3 parcial: `ListUsesAsync` e `ItemUses`).
- **Problema:**
  1. `FormCatalogReader.FindUsageCounts` y `CountUsageAsync` escanean todas las filas de `FormDefinitions` y `BusinessFormVersions` activas en cada listado y detalle de catálogos.
  2. `FormCatalogReader.ListUsesAsync` corre en **cada `GET /api/forms/catalogs`**, en **cada `GET /api/forms/catalogs/{id}`** (multiplicado por `CatalogQuestionName` al abrir un formulario y por `SourceOptionInput` al abrir un catálogo), en `/imports` y en `DELETE /api/forms/catalogs/{id}`, materializando hasta 100.000–200.000 UUIDs y escaneando recursivamente con `jsonb_path_query` + regex **10 tablas enteras**, incluidas todas las respuestas históricas.
  3. `DeleteCoreAsync` carga hasta 10.000 `BusinessFormCatalogItem` con tracking para borrarlos fila por fila, y `ListItemUsesAsync` (borrado de una opción) escanea `BusinessFormCatalogItems` de todos los catálogos de la base aunque no tengan ningún campo apuntando al catálogo objetivo.
  4. `CatalogQuestionName.tsx` pide el detalle completo `GET /api/forms/catalogs/{id}` por cada pregunta de catálogo plegada en `FormEditorPage` sólo para mostrar su nombre.
- **Solución y alcance:**
  - **Back:**
    - Crear entidad/fila técnica `BusinessFormCatalogReference` (`CatalogId`, `TargetKind`, `TargetId`, `SubTargetId`, `CatalogFieldId`, `CountsAsActiveUsage`) con `BusinessFormCatalogReferenceConfiguration`, índices `(CatalogId, CountsAsActiveUsage)` y `(TargetKind, TargetId)` y migración EF aditiva.
    - Crear `FormCatalogReferenceRecorder` (llamado dentro de la misma `IUnitOfWork` al guardar/borrar borradores, publicar versiones, guardar reglas, guardar sugerencias, guardar campos/ítems de catálogos, guardar atributos/datos de personas y capturar respuestas — donde basta registrar `ON CONFLICT DO NOTHING` la presencia por `(CatalogId, 'FormRecord', DefinitionId)`).
    - Crear `FormCatalogReferenceBackfillSeeder` (`IDatabaseSeedParticipant` en `Persistence/Seed` del módulo) que puebla de forma idempotente las referencias existentes al arrancar si la marca de backfill no está completa.
    - Reemplazar `FindUsageCounts`, `CountUsageAsync`, `ListUsesAsync` y `ListFieldUsageAsync` por consultas SQL indexadas sobre `BusinessFormCatalogReferences` (uniendo únicamente con la fila `TargetId` ganadora para armar el nombre/conteo del motivo de bloqueo en `FormCatalogDeletionPolicy`, conservando 100 % idéntica la semántica y los mensajes de **BC1-A / AB-302**).
    - En `DeleteCoreAsync`, tomar sólo `FormAdvisoryLockKeys.Catalog(id)` + `Folders` (sin bloquear todos los formularios si no hay referencias bajo lock) y eliminar opciones/membresías por conjunto sin materializar 10.000 entidades seguidas.
    - En `FormCatalogReader.ItemUses.cs`, filtrar `other."CatalogId"` únicamente a los catálogos que tienen un campo activo con `SourceCatalogId == catalogId`.
    - Agregar lectura liviana de nombres de catálogos (o incluir `catalogNames` en `GET /api/forms/definitions/{id}`) para que `FormEditorPage` muestre los nombres en preguntas plegadas sin disparar `N` llamadas a `GET /api/forms/catalogs/{id}`.
  - **Front:**
    - Hacer que `CatalogQuestionName.tsx` tome el nombre desde los metadatos livianos del formulario (o endpoint liviano de nombres por lote) sin pedir el editor completo del catálogo mientras la pregunta está plegada.
- **Criterios de aceptación:**
  - Todos los casos de `FormCatalogDeletionIntegrationTests` (BC1-A) siguen pasando en verde con los mismos códigos `409 Forms.Catalog.InUse` y textos `uses`.
  - Con 200 formularios y 2.000 respuestas sembradas, `GET /api/forms/catalogs?page=1&pageSize=20` y `GET /api/forms/catalogs/{id}` ejecutan `<= 4` comandos SQL, `0` lecturas de `BusinessFormRecords`/`BusinessFormRecordValues` y `0` `jsonb_path_query` (`SqlCommandCounterInterceptor`).
  - Abrir `FormEditorPage` con 5 preguntas de catálogo plegadas hace `0` llamadas a `GET /api/forms/catalogs/{id}` en Vitest+MSW.

#### Pedido listo para el chat de `EC-6`

```markdown
## Ticket EC-6 · Catálogos parte 1: tabla indexada `BusinessFormCatalogReferences`, backfill y retiro de escaneos JSONB de 10 tablas

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/decisions/0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md`, `docs/features/formularios.md` (especialmente «Borrar un catálogo que nunca se usó — BC1-A» y «Eliminar una opción»), `docs/features/formularios-persistencia.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Domain/Modules/BusinessForms`, `Application/Modules/BusinessForms/{Services,Interfaces/Persistence,Models}`, `Infrastructure/Modules/BusinessForms/Persistence/{Configurations,Readers,Repositories}`, `Api/Modules/BusinessForms`, `Api.IntegrationTests/Modules/BusinessForms`, y en el front `src/features/business-forms/{api,components,pages}`).
4. La sección **Ticket EC-6** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-6** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD todo el alcance de **EC-6** (`BusinessFormCatalogReferences`, migración aditiva, `FormCatalogReferenceRecorder` en todas las escrituras dueñas, `FormCatalogReferenceBackfillSeeder`, reemplazo de `FindUsageCounts`/`CountUsageAsync`/`ListUsesAsync`/`ListFieldUsageAsync` conservando intactos todos los tests de BC1-A, optimización de `ItemUses.cs` y borrado sin cargar 10.000 ítems, y nombres livianos para `CatalogQuestionName`). Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-7 · Catálogos parte 2 y Datos de Personas: fin de `ListAllItemsAsync` en páginas/combos y editores perezosos

- **Hallazgos del informe que cierra:** Top 2 completo, Sección 3.5 (#1, #2) y Sección 3.8 (#2, #3 resto, #4).
- **Problema:**
  1. `ManualOptionsAsync` y `ListGroupsAsync` cargan las **10.000 filas** de cada catálogo fuente (`SourcesAsync` → `ListAllItemsAsync`) para presentar una página de 2 o 50 opciones al cargar respuestas o revisar documentos.
  2. `GET /api/forms/catalogs/{id}` llama `ListAllItemsAsync(id)` (10.000 filas) + `K × 10.000` fuentes y ejecuta hasta **30.000 `JsonSerializer.Deserialize`** en cada apertura para calcular `valuesCount` por campo y `PresentationCheck`.
  3. `CatalogEditorPage.tsx` espera en cascada el detalle antes de pedir `/items?page=1`, y `SourceOptionInput` (`CatalogExtraFieldInput.tsx`) + `CatalogFieldSourceInput.tsx` disparan queries al servidor mientras todos los `<Picker>` están cerrados.
  4. `FormEditorPage.tsx` pide al montar `rules/options` (`FormConditionChoicePolicy` carga 10.000 opciones por catálogo y las repite por cada `FieldId`), `suggestions/options` (`FormSuggestionReader` lee `SchemaJson` de **todos** los formularios publicados en canales + 10.000 opciones por catálogo) y los dos historiales cerrados (`revisions?page=1` con blobs previos), y **repite todo en cada guardado de borrador** por incluir `definitionRevision` en las `queryKey`; además `FormPdfDesignPage.tsx` baja `rules/options` entero sólo para leer nombres de preguntas.
  5. En `/datos-de-personas`, `SaveDataCoreAsync` carga 10.000 opciones por atributo de catálogo sólo para validar 1 `Guid` elegido, `ListPeopleAsync` lee atributos dos veces y recalcula `CountMissingByAttributeAsync` (`O(Atributos × Usuarios)`) en cada cambio de página u orden (incluyendo atributos sin uso), y `ListSampleUsersAsync` ejecuta subconsultas `ARRAY` de roles innecesarias.
- **Solución y alcance:**
  - **Back:**
    - En `IFormCatalogReader`, agregar `ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds, ct)` y `ExistsActiveItemAsync(Guid catalogId, Guid itemId, ct)`.
    - Cambiar `ManualOptionsAsync`, `ListGroupsAsync` y `GroupValuesAsync` para extraer primero los `Guid` de campos catálogo presentes en las filas de la página actual y consultar únicamente esos IDs con `ListItemsByIdsAsync` (`O(página)` en vez de `O(10.000)`).
    - En `FormCatalogService.GetAsync` / `FormCatalogFieldPresentation`: calcular `valuesCount` por campo en SQL (o persistir el resumen `PresentationCheck` / `FieldCounts` al guardar/importar el catálogo) sin llamar `ListAllItemsAsync` en `GET /api/forms/catalogs/{id}`; en `POST .../presentation-checks` y `FormPublicationGuard`, parsear `FieldValuesJson` una sola vez por ítem y cargar sólo los `sourceIds` referenciados por la plantilla de presentación.
    - En `rules/options` y `suggestions/options`, dejar de incrustar arreglos de 10.000 opciones de catálogos (las opciones de un catálogo en condiciones se buscan paginadas por `GET /api/forms/catalogs/{catalogId}/items?page=1&pageSize=20&search=...` cuando se edita la condición, manteniendo inline sólo las opciones propias fijas de preguntas sin catálogo) y en `suggestions/options` devolver listado liviano de formularios destino sin `ListAllItemsAsync`; agregar proyección liviana de preguntas para `FormPdfDesignPage`. En `rules/revisions` y `suggestions/revisions`, no abrir historial mientras el panel esté cerrado (incluir `revisionCount` escalar en la lectura principal).
    - En `FormPersonDataService`: validar opciones elegidas con `ExistsActiveItemAsync` (1 seek por PK), evitar la doble lectura de atributos, calcular `CountMissingByAttributeAsync` sólo para atributos con `usedBy` y separarlo del paginado/orden de filas, y simplificar `FormCatalogFilterReader.ListSampleUsersAsync`.
  - **Front:**
    - En `CatalogEditorPage.tsx`, pedir `/items?page=1` en paralelo con `/catalogs/{id}` (sin depender de `draft.revision` para la primera carga).
    - En `CatalogExtraFieldInput.tsx` (`SourceOptionInput`), `CatalogFieldSourceInput.tsx` y `CatalogQuestionSettings.tsx` (`useRecipientSamples`), usar `onOpenChange` de `Picker` / estado de apertura de la sección plegable para no disparar `GET` mientras estén cerrados (mostrando `fieldTexts` / `selectedName` ya recibidos).
    - En `FormRulesSection.tsx` y `FormSuggestionsSection.tsx`, quitar `definitionRevision` de la `queryKey` de sugerencias (atarla a `activeVersionId`), cargar historiales recién al pulsar «Historial» y buscar opciones de condiciones de catálogo de forma paginada con `Picker`.
- **Criterios de aceptación:**
  - Con un catálogo de 5.000 ítems vinculado a 2 catálogos fuente de 5.000 ítems: `GET /api/forms/catalogs/{id}`, `GET /api/forms/entries/{formId}`, `GET .../options?page=1&pageSize=20` y `PUT /api/forms/person-data/{userId}` leen `<= 50` filas de `BusinessFormCatalogItems` (`0` llamadas a `ListAllItemsAsync`).
  - Test de arquitectura (`CatalogFullLoadBoundaryTests`) restringe los sitios de llamada de `IFormCatalogReader.ListAllItemsAsync` exclusivamente a exportación e importación masiva.
  - En Vitest+MSW, montar `CatalogEditorPage` en escritorio con 2 columnas tipo catálogo hace `0` pedidos a catálogos fuente hasta abrir una celda; y guardar borrador en `FormEditorPage` no vuelve a pedir `suggestions` ni historiales cerrados.

#### Pedido listo para el chat de `EC-7`

```markdown
## Ticket EC-7 · Catálogos parte 2 y Datos de Personas: fin de `ListAllItemsAsync` en páginas/combos y editores perezosos

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/decisions/0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md`, `docs/features/formularios.md`, `docs/features/formularios-servicios.md`, `../ArquitecturaBaseFront/docs/features/formularios-{api,hooks,componentes,paginas}.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Modules/BusinessForms`, `Application/Modules/BusinessForms/{Services,Interfaces/Persistence,Models}`, `Infrastructure/Modules/BusinessForms/Persistence/Readers`, `ArchitectureTests/Modules/BusinessForms`, `Api.IntegrationTests/Modules/BusinessForms`, y en el front `src/features/business-forms/{api,hooks,components,pages}`).
4. La sección **Ticket EC-7** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-7** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD todo el alcance de **EC-7** (`ListItemsByIdsAsync`/`ExistsActiveItemAsync`, guardia `CatalogFullLoadBoundaryTests`, `GET /catalogs/{id}` sin cargar 10.000 ítems, combos perezosos con `onOpenChange`, opciones de condiciones/sugerencias/PDF sin `ListAllItemsAsync` ni refetches al guardar borrador, y optimización de `/datos-de-personas`). Actualizá cohortes HTTP y documentación. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-8 · Soporte y Documentos recibidos: Jira en segundo plano, caché Redis, índices y video en streaming HTTP 206

Los ajustes de Soporte (300 s) y las opciones de clasificación de Jira (30 min) están implementados en RD7. El trabajo de EC-8 comienza por la sincronización y la grabación de adjuntos, con sus índices y la reproducción de video. [Plan Redis](2026-12-08-redis.md).

- **Hallazgos del informe que cierra:** Top 7 completo, Sección 3.7 (#3: índices y proyección de `FormReceivedDocuments`) y Sección 3.10 completa.
- **Problema:**
  1. `HelpdeskPage.tsx` llama `POST /api/helpdesk/refresh` al montar y en **cada clic o `↑`/`↓` de fila**, y en `onSettled` invalida incondicionalmente lista y detalle (**4 requests HTTP por clic**).
  2. `POST /api/helpdesk/refresh` ejecuta llamadas HTTP sincrónicas a Jira dentro del request del usuario (JQL + **N+1 `GET /issue/{key}/comment`**, o `FOR UPDATE` + `GET /issue/{key}` por pedido abierto).
  3. `POST /api/helpdesk/requests` copia hasta 25 MiB de capturas a `byte[]` en LOH y bloquea el request HTTP hasta **5 s** sondeando PostgreSQL cada 500 ms (`WaitForTicketAsync`, 11 consultas), mientras el worker de clasificación consulta `createmeta` + **N `/priority/{id}` sin caché** en cada ticket.
  4. `HelpdeskRequests` carece de índices `(CreatedAtUtc DESC, Id DESC)` y `(Origin, CreatedAtUtc)`, y la búsqueda de `/soporte` usa `ILike("%...%")` ignorando el índice GIN `SearchText`.
  5. `RequestConversation.tsx` descarga videos de hasta 100 MiB enteros a un `Blob` en memoria vía `api.blob`, anulando el streaming `206 Partial Content` del controller.
  6. En `FormReceivedDocuments`, faltan índices en `ExtractionRequestId` (`Seq Scan` en cada vuelta del worker de relectura), `SenderUserId` y `FormDocumentProposals.DocumentIds` (GIN), y `POST /api/forms/documents/search` transfiere el blob cifrado grande `ProtectedReading` sin usarlo.
- **Solución y alcance:**
  - **ADR 0045:** guardar `docs/decisions/0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md` y registrarlo en `docs/decisions/README.md`.
  - **Back (Soporte):**
    - Crear cola secuencial de Wolverine `helpdesk-sync` (`HelpdeskSyncPending`, `HelpdeskSyncRoundService`, `HelpdeskSyncProcessor`) y job recurrente en Hangfire `HelpdeskJiraSyncJob` (cada 2 min con el módulo habilitado). Llevar un contador monotónico `SyncRevision` en `HelpdeskSync` que sólo sube cuando efectivamente se persistieron cambios de estado/comentarios/borrado desde Jira.
    - Cambiar `POST /api/helpdesk/refresh` para que nunca llame a Jira en el hilo HTTP: verifica ventana de 1 min global o del `requestId` visible, publica `HelpdeskSyncPending` en el outbox si corresponde y responde de inmediato `200 OK` con `{ syncRevision, syncing }` (o el último aviso `jiraUnavailable` observado si la última ronda falló).
    - Eliminar `HelpdeskRequestService.WaitForTicketAsync` (5 s) y retirar `HelpdeskRequestService` de `HelpdeskArchitectureContribution.RequestBoundWaitServices`; pasar capturas como streams a `IPrivateFileStore.WriteOnceAsync` sin `MemoryStream.ToArray()`.
    - Reutilizar `JiraClassificationOptionsCache` y `HelpdeskSettingsCache` de RD7 y comprobarlos con la cola de sincronización.
    - Agregar `POST /api/helpdesk/requests/{id}/captures/{fileId}/playback` (bajo Bearer + `HelpdeskAccessPolicy`) que emite cookie `HttpOnly; Secure; SameSite=Strict; Path=/api/helpdesk/requests/{id}/captures/{fileId}; Max-Age=600` protegida con `IDataProtectionProvider` (`Helpdesk.VideoPlayback.v1`), y aceptar esa cookie en `GET .../captures/{fileId}` revalidando `HelpdeskAccessPolicy` en cada pedido `Range: bytes=...` (`206 Partial Content`).
    - Migración EF aditiva: índices `(CreatedAtUtc DESC, Id DESC)` y `(Origin, CreatedAtUtc)` en `HelpdeskRequests`, columna `SyncRevision` (`bigint`, default `0`) en `HelpdeskSyncs`, y uso del índice GIN `to_tsvector('simple', "SearchText")` en `HelpdeskRequestReader.ListAsync`.
  - **Back (Documentos recibidos):**
    - En la misma migración aditiva: índice parcial `(ExtractionRequestedAtUtc, Id) WHERE "ExtractionRequestId" IS NOT NULL`, índice `(SenderUserId, ReceivedAtUtc DESC)` e índice parcial cubriente de abiertos en `FormReceivedDocuments`, más índice GIN en `FormDocumentProposals.DocumentIds`; y separar la proyección del listado en `FormReceivedDocumentQuery` para no seleccionar `"ProtectedReading"` en `POST /api/forms/documents/search`.
  - **Front:**
    - En `HelpdeskPage.tsx`, comparar `syncRevision` devuelto por `POST /api/helpdesk/refresh` (y un sondeo liviano corto sólo si `syncing === true`) e invalidar lista/detalle **únicamente** cuando `syncRevision` cambió, eliminando los 4 pedidos por clic de fila.
    - En `PhotoViewer.tsx` y `RequestConversation.tsx`, soportar `videoSrc?: string` para reproducir `<video src={streamUrl} controls preload="metadata" />` tras `POST .../playback` (usando `item.file.size` del detalle sin descargar los 100 MiB a un `Blob`, y manteniendo la descarga bajo demanda en el botón «Descargar»).
- **Criterios de aceptación:**
  - `POST /api/helpdesk/refresh` responde en `< 50 ms` con `0` llamadas HTTP salientes a Jira en el hilo del request; la cola `helpdesk-sync` sincroniza cambios y sube `syncRevision`.
  - `BackgroundPollingTests` pasa sin ninguna excepción en `RequestBoundWaitServices`.
  - Clicar una fila en `HelpdeskPage` cuando `syncRevision` no cambió hace `1` solo `GET /api/helpdesk/requests/{id}` (no 4 requests).
  - Abrir un video en `RequestConversation` pide `POST .../playback` y monta `<video src="/api/helpdesk/requests/{id}/captures/{fileId}">`, que en integración responde `206 Partial Content` a `Range: bytes=0-65535` con la cookie de ruta y `401`/`404` para otra ruta o sin acceso.
  - `POST /api/forms/documents/search` no selecciona `"ProtectedReading"` y `ListRereadingDocumentIdsAsync` usa `Index Scan`.

#### Pedido listo para el chat de `EC-8`

```markdown
## Ticket EC-8 · Soporte y Documentos recibidos: Jira en segundo plano, caché Redis, índices y video en streaming HTTP 206

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/decisions/0036-soporte-como-modulo-opcional.md`, `docs/decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md`, `docs/features/soporte.md`, `docs/features/formularios-persistencia.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Hosting`, `Api/Modules/Helpdesk`, `Application/Modules/Helpdesk`, `Infrastructure/{Caching,Jobs,Messaging}`, `Infrastructure/Modules/Helpdesk`, `Infrastructure/Modules/Helpdesk/Persistence`, `Infrastructure/Modules/BusinessForms/Persistence/{Configurations,Readers}`, `ArchitectureTests/Modules/Helpdesk`, `Api.IntegrationTests/Modules/{Helpdesk,BusinessForms}`, y en el front `src/features/helpdesk`, `src/shared/ui`).
4. El borrador del **ADR 0045** y la sección **Ticket EC-8** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md`, más la sección **EC-8** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Guardá primero el ADR `0045` e implementá con TDD lo pendiente de **EC-8** (cola `helpdesk-sync` + job `HelpdeskJiraSyncJob` + `syncRevision`, retiro de `WaitForTicketAsync` y de `RequestBoundWaitServices`, streaming de capturas, cookie HttpOnly de ruta para video HTTP 206 en `PhotoViewer`/`RequestConversation`, e índices de `HelpdeskRequests` y `FormReceivedDocuments` sin `ProtectedReading` en listado). Reutilizá el caché de RD7. Actualizá cohortes HTTP de Soporte y documentación. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-9 · Chat y Asistente de WhatsApp bajo carga de operadores

LV1 ya incorporó avisos SSE al chat. El trabajo pendiente reduce el costo de la consulta cuando llega un aviso y preserva la eliminación del sondeo fijo. El front ya envía `needsPerson=true` desde `091db731`; falta verificar el escenario de paginación bajo carga. RD7 incorporó caché en las lecturas de presentación, ajustes y agente principal con sus pruebas de respaldo.

- **Hallazgos del informe que cierra:** Top 3 completo, Sección 3.3 (#3 parcial: `WhatsAppSettings` en `/account/login-methods`) y Sección 3.9 completa.
- **Problema:**
  1. `WhatsAppChatPage.tsx` no envía `?needsPerson=true` al backend (aunque `WhatsAppChatsController` ya lo soporta) y filtra en React sólo los 20 ítems de la página actual, mostrando bandeja vacía cuando los chats derivados están en páginas siguientes.
  2. Cada pestaña abierta sondea bandeja e hilo cada 5 s contra `WhatsAppContacts` **sin índice `(LastInboundAtUtc, Id)`**, `WhatsAppOutgoingMessages` **sin índice `(ContactId, WaMessageId)`** y `WhatsAppAssistantRequests` **sin índice parcial `OutcomeJson IS NOT NULL`**.
  3. Cada poll de 5 s de bandeja calcula `UnreadCount` con `COUNT(*)` correlacionado sobre todos los contactos, 6 subconsultas `LIMIT 1` separadas de preview por fila y 3 `CountChatsAsync` que la UI no muestra (`FO1-A`).
  4. Cada poll de 5 s del hilo ejecuta 12–16 consultas SQL, recalculando elegibilidad completa de formularios (`WhatsAppFormService.FindContactAsync`) y leyendo sin caché `WhatsAppSettings` (también leído sin caché en cada `/account/login-methods` público).
  5. En el webhook de Meta, `ApplyStatusesAsync` hace N+1 `GetReceiptAsync` por status; `WhatsAppOutgoingProcessor` corre 3 agregaciones globales tras cada mensaje enviado; `WhatsAppAudioContentService` lee el audio dos veces; las miniaturas en `FormReplyValues` tienen `gcTime: 0` por falta de `PrivateFormFilesScopeContext`; y `useFormComposer` corre un `setInterval` de 1 s permanente aunque esté ocioso.
- **Solución y alcance:**
  - **Back:**
    - Migración EF aditiva: índice `(LastInboundAtUtc DESC, Id DESC)` en `WhatsAppContacts`; índice `(ContactId, WaMessageId) WHERE "WaMessageId" IS NOT NULL` en `WhatsAppOutgoingMessages`; e índice parcial `(ContactId, DecidedAtUtc, Id) WHERE "OutcomeJson" IS NOT NULL` en `WhatsAppAssistantRequests`.
    - En `WhatsAppChatReader`, filtrar `UnreadOnly` por `contact.LastInboundSequence > COALESCE(readState.LastReadInboundSequence, 0)` con `LEFT JOIN` (calculando el número exacto de no leídos sólo para las 20 filas ya paginadas), resolver el preview con un único `LEFT JOIN LATERAL` (o columnas de preview en contacto) y retirar `CountChatsAsync` innecesarios de la consulta de bandeja.
    - En `WhatsAppChatQueryService.GetThreadAsync`, separar la elegibilidad pesada de formularios (`source.ListAsync(PageSize=1)`) de la lectura de mensajes solicitada por los avisos (consultándola sólo cuando cambia `LinkRevision`/roles o al habilitar el compositor de formularios).
    - Verificar que las lecturas de presentación usan los cachés existentes de RD7. Las comprobaciones de negocio mantienen sus lecturas autoritativas.
    - Precargar `WhatsAppDeliveryReceipts` en lote (`ListReceiptsAsync(waMessageIds)`) en `WhatsAppWebhookPersistence.ApplyStatusesAsync`; muestrear `WhatsAppOutgoingProcessor.ObserveWorkloadAsync` como máximo una vez cada 30 s con `TimeProvider`; y validar retención en `WhatsAppAudioContentService` con la primera lectura + reloj.
  - **Front:**
    - Conservar `needsPerson=true` en `chat.ts` y verificar el filtro de servidor con dos páginas de chats.
    - Montar `PrivateFormFilesScopeProvider` en `WhatsAppChatPage` / `ChatThread` atado a `chatReadScopeKey` (limpiándolo al desmontar/cambiar de actor o permisos) para no re-descargar miniaturas en cada cambio de chat.
    - En `useFormComposer.ts:103`, activar el intervalo de 1 s únicamente mientras `waitUntil > Date.now()`.
- **Criterios de aceptación:**
  - Test Vitest+MSW de `WhatsAppChatPage`: con 20 chats comunes en página 1 y 3 chats `needsPerson` en página 2, activar «Requieren persona» envía `needsPerson=true` al backend y muestra los 3 chats.
  - `ExplainPlanAssert` verifica `Index Scan` sin `Seq Scan` en `WhatsAppContacts` y `WhatsAppOutgoingMessages`, y `GetThreadAsync` baja de 12–16 a `<= 6` consultas SQL (`SqlCommandCounterInterceptor`).
  - Lote de webhook con 50 estados ejecuta `1` solo `SELECT` sobre `WhatsAppDeliveryReceipts`, y `GET /account/login-methods` con Redis caliente hace `0` consultas SQL.

#### Pedido listo para el chat de `EC-9`

```markdown
## Ticket EC-9 · Chat y Asistente de WhatsApp bajo carga de operadores

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/features/whatsapp.md`, `docs/features/whatsapp-servicios.md`, `../ArquitecturaBaseFront/docs/features/whatsapp-{paginas,api,hooks,componentes}.md` y `docs/guides/validar-un-cambio.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Api/Modules/WhatsApp`, `Application/Modules/WhatsApp`, `Application/Modules/WhatsApp/Services`, `Infrastructure/Caching`, `Infrastructure/Modules/WhatsApp`, `Infrastructure/Modules/WhatsApp/Persistence`, `Api.IntegrationTests/Modules/WhatsApp`, y en el front `src/features/whatsapp/{api,hooks,components}`, `src/shared/hooks`).
4. La sección **Ticket EC-9** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-9** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD lo pendiente de **EC-9** (validación de `needsPerson=true` con datos paginados, migración aditiva de índices de WhatsApp, no leídos por secuencia + preview lateral, reducción del costo de bandeja e hilos con SSE, recibos por lote en webhook, muestreo de `ObserveWorkloadAsync`, `PrivateFormFilesScopeProvider` en el chat y timer condicional en `useFormComposer`). Verificá los cachés de RD7. Actualizá cohortes HTTP si cambia `WhatsAppChatsResponse` y documentación. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```

---

### Ticket EC-10 · Asistente de IA, Consumo y ARCA: índices, loteo N+1, caché Redis y estabilidad de foco

RD6 ya incorporó la lectura rápida del ticket WSAA con respaldo en PostgreSQL. RD7 incorporó caché de consumo de Meta, metadatos de IA, información del negocio, modelos con credencial guardada y tablas WSFEv1. Quedan el control de concurrencia de consumo entre consultas distintas, la prueba de salud del transporte ante un `429` de consumo, el catálogo de puntos de venta, los índices y los cambios de lotes y front.

- **Hallazgos del informe que cierra:** Top 9 completo, Top 10 (ticket WSAA de ARCA), Sección 3.2 (#1, #2, #3), Sección 3.11 (#1, #2) y Sección 3.12 (#1, #2, #3).
- **Problema:**
  1. `AiUsageReader.ListMonthAsync` (`GET /api/ai/usage`) hace **`Seq Scan` completo de `AiAssistantTurns`** por falta de índice líder en `SubmittedAtUtc`; y `FindWorkloadAsync` / `ListPurgeableAsync` hacen `JOIN` de cuentas borradas contra `OwnerUserId` sin índice tras cada turno.
  2. `UsagePage.tsx` usa `staleTime: 0` en `GET /api/whatsapp/usage`, disparando llamadas **en vivo, sin caché ni semáforo a Meta Graph API** (15 s) en cada montaje, cambio de mes y `Alt + Tab`, degradando `WhatsAppHealth` ante un `429`.
  3. `FormAssistantCandidatePolicy` (`forms.assistant-candidates`) ejecuta **150–400+ consultas SQL N+1** recorriendo hasta 100 formularios; `RemoveConversationAsync` y `PurgeBatchAsync` ejecutan bucles `3N+1` bajo el lock global `"ai:assistant:budget"`; y `ObserveCancellationAsync` sondea cada 500 ms trayendo todos los blobs cifrados y tools (`FindTurnAsync`).
  4. `AiSettingsPage` / `useAiModels` llama a OpenAI/Anthropic (hasta 20 páginas) en cada montaje y **de nuevo al guardar ajustes que no tocan la clave** (`revision` en `basis`) más un `GET /api/ai/connection` redundante; `ArtificialIntelligenceInfrastructureRegistration` llama dos veces `AddAiAssistantProvidersAndProtection()`; y `AiAssistantPage` borra toda su caché al desmontar, deshabilita el compositor con `isFetching` en foco, no limpia `accepted` al terminar un turno (duplicando refetches) y hace N+1 `GET` en tarjetas de propuestas reemplazadas.
  5. En ARCA, **cada operación** entra a `ArcaAccessTicketStore.LeaseAsync` abriendo transacción de escritura + `pg_advisory_xact_lock` aun cuando el ticket WSAA de 12 h ya es válido (`FindTicketAsync` `AsNoTracking` está sin usar y no hay caché Redis); `ChoosePointOfSaleAsync` repite SOAP `ListPointsOfSaleAsync`; `ArcaStructuredCatalogFeed` no cachea tablas paramétricas WSFEv1; `PreviewAsync` usa entidades con tracking; y `ArcaVouchers` carece de índices para desencolar `Queued` (`Number IS NULL`) y buscar `MAX(IssuedOn)`.
- **Solución y alcance:**
  - **Back (IA y Consumo):**
    - Migración EF aditiva: en `AiAssistantTurns`, índice parcial `(SubmittedAtUtc, Provider, Model) WHERE "ProviderSteps" > 0` (con `IncludeProperties` para `UsageUnknown, InputTokens, OutputTokens, AudioSeconds`) e índice parcial `(OwnerUserId, ContentExpiresAtUtc, Id) WHERE "ProtectedQuestion" IS NOT NULL`; en `ArcaVouchers`, índice parcial `(Environment, Cuit, PointOfSale, VoucherType, IssuedOn DESC) WHERE "State" = 'Authorized'` e índice parcial `(Environment, Cuit, PointOfSale, VoucherType, CreatedAtUtc, Id) WHERE "State" IN ('Queued', 'Uncertain')`.
    - Conservar la coordinación por clave de `WhatsAppUsageCache` y acotar las llamadas simultáneas de consumo con claves distintas. Verificar que un `429` de analytics preserve la salud del transporte de mensajería.
    - En `FormAssistantCandidatePolicy`, precargar una sola vez por turno `FindRecipientDataAsync`, reglas activas, diseños PDF y catálogos/opciones compartidos por `CatalogId` (bajando de 150–400 consultas a `<= 10` consultas por lote).
    - En `AiAssistantCoordinator.ObserveCancellationAsync`, usar una proyección escalar liviana `FindCancellationStateAsync(turnId)` (`State, Fence, CancelRequestedAtUtc`, 1 consulta escalar sin ciphertexts ni tools); muestrear `ObserveWorkloadAsync` por intervalo (30 s); cargar recibos/conversaciones/tools por lote en `RemoveConversationAsync` y `PurgeBatchAsync`; eliminar el doble `AddAiAssistantProvidersAndProtection()` y evitar doble descifrado de títulos con adjunto.
  - **Back (ARCA):**
    - Verificar el camino de sólo lectura del ticket WSAA existente en RD6 con los nuevos casos de emisión.
    - Cachear en `RedisCache` con `keep` el listado reciente de puntos de venta (TTL 3 min por `ConnectionId`). Usar lectores `AsNoTracking` en `ArcaVoucherService.PreviewAsync` y consolidar la lectura en `ArcaServiceSessionIssuer.OpenChosenAsync` manteniendo las comprobaciones de conexión antes del hit de las tablas WSFEv1.
  - **Front:**
    - En `UsagePage.tsx`, usar `staleTime: 5 * 60_000` y `refetchOnWindowFocus: false` en `whatsAppUsageKey(month)`.
    - En `useAiConnectionEditor.ts` y `useAiModels.ts`, usar directamente `receipt.connection` devuelto por `PUT /api/ai/connection` sin `GET` extra, y basar `useAiModels` en `(provider, keyRevision / credentialState)` sin `revision` general para que cambiar retención o `Enabled` no vuelva a llamar a OpenAI/Anthropic.
    - En `AiAssistantPage.tsx`, `useAssistantConversation.ts` y `FormsProposalCard.tsx`: limpiar `accepted` apenas el turno pasa a estado terminal, deshabilitar el compositor sólo con `isPending` (nunca con `isFetching` de foco), conservar caché corta (`staleTime: 15_000, gcTime: 60_000`) entre rutas del mismo `userId`, y no consultar `assistant-proposals/{id}` en tarjetas ya marcadas `replaced`.
- **Criterios de aceptación:**
  - `ExplainPlanAssert` confirma `Index Only Scan` / `Index Scan` sin `Seq Scan` en `AiUsageReader.ListMonthAsync` y en `ArcaVoucherRepository.FindLastIssuedOnAsync` / `GetNextAsync`.
  - `forms.assistant-candidates` con 30 formularios que comparten 3 catálogos ejecuta `<= 12` consultas SQL (`SqlCommandCounterInterceptor`).
  - `ArcaAccessTicketProvider.GetAsync` con ticket WSAA vigente ejecuta `0` transacciones de escritura y `0` `pg_advisory_xact_lock`.
  - En Vitest+MSW: `Alt + Tab` en `UsagePage` no vuelve a llamar `/api/whatsapp/usage`; guardar retención en `AiSettingsPage` no llama `/api/ai/connection/models`; y `Alt + Tab` en `AiAssistantPage` no deshabilita el compositor ni duplica lecturas de `turns`.

#### Pedido listo para el chat de `EC-10`

```markdown
## Ticket EC-10 · Asistente de IA, Consumo y ARCA: índices, loteo N+1, caché Redis y estabilidad de foco

Seguí paso a paso `docs/guides/programar-con-antigravity.md`.
Antes de escribir código, leé enteros:
1. `AGENTS.md` de `ArquitecturaBase` y de `../ArquitecturaBaseFront`.
2. `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md`, `docs/decisions/0009-redis-como-unico-cache-de-datos.md`, `docs/decisions/0032-sin-redis-la-app-sigue.md`, `docs/features/{inteligencia-artificial,whatsapp,arca}.md`, `../ArquitecturaBaseFront/docs/features/inteligencia-artificial-area.md` y `docs/guides/{agregar-cache,validar-un-cambio}.md`.
3. Todos los `AGENTS.md` del camino de los archivos a tocar (`Application/Modules/{ArtificialIntelligence,BusinessForms,WhatsApp,Arca}`, `Infrastructure/Caching`, `Infrastructure/Modules/{ArtificialIntelligence,WhatsApp,Arca}`, `Api.IntegrationTests/Modules/{ArtificialIntelligence,WhatsApp,Arca}`, y en el front `src/features/{artificial-intelligence,usage,business-forms,arca}`).
4. La sección **Ticket EC-10** de `docs/plans/2026-12-08-escalabilidad-consultas-y-carga.md` y la sección **EC-10** de `docs/specs/2026-12-08-escalabilidad-consultas-y-carga-design.md`.

Implementá con TDD lo pendiente de **EC-10** (migración aditiva de índices en `AiAssistantTurns` y `ArcaVouchers`, concurrencia y salud del consumo de Meta, puntos de venta y lecturas de vista previa de ARCA, precarga por lote en `FormAssistantCandidatePolicy` y borrado/purga de conversaciones, proyección escalar en `ObserveCancellationAsync`, limpieza DI duplicada y correcciones de foco/caché en `UsagePage`, `AiSettingsPage` y `AiAssistantPage`). Reutilizá los cachés de RD6 y RD7. Actualizá documentación y cerrá la fila `EC-10` del plan. Commiteá sólo tus archivos en `main`, sin ramas ni push.
```
