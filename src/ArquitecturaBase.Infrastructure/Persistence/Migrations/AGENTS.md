# Migrations: evolución versionada del esquema

Contiene migraciones EF, sus metadatos y el snapshot. Representa la secuencia que debe poder aplicarse tanto en una base nueva como en un despliegue.

## Al modificar

- Seguí la guía de migración para generar, revisar y comprobar cambios pendientes. Revisá pérdidas de datos, índices, filtros y `Up`/`Down`.
- No cambiar una migración ya aplicada para resolver un cambio nuevo; creá la siguiente. Un ajuste manual del SQL generado debe quedar coherente con el modelo y el snapshot.
- Portabilidad: filtros del modelo en una sola línea; SQL multilínea de migraciones usa `.ReplaceLineEndings("\n")` en el argumento. `MigrationSqlPortabilityTests` inspecciona valores efectivos del snapshot, Designers y operaciones Up/Down, y compara el modelo sin conectarse a la base.
- Convivencia con la versión anterior ([regla](../../../../docs/guides/migracion.md#convivencia-de-versiones)): `MigrationCoexistenceTests` rechaza, en las migraciones posteriores a `20261116130834`, un CHECK sobre una tabla existente que mencione una columna ya escrita por la versión vieja, una columna que pasa a aceptar nulos, un borrado junto con su reemplazo y un renombre; una excepción se anota con su motivo.
- EF construye el host de diseño: necesita configuración de `appdb` y `cache`; crear el bundle no requiere conectarse a Redis.
- Production aplica el bundle antes de la imagen y la Api valida el estado; no habilitar migraciones automáticas en producción.

La migración de sugerencias y audio conserva Conversation y bytea vacío como defaults para el intervalo bundle→imagen. Su Down bloquea las tablas del canal y rechaza hechos Assistant o QuickReplies antes del DDL; sólo el audio representable vuelve a Media sin transcripción.

AddCatalogValueType agrega el tipo cerrado con default Text y valores nullable de ítems/referencias; Down bloquea las tres tablas y rechaza tipos distintos de Text o valores guardados antes de quitar columnas (FormCatalogValueMigrationTests).

AddCatalogImportMarker agrega las dos columnas nullable de la última planilla aplicada y su CHECK de pareja; Down quita esa metadata conservando las columnas históricas.

AddFormMultipleChoiceValues agrega Position con default 0 y CHECK 0–19 y ajusta los índices únicos para varias elecciones; Down bloquea definiciones, campos, valores y referencias y rechaza multiChoice, Position > 0 o varias referencias antes del DDL.

AddCatalogFieldsAndPresentation agrega FieldsJson/PresentationJson nullable para Manual, FieldValuesJson con default `{}` e índice GIN, y snapshot en referencias; Down bloquea las tres tablas y rechaza metadata o valores E2 (FormCatalogFieldsMigrationTests).

AddFormPersonData crea las tablas de atributos y valores con Key y UserId únicos, CHECK de fuente y FK restrictiva al catálogo; Down bloquea ambas tablas y rechaza cualquier fila antes del DDL.

AddCatalogAndPersonAttributeOriginalCulture agrega `OriginalCulture` con default `es` a catálogos y atributos de personas; Down bloquea ambas tablas y rechaza un catálogo no propuesto o un atributo con original distinto de `es`.

AllowCatalogItemsWithoutSpanishText vuelve nullable `TextEs` de las opciones; Down bloquea la tabla y rechaza una opción sin texto en español.

AddFormRecordRows suma `Row` (0..99, default 0) a valores y referencias con índices únicos `(RecordId, FieldId, Row, Position|ItemId)` y `RejectedRow` nullable al recibo (exige `RejectedFieldId`), sin reescribir filas; Down bloquea respuestas, valores, referencias y recibos y rechaza versiones con respuestas y bloque, `Row > 0` o `RejectedRow` (FormRecordRowsMigrationTests).

AddExternalCatalogs suma el tipo `External` (un catálogo que mantiene un módulo, de sólo lectura) con las cuatro columnas nullable del feed (`FeedRefreshedAtUtc`, `FeedFailedAtUtc`, `FeedFailureCode` y `FeedLeaseUntilUtc`), que un CHECK deja sólo para `External`, y amplía los CHECK de filtros y de tipo de valor. No reescribe catálogos. Down toma el lock de la tabla y rechaza un catálogo `External` antes de cualquier DDL; FormExternalCatalogsMigrationTests prueba ese rechazo con las columnas intactas.

DeferActiveRuleSetKey deja la clave de la definición a su conjunto de reglas activo como `DEFERRABLE INITIALLY DEFERRED` y `NO ACTION`, que EF no modela, y la saca del modelo: así «Agregar» desde la biblioteca guarda en un commit la definición y su primer conjunto activo, que se apuntan entre sí. Down vuelve a la clave inmediata con su índice. FormActiveRuleSetKeyMigrationTests prueba que se controla al confirmar, que conserva las filas y que vuelve a inmediata.

AddWhatsAppPendingTapsIndex agrega sólo el índice filtrado `IX_WhatsAppMessages_PendingTaps` (toques entrantes sin atender, por `OccurredAtUtc`), con el que el procesador busca los toques de los avisos dentro de su ventana; no toca filas y su Down sólo lo quita.

AddArcaVoucherLiveCreditNoteAndPdfDueIndexes agrega sólo dos índices filtrados a `ArcaVouchers`: el único de una nota de crédito viva por factura (H27) y el de los autorizados sin PDF por `NextAttemptAtUtc` (H34); no toca filas y su Down sólo los quita.

AddArcaVoucherReviewedLastAuthorized agrega sólo la columna nula `ReviewedLastAuthorized` a `ArcaVouchers`: el último autorizado de ARCA que vio la revisión de un número, para que emitir valga para ése (H3, ADR 0031). Sin datos que mover.

AddFormRecordVoidReasonCode agrega `VoidReasonCode` (nullable, hasta 128) a las respuestas, para el código del motivo de una anulación que decide el sistema («No se emitió»), y cambia `CK_BusinessFormRecords_Void`: una respuesta anulada lleva un texto o un código, uno de los dos. No reescribe las anulaciones existentes; la imagen anterior siempre escribe el texto. Down bloquea la tabla y rechaza, antes del DDL, una anulación con sólo el código; no inventa un texto. FormRecordVoidReasonCodeMigrationTests prueba Up/Down/Up y ese rechazo.

AddFormDocumentReading agrega `DocumentReadingJson` (jsonb, nullable) a `FormDefinitions` y a `BusinessFormVersions`: la lectura de documentos del borrador y la que se sella al publicar (DOC1). No reescribe filas. Down bloquea las dos tablas y rechaza, antes del DDL, un borrador o una versión con lectura; FormDocumentReadingMigrationTests prueba Up/Down/Up y ese rechazo.

AddAssistantDocumentReading suma `IsDocument` (falso por defecto) a los recibos del asistente con su CHECK (nunca audio y documento a la vez) y el índice del cupo, y hace que el índice de turnos activos excluya los propósitos 1 y 2. Up repone `IsDocument` sólo desde el propósito sellado de un turno retenido. Down bloquea los turnos y rechaza, antes del DDL, una lectura activa, que el índice anterior tomaría por una interpretación; nunca cierra ni borra operaciones. AiAssistantDocumentReadingMigrationTests prueba Up/Down/Up con ese rechazo.

AddWhatsAppAssistantAgent crea `WhatsAppAssistantAgents` (`IsMain` único filtrado, perfil/casos/límites en JSONB y CHECK de idioma), suma marca de derivación al contacto (`HandoffReasonCode`, `HandoffReason`, `HandoffAtUtc`), `AssistantReplyJson`/`OutcomeJson` en salidas, mensajes y referencias, `IsAssistantHandoff` en salidas, y `OperationRequestId`/`ActionOrdinal` en referencias. Down bloquea las cinco tablas y rechaza cualquier uso antes del DDL (WhatsAppAssistantAgentMigrationTests).

AddWhatsAppInboundDocuments suma a `WhatsAppMessages` las columnas `Document*` e índices filtrados de documentos entrantes y vuelve nullable clave/SHA-256/tamaño de `FormReceivedDocuments`, sin reescribir filas. Down bloquea la bandeja, rechaza documentos sin copia, vuelve `ReceivedDocument` a `Media` y quita las columnas (WhatsAppReceivedDocumentMigrationTests, FormReceivedDocumentFileMigrationTests).

AddWhatsAppSharedContent (W3) suma a `WhatsAppMessages` la dirección de un lugar (`LocationAddress`), el contacto compartido (`ContactName` y `ContactPhonesJson`, jsonb) e `IsResend`; `IsResend` a `WhatsAppOutgoingMessages` (falso en las de antes), y lo que tomó un envío a `WhatsAppFlowSessions` (`SharedContentJson`, jsonb, y `ProtectedSharedValues`). No reescribe filas ni reclasifica los `Other`. Su Down bloquea las tres tablas y se niega, antes del DDL, si hay un reenvío o algo tomado; vuelve a `Other` los mensajes `Contact`, con su fila, y quita las columnas. WhatsAppSharedContentMigrationTests prueba Up, Down y Up y la negativa.

AddWhatsAppDocumentQuestions (tarea 9 de documentos, regenerada sobre W3) suma `ListButton` (hasta 20, nullable) a `WhatsAppOutgoingMessages`: la etiqueta del botón de una lista, la pregunta de un documento con más de tres formularios o con nombres largos. No reescribe filas. Su Down bloquea la tabla y se niega, antes del DDL, si una lista guarda su botón; WhatsAppDocumentQuestionsMigrationTests prueba Up, la negativa y Down y Up sin listas.

AddReceivedDocumentRows (VC1-A) suma a `FormReceivedDocuments` `SheetName`, `RowNumber`, `RowOrder`, `RowKind` y `NotSentReason` (completado en los que no se pudieron mandar), el índice único con la fila y nulos no distintos, el de `Sha256` de las filas y sus CHECK. Down bloquea la tabla y rechaza una fila antes del DDL; FormReceivedDocumentRowMigrationTests prueba Up/Down/Up.

AddFormDocumentProposals crea `FormDocumentProposals` (DOC6: único por quien pidió y su UUID, los documentos y los pendientes de releer en `uuid[]`, la FK restrictiva al borrador y un CHECK que deja releer sólo con borrador). Down bloquea la tabla y rechaza, antes del DDL, cualquier pedido; FormDocumentProposalMigrationTests prueba Up/Down/Up y ese rechazo.

AddWhatsAppSpreadsheetLoads (VC1-A, tarea 29) suma `Footer` (hasta 60) y `SpreadsheetRowsJson` (jsonb) a `WhatsAppOutgoingMessages` y `SpreadsheetRowsJson` a `WhatsAppMessages`: el pie del Flow de una carga y «Por qué lo propuso» del aviso de las cargas. No reescribe filas. Down bloquea las dos tablas y se niega, antes del DDL, si alguna los guarda; WhatsAppSpreadsheetLoadsMigrationTests prueba Up, la negativa y Down y Up.

EncryptWhatsAppSendContent (H16, ADR 0030) pasa a `bytea` el cuerpo y el punto de un envío y el porqué de una referencia, y vacía lo que había (`USING NULL`, confirmado por el usuario): PostgreSQL no convierte texto, número ni jsonb a `bytea`. Down toma los locks de las dos tablas y rechaza, antes del DDL, cualquier contenido cifrado; WhatsAppSendContentEncryptionMigrationTests prueba el cifrado, la lectura, el rechazo por cada tabla y Down y Up sin contenido.

EncryptWhatsAppOutgoingContent (H16, parte 2) hace lo mismo con lo que dice una salida (`Body`, `QuickRepliesJson`, `AssistantReplyJson`, `ListButton`, `Footer`, `SpreadsheetRowsJson`, `DocumentName`); Down se niega con cualquiera de ellas cifrada, y WhatsAppOutgoingContentEncryptionMigrationTests lo prueba igual.

EncryptWhatsAppMessageContent (H16, parte 3) hace lo mismo con las trece columnas de contenido de un mensaje, y WhatsAppMessageContentEncryptionMigrationTests lo prueba igual. Un test que baja por debajo de H16 vacía antes el contenido (`WhatsAppChatContentMigration`) y escribe lo de antes en el esquema anterior al cifrado.

FoldersAsMenus (CM1 a CM6) es el primero de dos despliegues: deja dos niveles y quita sólo el CHECK viejo del ícono; `MenuPlacement` y su CHECK quedan, con default `None`, hasta la migración siguiente ([pendiente](../../../../docs/plans/verificacion-y-produccion.md)). Lo prueba FormFolderMenuMigrationTests.

AddHelpdeskChannelRequestOrigin suma `Origin` (`App` por defecto) y `ProposalId` (nullable, con índice único filtrado) a `HelpdeskRequests`, sin reescribir filas; su `Down` bloquea la tabla y se niega antes del DDL si un pedido vino de un canal (`Origin` distinto de `App` o con `ProposalId`). Lo prueba HelpdeskRequestPersistenceTests.

AddWhatsAppAssistantSupportCase suma `SupportCaseActive` (`boolean`, `true` por defecto) a `WhatsAppAssistantAgents` sin reescribir filas; su `Down` bloquea la tabla y se niega antes del DDL si el caso quedó desactivado o si un caso propio usa `SupportRequest`. Lo prueba WhatsAppAssistantAgentMigrationTests.

AddHelpdeskTicketCheckAndBackfillClosedAt suma `TicketCheckedAtUtc` (nullable) a `HelpdeskRequests`, la última consulta puntual del ticket al abrir un pedido (una por minuto), y le pone `ClosedAtUtc` a los pedidos cerrados antes de AddHelpdeskRequestClosureAndDeletedStatus con la mejor fecha que tienen (`ModifiedAtUtc`, o `CreatedAtUtc`), para que la pasada diaria también los borre. Su Down quita sólo la columna: la fecha rellenada vale igual en el esquema anterior. Lo prueba HelpdeskRequestPersistenceTests.

AddHelpdeskSystemRequestsAndConfirmation (fase 6 de Soporte) vuelve nullable `RequesterUserId` de los pedidos y `AuthorUserId` de las respuestas (anotadas en `MigrationCoexistenceTests`) y suma `FailureFingerprint` (único filtrado), `FailureOccurrences` y `ConfirmedAtUtc`, sin reescribir filas. Su Down se niega con un pedido «Sistema» o una respuesta `Fixed`, `StillHappening` o `Recurred`. Lo prueba HelpdeskSystemRequestPersistenceTests.

AddHelpdeskConfirmationDays suma `ConfirmationDays` a `HelpdeskSettings` con 7 por omisión en la base, para la fila guardada y la imagen anterior.

AddFormDocumentProposalRereadThrows (MW4) suma `RereadThrowIds` (`uuid[]`, nullable) a `FormDocumentProposals` para persistir los lanzamientos por documento en la relectura (`MaxThrows = 3`).

AddBusinessFormCatalogResponseCounts (A5) crea en SQL (`FormCatalogResponseCountSql`) las cuentas de respuestas por catálogo y formulario y sus triggers, y las llena bajo lock; no cambia el modelo EF.

AddApplicationUserListingIndexes (EC-2) agrega los dos índices parciales filtrados por `NOT "IsDeleted"` en `AspNetUsers` (`IX_AspNetUsers_NotDeleted_CreatedAtUtc_Id` e `IX_AspNetUsers_NotDeleted_IsActive_CreatedAtUtc_Id`); 100 % aditiva, `Down` sólo los quita.

AddFormIcons (IW1-B) suma `Icon` (nullable) a carpetas, formularios y catálogos, y pasa el dibujo de cada carpeta (`MenuIcon`) al emoji más parecido, con la tabla bajo lock. Es el primero de dos despliegues: `MenuIcon` queda hasta el siguiente ([pendiente](../../../../docs/plans/verificacion-y-produccion.md)). `Down` sólo quita las tres columnas. Lo prueba FormFolderMenuMigrationTests.

DetachLoginLinks (AB-49) está vacía a propósito: el despliegue siguiente borra `LoginLinks` a mano ([pendiente](../../../../docs/plans/verificacion-y-produccion.md)). DropSystemSettingsEmailLogoUrl (AB-270) borra una columna que ya no está en el modelo.

## Referencias

- [Comandos y revisión obligatoria](../../../../docs/guides/migracion.md).
- [Bundle antes de imagen](../../../../docs/guides/despliegue.md).
- [Pruebas de migraciones](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Persistence/MigrationsTests.cs).
