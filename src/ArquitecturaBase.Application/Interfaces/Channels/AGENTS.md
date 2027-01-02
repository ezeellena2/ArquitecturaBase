# Channels: puntos de extensión del núcleo

Los puertos por los que el núcleo habla con un módulo sin nombrarlo.

IClientCapabilitySource aporta identificadores instalados. Settings los compone fuera del caché y rechaza duplicados. IAssistantCapabilitySource declara capacidades versionadas, permisos por Actor/Subject, presupuesto y codec del dueño. IAssistantCapabilityExecutor ejecuta en aislamiento. Las fuentes locales no guardan ni abren UoW. Una familia externa lista ofertas aprobadas localmente. Su dueño consulta el proveedor por su puerto y tramita cambios de esquema en su caso de uso. El modelo nunca elige destino, identidad ni permisos. Sólo en `IAssistantPersonalReadSource` puede proponer una consulta. Su dueño valida la lectura y la revisión. El canal revalida la entrega al titular.

## Al modificar

- `IPermissionCatalogSource` aporta códigos y textos de un módulo mediante `TryAddEnumerable`. No requiere versión apagada: sin fuentes el catálogo mantiene los permisos del núcleo.
- `IReportSource` aporta un reporte (`TryAddEnumerable`, sólo lee): [receta](../../../../docs/guides/agregar-un-reporte.md).
- `IExternalDataReader`: la lectura fija de un módulo sobre [otra base](../../../../docs/features/bases-externas.md#lecturas-de-un-módulo), entera o con error.
- `IExternalDataCache`: guarda esa lectura cinco minutos.
- `ILiveNoticeTypeSource` declara los tipos de aviso en vivo (`<prefijo>.<nombre>`) de un módulo y los permisos que habilitan a recibirlos, mediante `TryAddEnumerable` y sin versión apagada ([ADR 0043](../../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md)).

- Los adaptadores opcionales se registran dentro del módulo.
- Distinguí un puerto reemplazable (`TryAdd`), uno por canal (`TryAddEnumerable`) y uno que avisa a todos los participantes; no inventar un adaptador apagado por simetría.
- Los participantes no abren límites ni guardan. Respetan el lock y la transacción del caso de uso que los invoca.
- Probá el caso con el módulo prendido, apagado y quitado cuando el puerto debe seguir funcionando.

## Referencias

- [Módulos opcionales](../../../../docs/architecture/backend.md).
- [Vínculos e invitaciones por canales](../../../../docs/features/administracion.md).
- [Verificación al quitar un módulo](../../../../docs/guides/quitar-whatsapp.md).

`IStructuredFormChannel` es el puerto neutral de formularios estructurados (`TryAddEnumerable`, sin versión apagada; duplicados como error de composición; sin canales, BusinessForms publica sólo en la app). `Check` es consulta local pura sin UoW, locks ni proveedor; aceptación durable, estado y vista previa se invocan fuera de transacciones de otro módulo. Modelos en `Models/StructuredData`; JSON y mapeo quedan en el adaptador.

`IStructuredFormSource` da selección neutral: destinatario e idioma resueltos por servidor, formularios publicados que el asistente puede mandar (`ListAssistantFormsAsync`; a una cuenta, `ListOfferableFormsAsync`) y aclaración real por propuesta auténtica y destinatario con pregunta fija y referencias con etiquetas del dueño. El núcleo aporta fallback apagado (`TryAddSingleton`) y BusinessForms lo reemplaza verificando permisos y su lector SQL activo, sin intérprete de payloads opcionales en el núcleo.

IStructuredRecordSink e IStructuredRecordSource capturan y leen registros por un canal, sin tipos de proveedor ni JSON bruto; el núcleo aporta las versiones apagadas y BusinessForms las reemplaza. Conversando (AB-338): `CaptureConversationAsync` guarda (el dueño arma la oferta, revisa la versión y da el error con su pregunta e ítem), `FindConversationMoveAsync` da la versión de hoy tras `ConversationUnavailable` (CC-D10) e `IStructuredConversationProposalSource` aplica sin guardar lo que propone el asistente (E4).

`IStructuredConversationSource` (AB-338, CC8-A) le da a un canal lo que ve quien sigue una carga conversada (nombre del formulario, obligatorias y preguntas visibles con su valor) y las respuestas guardadas por recibo, con número y estado; sólo lee y no pide permisos: el canal decide quién ve los valores. Apagado, `null` y ninguna.

`IStructuredRecordOriginSource` aporta origen histórico por lote para la planilla y el detalle. Se consume como colección opcional; sin adaptadores, el origen queda sin información. Sólo DTO neutral, actor y recibos opacos: sin consultas del módulo consumidor a tablas de otro módulo.

`IStructuredRecordActionChannel` aporta entrega durable opcional de acciones sobre registros autorizados (colección opcional sin fallback; ids duplicados fallan composición). El motor fija destinatarios, idioma y contenido; el canal deduplica por `RunId` opaco y destinatario, conserva el contacto y publica evidencia tipada; consultar un incierto no autoriza reenviarlo. Admite hasta tres botones (`Choices`) y entrega cada toque a `IStructuredRecordActionReplySink` (run, persona, id y toque) fuera de su UoW: el dueño decide en la suya, responde igual al mismo toque e ignora otro, y sólo con `Applied` devuelve un texto opcional que el canal manda una vez; varios mensajes del mismo run derivan claves propias.

`IPrivateFileRetentionSource` aporta referencias durables privadas por lotes a la limpieza del núcleo. Colección opcional sin adaptador apagado; no abre transacciones ni escribe. La ausencia de fuentes conserva la limpieza normal; una falla se propaga antes de borrar el lote. El núcleo no interpreta prefijos de módulos.

La revisión de entrega usa evidencia humana tipada y atribuida del consumidor. El canal sólo aplica la decisión sobre una salida incierta; no reenvía ni genera un recibo del proveedor. La llamada queda fuera de la UoW del módulo dueño del registro.

ObserveAsync del canal de acciones consulta sólo evidencia local por lote de pares ejecución/destinatario. No consulta al proveedor, no escribe ni reserva trabajo; ausencia de fila no prueba un fallo y no habilita retry.

IAssistantOperations es el puerto productivo neutral del motor opcional: disponibilidad local, aceptación durable y recuperación por RequestId con contexto de servidor. El núcleo registra fallback notInstalled; AI reemplaza el adaptador. Submit/Get/Cancel no se invocan dentro de una UoW ajena. Cancel comprueba el contexto sellado y permite frenar una operación propia aunque haya perdido permisos; no revela contenido ni afecta otro canal. No elegir Actor/Subject ni permisos desde HTTP/modelo; Get compara el alcance sellado y revalida antes de descifrar.

IAssistantProposalLookup lee, para que actúe su dueño, una propuesta de un turno completo del mismo actor (Inicio, o un canal en modo Asistente con Actor igual a Subject) por su RequestId, revalidando sello, acceso y reserva de permisos antes de descifrar. Dice si la reemplazó una posterior de la misma capacidad o de su grupo (las que el llamador nombra reemplazables entre sí) en esa conversación; la procedencia es la hora del turno en Inicio y el instante sellado en un canal. Trae el descriptor de la planilla del turno, propia o heredada (clave, nombre, media type, tamaño y SHA-256). Apagado, Unavailable; la IA lo reemplaza. Lo consumen el dueño de lo que la propuesta crea, que antes busca lo ya creado, y el que importa su planilla.

IBusinessKnowledgeSource da a un canal sólo los hechos confirmados de Información del negocio, por zona y con id estable, con el estado de cada zona y cuántas preguntas no tienen respuesta; nunca un texto sin revisar. El núcleo registra `UnavailableBusinessKnowledgeSource` (`NotInstalled`) y la IA lo reemplaza.

IStructuredCatalogProposalSink recibe una propuesta tipada auténtica y su procedencia del motor. El dueño la valida y guarda dentro de su único caso de uso; el consumidor llama fuera de una UoW propia. Sin el módulo dueño, la versión del núcleo responde `SystemQueryErrors.NotFound`.

IStructuredAuthoringProposalChannel deja a un canal mostrar una propuesta de autoría del asistente (formulario, catálogo Manual o de personas, o importar una planilla en un catálogo) como resumen y crearla con un botón (IA3-A): `Summarize` recibe el pedido de la operación y devuelve título, hasta diez líneas en el idioma de la persona y cuántas quedan (con una planilla, también sus filas), o null si no es del dueño instalado; una importación (`Import`) no se crea: su resumen trae la ruta de la app donde se revisa, que arma el dueño con el pedido y la propuesta. `CreateAsync` crea con la persona del contexto y el pedido de la operación, que el dueño guarda con lo creado, y devuelve la ruta de la app donde se revisa. El canal no lee el payload del dueño y comprueba él mismo que el botón sea de la última propuesta. El núcleo aporta la versión no disponible y BusinessForms la reemplaza; se llama fuera de toda UoW.

IStructuredAttachmentReader deja a Inicio y a un canal leer un archivo adjunto al asistente: `CanAttachAsync` dice qué puede adjuntar la cuenta nombrada (nunca el usuario actual: el canal corre en un worker), planillas y documentos por separado, y `PrepareAsync` devuelve la primera hoja, el documento preparado o el motivo del rechazo con el tipo de archivo, sin `Error` entre módulos; `PrepareRowsAsync`, las filas de todas las hojas para cargarlas (VC1-A), o `TooManyRows`. El tipo sale de los bytes, nunca de la extensión. Sólo lee: no guarda archivos ni toca la base. El núcleo aporta la versión no disponible y BusinessForms la reemplaza.

IStructuredDocumentChannel deja a un canal registrar en formularios un documento que le mandaron, idempotente por canal y fuente (formularios hace su copia y decide con la propuesta del motor), preparar el formulario elegido para mandarlo y anotar «Otro»; devuelve qué decirle a la persona, sin `Error` entre módulos. El núcleo aporta la versión no disponible y BusinessForms la reemplaza; se llama fuera de toda UoW.

IStructuredMissingFormRequestSink recibe el mensaje opaco estable, fecha original, contexto y propuesta auténtica del motor. BusinessForms conserva su única UoW; el canal llama fuera de la propia y sólo después puede confirmar su aviso fijo. El fallback del núcleo responde `NotFound`; no se interpreta un payload de módulo en el canal.

IStructuredFormChannelStateSource lee evidencia local por lote de definiciones: último vencimiento vigente, replies durables pendientes y estado y fecha de deprecación sustentados por la evidencia durable de cada Flow. La ausencia de pendientes no confirma deprecación. No llama al proveedor ni escribe. El núcleo aporta un fallback vacío, reemplazable por el módulo del canal; una falla de lectura se propaga y nunca se interpreta como ausencia de envíos. BusinessForms lo consume para metadata y para impedir el borrado bajo el lock de la definición.

IStructuredFormRetirementSource confirma por lote qué pares DefinitionId/VersionId ya no se usan. El canal abre su propio límite y toma el LockSelectionAsync de la definición antes de su lock de publicación; el adaptador no abre una UoW ni escribe entre módulos. Sin dueño instalado, el fallback devuelve vacío: una referencia desconocida nunca autoriza deprecación. Una falla de lectura se propaga.

IAssistantOperationCompletionSignal avisa el cierre de una operación a cada suscriptor registrado con `TryAddEnumerable` por su ChannelId opaco, en la UoW del cierre (ADR 0039): cada módulo interesado publica su aviso con el outbox y un rollback lo descarta. No transporta contenido. Colección opcional sin adaptador apagado en el núcleo; cada módulo suma el suyo e interpreta sólo sus identificadores.

`IStructuredFormPublicationSignal`, `IStructuredFormRetirementSignal` e `IStructuredRecordActionSignal` avisan entre formularios y canales en la UoW del cambio, sin nombrarse (MW4): avance del canal, retiro de versión y entrega/revisión de aviso; el núcleo registra `Disabled*` y cada dueño reemplaza el suyo.

`IStructuredFormStandardSource` aporta los estándares de la biblioteca de formularios (BI1-A, [ADR 0029](../../../../docs/decisions/0029-biblioteca-de-estandares.md)) como datos: el formulario en el formato del borrador (con las casillas de sus preguntas atadas, IV2-A), qué pregunta guarda cada dato, los catálogos por su `Key` y la opción con que empieza una pregunta de catálogo atada, por su código (IV1-A), y las reglas con que empieza una copia, por los `localId` de su borrador. Colección opcional sin adaptador apagado: sin fuentes la biblioteca está vacía; una clave repetida entre fuentes es error de composición. Sólo datos, sin efectos ni UoW.

`IStructuredRecordIssuer` emite un documento con valor legal para una respuesta (`IssueDocument`, [ADR 0028](../../../../docs/decisions/0028-emision-de-comprobantes-arca.md)): sólo en formularios copiados de su `StandardKey`, con los datos atados y una vez por run. Da la vista previa sin guardar (`PreviewAsync`, el «¿La emito?»), dónde está la emisión y la decisión de una persona sobre una en revisión (con su `ReviewPermission`). Al encolar puede devolver a quien completó (`CatalogItem`: clave del catálogo de su estándar, código, nombre y campos por clave), que el motor suma a ese catálogo si falta. `CopyRecipient` dice, pura, a qué correo va la copia (`SendCopy`) o null. Colección opcional sin adaptador apagado: sin emisores no se ofrece. No guarda en formularios: el motor confirma el run.

`IStructuredCatalogFeed` aporta listas que formularios guarda como catálogos de sólo lectura (`External`): cada catálogo con su clave estable, nombre, tipo de valor y carpeta del sistema, y la lectura de sus opciones o el código de por qué no se pudo. Colección opcional sin adaptador apagado: sin orígenes no hay catálogos `External`. Leer no escribe ni abre UoW; las claves repetidas entre orígenes son error de composición.

`IStructuredPartyLookup` completa una opción de un catálogo desde su CUIT («Completar con ARCA»): dice qué catálogo completa (por la `Key` que le dio un estándar) y qué campo tiene la CUIT, y responde el nombre y los valores por clave de campo (un campo de catálogo, por el código de la opción) o el código de por qué no. Colección opcional sin adaptador apagado; sólo lee, fuera de toda UoW.

`IStructuredDocumentRowsChannel` (VC1-A) registra las filas de una planilla en la bandeja, idempotente por canal y fuente: una entrada por fila o una sola (ninguna encaja, que `RecognizeRowsAsync` vuelve filas con el formulario elegido; repetida, sin cupo); cada carga, con `PrepareSendAsync`. Apagado, `Unavailable`.

`IStructuredDocumentChannel.FindLoadingAsync` dice si algún formulario publicado en un canal lee documentos y si la persona nombrada puede cargar en uno, con la regla con que se ofrecen las capacidades de documentos; apagado, ninguno lee.

`ISupportRequestChannel` deja a un canal consultar si los pedidos al soporte están instalados y prendidos, si una cuenta puede pedir, qué capacidad propone un pedido y sus topes, y crear un pedido por propuesta con la persona explícita y descriptores de capturas privadas, sin que el canal ni el dueño se nombren. El núcleo aporta la versión apagada (`NotInstalled`) y el dueño la reemplaza.
