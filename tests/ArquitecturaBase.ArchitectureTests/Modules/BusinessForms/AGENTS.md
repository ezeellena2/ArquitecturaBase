# BusinessForms: aporte de arquitectura

Leer [formularios](../../../../docs/features/formularios.md). El aporte de locks declara dueño y prefijo precisos con IModuleArchitectureContribution.
No relajar fronteras, transacciones ni composición. Registrar las capas reales y retirarlas con el módulo.

FormsTransactionContribution aporta también los Type exactos de sus lectores de selección, pedidos faltantes, respuestas, sugerencias, catálogos, filtros, reglas, diseño PDF y autoría asistida mediante CapabilityReadPorts. La preparación de cultura común sólo lee reglas/diseño; no agrega permiso para escribir ni transporte. El descubrimiento retira estos puertos al borrar el módulo, sin que otra carpeta los nombre. En ReaderOutputExceptions declara lo que sus lectores devuelven sin sufijo Row ni Response, con el motivo: un lote de filas y un modelo neutral de puerto. En StepCoordinators, los tipos sin límite propio que corren más de uno ajeno (ADR 0001), con el motivo de cada uno.

FormMultipleChoiceValueModelTests comprueba Position no nullable con default 0 y CHECK 0–19, conserva ExactlyOneValue y exige los índices únicos RecordId/FieldId/Row/Position y RecordId/FieldId/Row/ItemId, sin los anteriores de una fila por pregunta ni por opción. También fija `Row` (default 0, CHECK 0–99) en valores y referencias y `RejectedRow` nullable, que exige la pregunta. No abre conexión.

FormPersonDataModelTests exige Key reservado, fuente restrictiva, valores JSON con default vacío y revisión independiente sin FK de UserId; no abre conexión.

CatalogFullLoadBoundaryTests limita la carga completa de opciones a la exportación, la importación, las escrituras que convierten valores y los chequeos exhaustivos de presentación o publicación. Revisa también los caminos públicos de los servicios para detectar una carga completa desde el detalle o un selector.

FormAssistantProposalCreationTests fija quién crea desde una propuesta del asistente: sólo los dos servicios dueños leen `IAssistantProposalLookup` (y la importación desde la copia de la planilla, `FormCatalogAssistantImportPolicy`, que no crea nada), sólo `FormDraftProposalService` fija `SaveFormDraftRequest.Proposal`, sólo `FormDraftService` registra la propuesta en la definición y `CreateProposedManual` y `CreateProposedFilters` tienen un único llamador cada una. Un control en el ensamblado de tests comprueba que la regla ve un llamador de más.

FormStoredEnumTests fija las enumeraciones de Formularios guardadas como texto: sumar un valor obliga a editar la lista, y ese es el momento de aplicar la regla de [convivencia de versiones](../../../../docs/guides/migracion.md#convivencia-de-versiones) (un valor nuevo se lee en un despliegue y se escribe en el siguiente). FormRemovalGuideTests compara las tablas que lista la guía para quitar el módulo, y su cuenta, con las del modelo de EF de sus entidades.
