# Channels: adaptadores de WhatsApp para el núcleo

Implementa puertos neutrales de `Application/Interfaces/Channels` con lo que sabe el módulo. Cada adaptador traduce y delega en servicios o lectores de WhatsApp; la regla vive en `Services` y el núcleo solo ve el puerto. Se registran en `WhatsAppApplicationRegistration`.

| Adaptador | Puerto | Aporta |
|---|---|---|
| `WhatsAppPhoneChannel` | `IPhoneChannel` (`Replace`, scoped) | países de Configuración › WhatsApp y número del bot con WhatsApp prendido; el país de un número nuevo se valida contra PostgreSQL |
| `WhatsAppClientCapabilitySource` | `IClientCapabilitySource` | `whatsapp` en `installedFeatures`, con el transporte prendido o apagado: el menú muestra Configuración › WhatsApp (RC3-A) |
| `WhatsAppPhoneLinkParticipant` | `IPhoneLinkParticipant` | locks, vínculo y desvínculo del contacto por `WhatsAppContactLinker` |
| `WhatsAppInvitationChannel` | `IInvitationChannel` | chequea disponibilidad, número, consentimiento y nombre, en ese orden; encola la plantilla o marca la invitación no enviada |
| `WhatsAppInvitationDeliveryStatusSource` | `IInvitationDeliveryStatusSource` | último estado de Meta del saliente; Pending sin id |
| `WhatsAppPermissionCatalogSource` | `IPermissionCatalogSource` | códigos y textos del módulo |
| `WhatsAppLiveNoticeTypeSource` | `ILiveNoticeTypeSource` | `whatsapp.chat`, `whatsapp.thread` y `whatsapp.read-state`, con permiso `whatsapp.read` (ADR 0043) |
| `WhatsAppStructuredFormChannel` | `IStructuredFormChannel` (`phone`) | chequeo local; Accept, Status y Preview por los servicios de Flows |
| `WhatsAppStructuredRecordActionChannel` | `IStructuredRecordActionChannel` (`phone`) | avisos de reglas por `IWhatsAppFormActionService`, con botones si traen opciones |
| `WhatsAppStructuredRecordOriginSource` | `IStructuredRecordOriginSource` | canal, remitente e instante de respuestas, por lote; también el recibo de una carga conversacional confirmada (AB-338) |
| `WhatsAppFormRetirementSignal` | `IStructuredFormRetirementSignal` (`Replace`, scoped) | publica `WhatsAppFlowDeprecationsPending` cuando cambia una versión del dueño (MW4) |
| `WhatsAppAssistantCapabilitySource` | `IAssistantCapabilitySource` | `whatsapp.offered-forms`, `whatsapp.no-reply` y `whatsapp.decline-form` |
| `WhatsAppAssistantAgentCapabilitySource` | `IAssistantCapabilitySource` | lecturas `whatsapp.agent`, `whatsapp.agent-knowledge` y `whatsapp.agent-history`; propuestas `whatsapp.reply` (se ofrece la 2, con `cannotHelp`; la 1, para turnos sellados) y `whatsapp.draft-reply` (Casos del asistente) |
| `WhatsAppConversationalLoadCapabilitySource` | `IAssistantCapabilitySource` | carga conversacional (AB-338, E4): lectura `whatsapp.form-load` (la de E3, 16 KiB) y propuesta `whatsapp.form-load.propose`, sólo para el turno con una carga en curso |
| `WhatsAppAudioRetentionSource` | `IPrivateFileRetentionSource` | claves de audio todavía referenciadas |
| `WhatsAppSpreadsheetRetentionSource` | `IPrivateFileRetentionSource` | copias de planillas pendientes o guardadas mientras su mensaje tenga contenido |
| `WhatsAppReceivedDocumentRetentionSource` | `IPrivateFileRetentionSource` | copias de documentos recibidos (`.pdf`, `.jpg`, `.png` o `.docx`) pendientes o guardadas mientras su mensaje tenga contenido |

La evidencia local de retiro (`IStructuredFormChannelStateSource`) la implementa un lector de Infrastructure.

## Al modificar

- Un adaptador no abre UoW ni guarda: encola o lee en el límite de quien llama, o delega en un servicio con el suyo. La implementación no se mueve al núcleo.
- Sin tipos ni errores de BusinessForms o IA. El canal de formularios solo traduce `UnsupportedConfiguration` y `PayloadMismatch` de su propio Accept a `Failed`, sin reconciliar; no clasifiques errores ajenos por su código.
- `CheckAsync` es puro: sin transporte, cuenta ni publicación. Funciona apagado y no acredita la cuenta ni habilita aceptar.
- El origen entrega `ConversationId` solo si el actor tiene `whatsapp.read` antes y después de leer; enriquece respuestas ya autorizadas y no envía nada.
- Capacidades: JSON estricto; hasta 100 `definitionIds` sin repetir para leer rechazos duraderos, aparte de hasta 20 ofertas recientes que caben en 16 KiB con nombres completos de hasta 120 caracteres. Los rechazos no conceden elegibilidad ni prueban ausencia. Un rechazo solo cita una oferta leída en el mismo turno: la de `whatsapp.offered-forms` o, con agente, la que trae `whatsapp.agent-history`.
- El esquema de entrada sigue el subconjunto estricto de OpenAI (sin `uniqueItems`) y el adaptador rechaza duplicados; la salida sí puede declararlo. Sin sanitizadores genéricos ni validación relajada.
- La retención de audio también protege la copia recuperable escrita antes del commit (clave determinista por mensaje).
- Las capacidades del agente sólo leen o proponen: lo que sale se toma de lo guardado o lo revisa el servidor. El historial es de una sola conversación y entra en una lectura (lo más nuevo primero); un redactado que no pasa vuelve `rejected` con sus problemas en `Problems`, y «Usó» nombra sólo hechos que existen, los leídos en el turno. `whatsapp.draft-reply` se marca `DraftsText`, así el motor la ofrece sólo con un perfil calificado para redactar. Sin un caso que encaje, el redactado exige que Límites lo permita (CO4-B). `whatsapp.reply` y `whatsapp.draft-reply` exigen `whatsapp.agent@1` entre las lecturas del turno; sin ella (su precarga quedó no disponible) devuelven `Unavailable` y la conversación deriva (I5).

## Referencias

- [Puertos del núcleo](../../../Interfaces/Channels/AGENTS.md) y [versiones apagadas](../../../Channels/AGENTS.md).
- [Pruebas de adaptadores](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/Channels) y [del canal de formularios](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/WhatsAppStructuredFormChannelTests.cs).
- [Catálogo de permisos extensible](../../../../../docs/decisions/0010-catalogo-de-permisos-extensible.md) y [puertos de módulos](../../../../../docs/architecture/backend.md#módulos-opcionales).

WhatsAppAssistantOperationCompletionSignal (scoped, `TryAddEnumerable`) recibe el aviso neutral de cierre del motor. Sólo whatsapp-assistant y whatsapp-manual despiertan la entrada de su contacto: en la UoW del cierre publica `WhatsAppInboundPending` con el outbox y el aviso en vivo `whatsapp.thread` con `ILiveNoticeOutbox` (el cierre cambia el hilo, no la fila de la bandeja); el contacto es la conversación del canal o sale del pedido (`FindOperationContactAsync`). Otros identificadores no tienen efecto. No lee contenido ni guarda.
