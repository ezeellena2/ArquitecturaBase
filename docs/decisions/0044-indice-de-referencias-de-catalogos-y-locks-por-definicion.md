# ADR 0044: índice transaccional de referencias de catálogos, locks por definición y lecturas acotadas en Formularios

## Estado

**Aceptada**, 2026-12-08. Rige desde los tickets `EC-3` (locks por definición, índices base y lecturas acotadas) y `EC-6` /
`EC-7` (índice `BusinessFormCatalogReferences` y retiro de cargas completas de opciones) del
[plan de escalabilidad](../plans/2026-12-08-escalabilidad-consultas-y-carga.md). Complementa el
[ADR 0001](0001-transaccion-explicita-por-caso-de-uso.md), el [ADR 0008](0008-nombres-de-repositorios-y-lectores.md), el
[ADR 0009](0009-redis-como-unico-cache-de-datos.md), el [ADR 0018](0018-robustez-proporcional-al-efecto.md) y el
[ADR 0032](0032-sin-redis-la-app-sigue.md).

## Contexto

El módulo opcional `BusinessForms` concentró inicialmente todas sus escrituras bajo un único advisory lock global
`"forms:definitions"`, calculó el conteo de uso y la posibilidad de borrado de catálogos escaneando recursivamente columnas
JSONB y textos de diez tablas en cada lectura (`FindUsageCounts` y `ListUsesAsync`), y materializó catálogos completos de
hasta 10.000 opciones (`ListAllItemsAsync`) para resolver etiquetas de catálogos fuente, chequeos de presentación y opciones
de reglas o sugerencias.

Con miles de respuestas acumuladas y decenas de personas operando en simultáneo, las lecturas degradan a `O(toda la base)` y
las capturas, aprobaciones, anulaciones o ediciones sobre formularios distintos hacen fila detrás del mismo candado global.

## Decisión

1. **Particionar la concurrencia de Formularios por agregado:** la autoría usa `"forms:definitions"` al crear, al cambiar el
   nombre visible o el prefijo y si la primera lectura observa una revisión distinta de la esperada. La purga global de
   `FormDraftChanges`, el borrado de opciones y las operaciones
   transversales de Datos de personas conservan el lock global. Toda escritura sobre un formulario existente adquiere su propio candado
   `"forms:definition:{definitionId:N}"`, serializando numeración (`AllocateRecordNumber`), captura, corrección, anulación,
   aprobaciones, acciones, reglas, diseño PDF, sugerencias, publicación y ciclo de vida de ese formulario sin bloquear a los
   demás. El envío y el retiro del canal toman esa misma clave antes de revalidar el formulario. Cuando una operación requiere
   varios locks, respeta este orden:
   recibo → `forms:definitions` (cuando corresponde) →
   `forms:definition:{definitionId}` (ordenados cuando hay varios) → `forms:person-attributes` si hay filtros por persona → `forms:catalog-key:{key}` →
   `forms:catalog:{catalogId}` (ordenados) → `forms:folders`.
   Cada guardado de borrador toma los locks de sus catálogos fuente y los de las opciones fijas de sus filtros.
   El borrado de un catálogo toma su candado, bloquea su fila antes de consultar el índice y toma carpetas al borrar.
   Si el guardado se confirma primero, el borrado ve el nuevo uso. La existencia y la actividad de la fuente se
   validan al publicar.
2. **Cachear la configuración del módulo (`BusinessFormsSettings`) en Redis:** `FormSettingsReader` carga `settings:forms:v1`
   con `RedisCache.GetOrCreateInOwnScopeAsync` y TTL de 60 s. `FormSettingsCache` invalida la clave después del commit de
   `FormSettingsService.UpdateAsync`. Si Redis no responde, el lector usa PostgreSQL ([ADR 0032](0032-sin-redis-la-app-sigue.md)).
3. **Mantener transaccionalmente la tabla `BusinessFormCatalogReferences` (`EC-6`):** cada escritura que vincule o desvincule
   un catálogo actualiza ese índice relacional dentro de su mismo `IUnitOfWork.ExecuteInTransactionAsync`. Los triggers
   de PostgreSQL registran las filas dueñas que cambian, también en operaciones por conjunto y desde la imagen anterior.
   Comparten la extracción con el backfill idempotente al arrancar mediante `IDatabaseSeedParticipant`.
   El índice conserva la identidad de cada versión y respuesta para los conteos de BC1-A.
4. **Prohibir la carga completa de opciones (`ListAllItemsAsync`) fuera de exportación e importación masiva (`EC-7`):** toda
   página, desplegable, vista previa o validación resuelve en SQL únicamente los identificadores requeridos o delega en
   búsqueda paginada en servidor.

## Consecuencias

- Las capturas de respuestas, correcciones, aprobaciones y ediciones en distintos formularios escalan en paralelo en
  PostgreSQL.
- Los índices de EC-3 cubren el último comprobante de borrador, el conteo de respuestas vigentes y la búsqueda de acciones abiertas.
  `ApplySort` evita repetir en `ORDER BY` las subconsultas anulables cuya primera fila puede proyectarse con una unión lateral.
- Cada nuevo escritor de un formulario individual toma `LockDefinitionAsync(definitionId)`. Desde EC-6, cada consumidor que
  persiste referencias a catálogos las registra en `BusinessFormCatalogReferences` dentro de su transacción.
- En despliegues con varias instancias, el cambio de claves requiere un corte coordinado de los escritores de Formularios.
  Una instancia que todavía usa la clave global para esas escrituras no comparte la exclusión con la que ya usa la clave por definición.

## Alternativas descartadas

- **Mantener `"forms:definitions"` y optimizar sólo las consultas internas:** reduce la duración del bloqueo pero mantiene un
  punto único de serialización entre formularios independientes bajo carga concurrente.
- **`SELECT ... FOR UPDATE` sobre `FormDefinitions` como único mecanismo sin advisory lock por definición:** no cubre caminos
  que verifican recibos, operaciones o tareas antes de cargar la entidad seguida ni compone de forma uniforme con el orden de
  advisory locks de catálogos y carpetas del módulo.
- **Índices GIN sobre los JSONB de las diez tablas en lugar de `BusinessFormCatalogReferences`:** no evita recorrer múltiples
  tablas históricas en cada página de catálogos ni resuelve `COUNT(DISTINCT formulario)` en tiempo constante por fila.

## Enmiendas

**Enmienda (2026-12-13, A5, EC-6 y EC-7 de la [revisión integral del 12/12](../reviews/2026-12-12-claude-revision-integral.md)): lo que
crece con el historial.**

- **Usos sin las referencias de las respuestas (A5):** `ListUsesAsync` lee cada tipo de referencia por su rango de
  `(CatalogId, TargetKind)`, sin materializar las del catálogo, y toma las respuestas de `BusinessFormCatalogResponseCounts`:
  cuántas respuestas de cada formulario tienen el catálogo. Las mantienen dos triggers por sentencia sobre el índice
  (`FormCatalogResponseCountSql`): una respuesta cuenta cuando llega su primera referencia al catálogo y deja de contar cuando
  se va la última, como antes contaba `COUNT(DISTINCT SubjectId)`. Quien escribe respuestas tiene el candado de su formulario
  hasta el commit, así que dos escrituras no cuentan a la vez la misma fila. El detalle, el listado y el borrado de un
  catálogo ya no leen las referencias que dejan sus respuestas.
- **Guardar sólo lo que cambia (EC-7, punto 4):** si un guardado no ordena, no mueve ni borra opciones y sus campos conservan
  válido todo lo guardado, lee sólo las opciones que cambia, las que un valor «único» suyo podría repetir y, de cada fuente,
  las opciones que nombran sus valores; responde el detalle que lee el GET después del commit. Leen el catálogo entero la
  exportación, la importación, el feed de un módulo, el cliente emitido, el alta repetida y el guardado que ordena, borra o
  revisa lo guardado; `CatalogFullLoadBoundaryTests` lo fija también por llamadores indirectos y para
  `IFormCatalogRepository.ListItemsAsync`.
- **Borrar opciones sin el lock global (A5):** el punto 1 ya no vale para el borrado de opciones: toma sólo el candado de su
  catálogo. Todo lo que puede nombrar una opción lo toma antes de guardar (la captura, el borrador, las reglas, las sugerencias,
  las opciones de otro catálogo y los datos de las personas), así que nada la nombra entre la revisión de usos y el borrado.
  Los usos de una opción (`ListItemUsesAsync`) se buscan en el índice por `(CatalogId, ReferenceId)`, sin recorrer los JSON de
  toda la base.
- **Borrar dependientes en SQL (EC-6):** el borrado de un catálogo sin uso saca sus opciones y sus membresías con una sentencia
  cada una (`ExecuteDelete`), sin cargarlas; es la única excepción del módulo a la regla de borrados en bloque.
