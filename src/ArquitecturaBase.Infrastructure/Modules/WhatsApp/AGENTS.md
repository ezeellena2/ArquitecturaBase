# WhatsApp: Meta, workers y persistencia del canal

Adaptadores del módulo opcional. Leé [WhatsApp](../../../../docs/features/whatsapp.md) antes de tocarlo; el núcleo no nombra este módulo.

- `Persistence/`: modelo, lectores, repositorios y `WhatsAppLockKeys` ([guía](Persistence/AGENTS.md)).
- Graph: mensajes (`WhatsAppCloudClient`), plantillas aprobadas del chat (`WhatsAppChatTemplatesClient`), Flows (`WhatsAppFlowClient`), medios (`WhatsAppMediaClient`, `WhatsAppMediaUploadClient`), consumo (`WhatsAppPricingAnalyticsClient`), diagnóstico (`WhatsAppConnectionClient`), cuenta (`WhatsAppFlowEnvironment`) y «escribiendo…» (`WhatsAppTypingClient`, que muestra `WhatsAppTypingIndicator` desde la vuelta entrante y renueva una vez en memoria, sin reintentos; AB-437).
- Webhook: firma, lectura del lote y reintento único. Cola de acceso cifrada: `WhatsAppSendQueue`, codec y `WhatsAppMessageSource`. Protectores de Flows, sesiones y respuestas.
- Jobs, `Messaging/` y `LiveNotices/`: `WhatsAppMessageRetentionJob` (`WhatsAppMessageRetentionService`, Hangfire); RabbitMQ (acceso, chat y Flows); `WhatsAppChatLiveNoticeInterceptor` (avisos del chat, ADR 0043); `WhatsAppDispatchCoordinator` (lease en Redis).
- [Caché](Caching/AGENTS.md) de ajustes, agente, consumo y conexión.
- Registro, opciones, salud y versiones `Disabled*` para el transporte apagado.

## Al modificar

- Cada worker separa reserva, efecto y confirmación en scopes nuevos, sin transacción durante el HTTP. El inicio del efecto se confirma en su propio límite justo antes de Meta; en Flows y retiro la llamada se acota a lo que queda de la lease de 2 min que fija Application. Todos confirman con un token propio de 10 s y, al apagarse, devuelven a la cola lo que no llegó a Meta (H8); sin turno, lo que espera vuelve a pedirlo (H3). Si se corta después de marcar, queda incierto: nunca se repite a ciegas un POST, Create, Publish ni retiro.
- Acceso y salida comparten la lease por destino. Para duración, renovación y respaldo en modo Solo, leé [caché](../../../../docs/guides/agregar-cache.md#configuración-y-fallas). Los cambios de hash siguen el [despliegue de Redis](../../../../docs/guides/despliegue.md#redis).
- El procesador entrante corta todo si el contacto quedó salteado por SKIP LOCKED. Si no, baja y prepara la planilla pendiente (el emparejado la necesita guardada), retira la interpretación superada, normaliza el audio y puede interpretar la transcripción nueva en la misma vuelta. La interpretación consulta su operación por UUID antes de Submit: sólo NotFound habilita Submit, y en RecoverOnly termina en StateConflict; el audio conserva su recorrido. Antes de interpretar atiende, cada uno en su scope, los toques de avisos (al dueño, de a uno y en orden, H21) y los de IA3-A y soporte (AB-350).
- Antes de cada Create, Upload, Publish o retiro se verifica con `phone_numbers` paginado que el número pertenezca al WABA; un mismatch no llama a Meta. Un bloqueo de salud no se elude con opciones.
- HTTP sin loggers ni reintentos de métodos no seguros, con cuerpos acotados y sin redirecciones automáticas en los clientes de mensajes, Flows y medios. El bearer sólo va a Graph y a medios en `lookaside.fbsbx.com` o `mmg.whatsapp.net` por HTTPS 443; los assets de Flows se bajan sin bearer. No se guardan URLs de medios: un documento se sube desde la copia privada verificada y se manda por su ID.
- Los diagnósticos de Flows mapean punteros reconocidos, con puntos o con corchetes, nunca el mensaje de Meta ni IDs deducidos de texto.
- El parser conserva un Audio nuevo aunque su descriptor no sirva (sólo Ogg/Opus) y no reclasifica Media anterior. Un documento que es planilla por su nombre o su tipo entra como `Spreadsheet`, con su `caption` y su descriptor; los demás, y una foto JPEG o PNG, como `ReceivedDocument`, que el procesador baja y lee antes de interpretar; video, sticker y otras fotos siguen como Media. El cliente de medios recibe el tope de cada llamador.
- Cada protector tiene propósito propio ligado a sus identidades; no se reutilizan ni se renombran. Los IDs de botones ya enviados no cambian.
- Logs sin cuerpos, códigos, tokens, valores ni números completos. Los tests usan Meta simulado y avanzan los workers apagados a mano; probá reintentos, carreras y privacidad con el nivel de logs de los tests.
- Entrada y salida van en 64 colas secuenciales (`WhatsAppInbound*`, `WhatsAppOutgoing*`), acceso en `whatsapp-access` (MW3) y publicación/retiro de Flows en `whatsapp-flows` y `whatsapp-flow-deprecations` (`WhatsAppFlow*`, `WhatsAppFlowDeprecation*`, MW4) ([avisos](../../../../docs/features/whatsapp.md#espera-del-asistente-y-avisos-locales--2026-10-21)).
- `WhatsAppFlowNavigation` arma el `navigate` del mensaje y de la vista oficial con la oferta sellada: del Shown, sólo título y descripción, y una vacía se omite sin recuperar Detail; las ofertas anteriores conservan Text/Detail y el compilador no cambia ([catálogos](../../../../docs/features/whatsapp.md#catálogos-de-formularios--k7)).

## Referencias

- [Reglas](../../../../docs/features/whatsapp.md#reglas), [publicación](../../../../docs/features/whatsapp.md#publicación-durable-de-flows--2b-2026-10-10) y [retiro](../../../../docs/features/whatsapp.md#deprecación-durable-de-flows--2026-10-21) de Flows, [avisos](../../../../docs/features/whatsapp.md#avisos-de-reglas-de-formularios--etapa-4-g6) y [ofrecimientos](../../../../docs/features/whatsapp.md#ofrecimientos-automáticos--etapa-5).
- [Configuración local](../../../../docs/guides/whatsapp-en-local.md) y [quitar el módulo](../../../../docs/guides/quitar-whatsapp.md).
- [Tests del módulo](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/AGENTS.md).
