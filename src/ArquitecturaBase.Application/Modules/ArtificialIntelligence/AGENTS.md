# Inteligencia artificial: módulo opcional

Conexión e información del negocio: lectura, cambio (un OnSuccess con lock, deduplicación y comprobante), catálogo de modelos (no guarda) y prueba voluntaria (coordinador de pasos, ADR 0046). La clave se cifra por `AiCredentialScope`: nunca va a otro proveedor ni destino. Logs sin payload. Puertos propios; el núcleo no lo nombra.

Las reglas de casos de uso y del aviso neutral postcommit están en [Services](Services/AGENTS.md).

Información del negocio valida details tipados antes del límite; omitirlos conserva los existentes.
No parsear los textos anteriores ni convertir automáticamente datos no confirmados. La huella
incluye los detalles normalizados si los hay y es compatible con pedidos anteriores. Ubicación, horario y FAQ se guardan junto a los textos, revisión y comprobante.
BusinessPlacesService valida y consulta su puerto sin transacción ni conexión LLM; usa la
cultura de la petición. Sugerencias sólo para selección, sin guardar ni cachear su texto.

Su fuente funcional es [inteligencia artificial](../../../../docs/features/inteligencia-artificial.md); operación y seguridad, [configurar IA](../../../../docs/guides/configurar-ia.md); independencia, [quitar IA](../../../../docs/guides/quitar-ia.md). No importar otros módulos. Actualizar mapa y fuentes con un cambio de responsabilidad.

El Inicio consume IAiAssistantService. Execution y sus piezas (TechnicalOutput, StepShape, BusinessRead, Closing, ToolStep, StepScope, Observation, Preload) no guardan ni llaman escritores: el coordinador técnico abre scopes nuevos
entre unidades; IAssistantCapabilityExecutor también aísla cada fuente. ReadPolicy autoriza antes de
descifrar, SubmissionPolicy ordena OperationRules, TurnSource y TurnSeal bajo locks, ContextPolicy ordena TurnCheck, TechnicalRequest,
HistoryRead y ToolList y DispatchGuard revalida cuenta, permisos y conexión antes de HTTP
y publicación. Máximo ocho dependencias por constructor.

El catálogo local se reserva en RequiredPermissions antes del paso externo: bloquea historia ante
revocación aunque un worker muera entre leer una fuente y
registrar su resultado. Nunca publicar texto libre: assistant_answer exige schema cerrado e
IDs de evidencia de ese turno. Las filas críticas se proyectan desde evidencia, no del texto LLM.
Para una familia de herramientas externas, el sello del turno reserva el permiso de cada oferta.
La conversación incorpora ese permiso al registrar la observación protegida de una llamada efectiva.
Historia anterior a un hueco vencido no se envía ni se resume.
El prompt v1 y la descripción terminal viven en Assistant.resx/en, con la cultura
capturada del turno. Retención cancela y oculta conversaciones de cuentas
eliminadas aun sin contenido, purga contenido y herramientas, y elimina físicamente toda conversación sin turnos activos, contenido ni recibos vigentes, sin retirada (I3);
Inicio con Removed no espera recibos. Los comprobantes son independientes;
un lote distribuye su límite total entre contenido, conversaciones y comprobantes.
Registrar también resultados sin evidencia (p. ej. notConnected): estado, CallId,
observación UTC y resultado cifrado, sin inventar IDs. Una lectura
recuperablemente fallida queda unavailable y permite otras lecturas sin acreditar propuestas ni
ausencia; validación, autorización y cancelación permanecen terminales.

Títulos de historial: ReadPolicy autoriza con permisos actuales; ResponsePolicy comprueba vigencia antes de descifrar la primera pregunta. ConversationTitlePolicy es puro y limita grafemas. Bloqueo/purga/vencimiento usan genérico; lo no descifrable también: `unavailable`, un log por pedido (cuántas, primer id), Context y la herencia lo omiten; otra falla de Map no (I8). Listado y detalle comparten la política; sin títulos en tablas, caché compartido ni logs.

El motor único consume IAssistantCapabilitySource y un catálogo de pares ID/versión exactos. Inicio conserva sus cinco consultas y suma sólo las capacidades que su dueño marca `OfferedInHome`, sin nombrarlas; cierra con assistant_answer@2, que puede nombrar una propuesta observada del turno, e instrucciones home-system@2, genéricas. Los turnos con home-system@1 y assistant_answer@1 se siguen leyendo. Cada turno acepta ChannelId neutral, Actor/Subject explícitos, cultura/zona, perfil e instrucciones versionados y requisitos por identidad. No prestar permisos entre identidades ni exigir AssistantUse a otro canal. TurnCheck y DispatchGuard revalidan el sello antes de descifrar, reservar cada paso y publicar. La reserva conserva sólo permisos de capacidades ofrecidas.

I4: un valor nuevo del sello (propósito, archivo, modo, instrucciones, capacidad o terminal) o del proveedor se escribe un despliegue después del que ya lo lee. Uno mayor que el más alto de su Id es UnknownVersion (reintentable), no NotFound; uno retirado o dañado, ContentUnavailable. Terminado, Get da su estado en claro; Cancel no lee el sello. Get, Cancel y el replay toman la versión sellada de una capacidad o terminal que el catálogo conoce (`AsSealed`); el replay, también las registradas de lo que el sello no admitió. Un proveedor desconocido (`AiProviders.Unsupported`) pausa la conexión.

Proposal sólo selecciona una propuesta observada del mismo turno. Observation y Response toman el rol y el codec de la versión exacta del dueño; las lecturas autorizantes se confirmaron en un paso anterior (no en el mismo batch). El resultado protegido referencia ordinales de tools existentes; no duplica snapshots. El HTTP de Inicio muestra la propuesta del turno (Id, capacidad, versión y contenido del dueño), nunca sus lecturas, y la historia lleva el contenido de la última propuesta para ajustarla. Una respuesta `rejected` de una capacidad de propuesta vuelve al modelo con sus motivos y sin Id: nunca se elige. Con el dueño quitado, la explicación de Inicio se lee sin la tarjeta. Answer y Proposal usan el mismo coordinador y cierre con fence; el decoder identifica el terminal persistido. Las fuentes no tienen escritores, transporte ni ServiceProvider.

AiAssistantOperations (Channels) adapta el puerto real de los canales. AiAssistantCapabilityCatalogPolicy decide el catálogo autorizado y mantiene el sufijo Policy. El adaptador ofrece disponibilidad local sin permisoHome ni LLM (clave ilegible: `notConfigured`, I7), Submit y Cancel con una UoW cada uno y Get sin escrituras. Cancel conserva el alcance capturado aun sin permisos. La unicidad activa es por conversación y, para interpretación fuera de Inicio, por persona, canal y ChannelConversationId opaco (null conserva el grupo sin ámbito); NormalizeAudio no reserva ese par ni bloquea una interpretación; ActiveTurn/CapacityLimited son transitorios para los consumidores. Home y operaciones comparten AcceptCore, locks, cuotas, recibos, cifrado y worker: no duplicar motores ni aceptación. Huella neutral incluye contexto/origen/expiry y conserva algoritmo Home. Get autoriza el contexto durable sin exigir conexión/perfil actuales; no devuelve contenido vencido. El sello conserva OccurredAtUtc del dueño (fechas relativas y procedencia).

Complete conserva primero el uso conocido y verifica fence/vencimiento/autorización antes de guardar tools o respuesta; uno tardío conserva el consumo y falla, sin reponer contenido vencido.

NormalizeAudio es un propósito técnico del mismo turno, aceptación, cuotas, claim/fence y cierre: no usa capacidades, historia ni terminales del modelo textual. Sella perfil STT exacto e instrucciones audio-none-v1; su modelo se resuelve desde ese perfil sin cambiar AiConnection.Model. Revalida actor/Subject, proveedor/revisión, perfil, vigencia y clave actual antes de reservar efecto y publicar. El descriptor y la salida se cifran con los propósitos existentes; el resultado completo se valida sin truncar ni traducir. AudioSeconds conserva duración informada aun al fallar un cierre tardío, sin inventar tokens; el consumo queda en el módulo.

ReadDocument (`document-read-v1@1`) es el otro propósito técnico: se acepta, ejecuta y cierra como NormalizeAudio, sin capacidades, terminales, historia ni reserva de la interpretación. Su perfil lo resuelve `AiAssistantTechnicalProfilePolicy`, en quien el guard delega también el del audio; `AiAssistantDocumentPolicy` normaliza el idioma y valida la lectura entera bajo los techos de `AiAssistantLimits`, y Get la devuelve mientras viva. Sus cupos van aparte: por persona en todos los canales y por instalación, fuera del global.

El cupo del actor se separa por canal y propósito capturados; instalación y capacidad siguen globales. Claim sólo necesita capacidad, no infiere un propósito y toma el primer pendiente que entiende (I4).

El perfil de texto es `connection@1` (ADR 0046): sella la conexión y se revalida; un perfil listado viejo sólo termina sus turnos. Al capturar, el catálogo valida hasta dieciséis herramientas con las terminales, después de filtrar permisos y antes de aceptar trabajo.

AiAssistantProposalLookup (Channels) adapta IAssistantProposalLookup: busca el turno completo por el RequestId del actor, de Inicio o de su conversación propia en un canal (modo Asistente con Actor igual a Subject; otra conversación de canal conserva su regla de «la última»), revalida sello, acceso y reserva de permisos antes de descifrar y compara el Id de la propuesta observada. IsCurrent recorre los turnos posteriores de la conversación por página, del más nuevo al más viejo: la reemplaza una propuesta posterior de la misma capacidad o, si la propuesta es de su grupo, de cualquiera del grupo (un catálogo pedido después de un formulario no lo reemplaza). La procedencia usa SubmittedAtUtc del turno en Inicio y el instante sellado en un canal (sin él, ContentUnavailable). Devuelve el descriptor del archivo del turno, propio o heredado (clave, nombre, media type, tamaño y SHA-256): sólo ese turno, y sólo si tiene uno, pide lo sellado (ilegible: ContentUnavailable); los posteriores nunca.

Audio de Inicio (IA4): AiAssistantAudioService detecta WebM o MP4 por los bytes, guarda la copia (AiAssistantHomeAudioPolicy: clave del pedido) y la normaliza por IAssistantOperations en `home-audio`, sin UoW propia y consultando antes: un reintento no repite nada. TurnSource toma la transcripción completa del mismo dueño (`transcript`), que TurnCheck e History combinan con la pregunta mediante `Spoken`.

Continuar una operación: TurnSource busca el recibo de PreviousRequestId, bloquea su conversación y suma el turno al final si terminó, sigue vigente, comparte personas y conversación del canal (`SameConversation`) y la cuenta conserva la reserva, aunque después haya otros turnos, mientras ninguno esté activo (ActiveTurn); si no, NotFound, Expired o ContentBlocked, sin descifrar. Qué propuesta vale lo decide el canal. HistoryRead arma historia para cualquier canal (sin continuación, una conversación de canal tiene un solo turno) y HistoryPolicy manda sola la última propuesta de un turno sin explicación.

Archivos (planilla de la Etapa 2 o documento leído): OperationRules valida el descriptor con uno solo (sólo en una interpretación; en un canal, sin texto sólo en una continuación con archivo) y TurnSeal lo sella con lo preparado (`attachment`), con SHA-256 y tamaño en claro; la huella suma `attachment:v1`, o `home-attachment:v1` sin el vencimiento. Sin archivo propio, un turno que continúa una conversación hereda, después del turno activo y la cuota, el del último turno con uno con contenido y lo vuelve a cifrar: una copia de Inicio toma su vencimiento y otra lo acota. El perfil sella su tipo (sin tipo y con archivo, planilla) y el catálogo saca lo que no admite antes de contar las dieciséis. ContextPolicy pide lo sellado del turno actual (al final del mensaje) y HistoryRead, con `WithOwnAttachmentsAsync`, lo de los que trajeron el suyo; Observation los pasa a cada capacidad.

Archivos en Inicio: AiAssistantFileTurnService (planilla o Word) exige el permiso, valida el turno salvo la pregunta y consulta el reintento (AiAssistantHomeAttachmentPolicy compara SHA-256 y tamaño en claro antes de descifrar; sin copia, 404; ilegible, ContentUnavailable); después, sin almacenamiento, `AttachmentUnavailable`; sin el permiso del tipo, 403, y luego, como en documentos y audio, la revisión de cupo y capacidad de SubmissionPolicy, que si rechaza repite la consulta (I14). Una foto o un PDF se lee antes, como el audio: AiAssistantDocumentService guarda `ai/assistant/documents/{requestId:N}` (AiAssistantHomeDocumentPolicy) y lo lee en `home-document`; el turno lo nombra (`documentRequestId`), TurnSource toma la lectura completa del mismo dueño y el perfil sella cuál (`DocumentRequestId`). Toda copia va con WriteOnce y relectura por bloques (AiAssistantStoredCopyPolicy, I9) antes de la UoW, y sólo el turno que la trajo responde `attachment` (`IsOwn`); sin texto, el título es el archivo y la historia lo nombra. Las fuentes de retención (Channels) conservan cada copia mientras la lectura sirva o un turno que la use conserve contenido; el audio, mientras lo tengan su normalización y un turno que la nombra. Borrar la conversación purga en su UoW sus lecturas y transcripciones; sin turno, viven 24 h (I2). AiAssistantBootstrapPolicy (ReadPolicy delega por el tope) publica `attachments`, `documents` y `documentReading`.

Precargas (Casos del asistente): con el filtro de las herramientas y fuera de las dieciséis; Preload las corre al preparar y las guarda con el primer paso. `assistant_proposal@2` elige hasta tres; `DraftsText` se ofrece con cualquier modelo (ADR 0046).

Casos del asistente: AiBusinessKnowledgeSource (Channels) reemplaza `IBusinessKnowledgeSource` y arma con `AiBusinessKnowledgePolicy` sólo los hechos confirmados de Información del negocio, por zona y con id estable, en la cultura pedida; sin LLM, transacción ni caché. `business.information` de Inicio usa la misma política, con nombre, descripción, servicios y políticas primero.
