# Casos del asistente

**Estado:** decidido el 2026-10-21 (AS1-A y AS2–AS6), programado en back y front del 2026-11-11 al 2026-11-14, calificado y
probado en la prueba integral; condensado el 2026-11-26. Las reglas están en
[WhatsApp](../features/whatsapp.md#casos-del-asistente--2026-11-11), las lecturas precargadas en
[IA](../features/inteligencia-artificial.md#lecturas-precargadas-y-varias-propuestas--casos-del-asistente-2026-11-12), la
decisión en el [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md) y las pantallas en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/asistente-casos.md). Lo programado se recupera desde la
[procedencia](../history/README.md#cierre-del-2026-11-26). Las consultas externas y las herramientas compartidas se planifican en [AB-352](2026-12-17-ab-352-herramientas-del-asistente.md).

## Conversación natural e intervención humana

**Propuesta del 17/12/2026.** Pendiente de implementación. El objetivo es que el cliente reciba ayuda aunque no sepa qué pedir y que el operador pueda escribirle en cualquier momento permitido por el canal. La decisión de responder una vez es independiente de la decisión de tomar la conversación.

### Qué cambia al contrastar la auditoría

Revisión del 17/12/2026 sobre `b9ed96c06` y el front `e3db3b84`. Referencia local de Antigravity en `docs/reviews/2026-12-17-auditoria-ia-conversacional-whatsapp-antigravity.md`. Es una propuesta para probar en desarrollo. Los tiempos objetivo, las ampliaciones de acceso y los ajustes de cada cliente quedan sujetos a validación.

**Primera entrega.** Que un mensaje de texto listo avance al recibir el evento. No programar una espera para averiguar si llega otro mensaje. Separar este cambio de los del modelo y de la interfaz para atribuir el efecto de cada uno.

| Hallazgo | Qué sustenta el código y qué conviene hacer |
|---|---|
| Espera de entrada | `WhatsAppAssistantReplyPolicy.WaitsForBurstAsync` puede esperar cuatro segundos de silencio desde la última entrada con agente, hasta quince desde la primera. `WhatsAppInboundRoundService` usa dos segundos como piso entre vueltas pendientes. No hay una suma fija de seis segundos. Se heredaron de la etapa anterior y se ejecutan después de consumir el aviso de RabbitMQ. |
| Respuestas partidas | `WhatsAppDispatchPacing.RecipientWait` separa salidas consecutivas al mismo destinatario. Evaluar una única respuesta coherente cuando sea posible. Preservar el control de salida, los reintentos y la recuperación de envíos inciertos. |
| Costo por turno | Una propuesta y su selección pueden requerir dos llamadas. Leer conocimiento puede sumar otra. Los 11 y 13 segundos hasta la entrega en dos pruebas reales son observaciones puntuales. Los porcentajes de ahorro, la tasa de caché y los percentiles del informe son hipótesis. |
| Fallas y cuotas | `AiAssistantLimits` trae por defecto 5 pasos, 6 herramientas y cuotas diarias de 10 y 100. `ArtificialIntelligenceInfrastructureRegistration` enlaza opciones de configuración. `AiAssistantAdmissionPolicy` distingue cuota y capacidad. `LimitExceeded` también puede venir de límites de tamaño. Medir la causa antes de cambiar límites. |
| Contexto | `WhatsAppAssistantHistoryReader` ya lee el hilo y `WhatsAppAssistantAgentCapabilitySource` distingue al operador. Verificar recortes, contexto autorizado y mensajes en tránsito antes de crear otra memoria. |
| Identidad y permisos | `WhatsAppAssistantAccessPolicy.CaptureAsync` exige una cuenta vinculada y vigente. La atención pública se evaluará aparte, desactivada de origen, sin identidades prestadas, datos privados, MCP, SQL ni acciones autenticadas. Mantener las atribuciones vigentes hasta definir el permiso de devolución del chat. |

**Dos alternativas para mensajes seguidos.** Agrupar por silencio reduce algunas llamadas pero penaliza cada pregunta aislada. Empezar de inmediato reduce la espera y puede gastar una llamada si el cliente sigue escribiendo. Probar la segunda con una sola generación en curso por conversación y fusionar las entradas que se acumulen mientras se procesa. No añadir una consulta de clasificación para decidir si hay que esperar.

### Límites entre conversación y consultas externas

La habilitación de consultas por canal, las pruebas de aislamiento y el cruce de fuentes siguen el [plan único AB-352](2026-12-17-ab-352-herramientas-del-asistente.md). Las fases de conversación se pueden probar con las consultas externas apagadas. Antes de habilitarlas, comprobar sobre la misma revisión el modo del chat, la vigencia del titular y la entrega única, sin duplicar la cola ni los reintentos.

### Cómo se sentiría usarlo

> **Cliente** — Hola, ¿en qué me podés ayudar?
> **Asistente** — ¡Hola! Te puedo contar sobre nuestros servicios y ayudarte a completar un formulario. ¿Qué necesitás?
> **Cliente** — Quiero hacer eso que me dijeron ayer.
> **Asistente** — ¿Te referís al formulario o a una consulta sobre los servicios?
> **Operadora** — Hola, soy Ana. Lo vimos ayer, te ayudo con la inscripción.
> **Cliente** — Dale, Ana. ¿Qué dato necesitás?

Ana puede contestar una sola vez con **Enviar**. Si quiere continuar el intercambio, elige **Enviar y seguir yo**. Se avisa al equipo que Ana está atendiendo y la IA no se interpone en la respuesta del cliente. Puede liberar la conversación de inmediato o elegir **Tomar atención manual** para una gestión prolongada. Las opciones y datos del ejemplo dependen de cada instalación.

**Dos modos.** En Asistente se admite una intervención puntual y se propone probar una prioridad humana breve y visible, elegida por el operador. En Manual sólo se envía lo que decide el operador y se conservan las sugerencias. Ningún vencimiento pasa de Manual a Asistente. La devolución de un chat afecta a entradas nuevas.

```text
Asistente activo                         [Tomar atención manual]
El asistente está preparando una respuesta.
[Escribí una respuesta…                              ] [Enviar]
[Enviar y seguir yo]  Reserva las próximas respuestas para vos.
Durante la intervención: Atendiendo vos · [Reanudar asistente]
```

El cliente no ve los estados internos. El operador distingue autor, estado de entrega y motivo de cada decisión. Escribir un borrador o abrir el hilo no cambia el modo ni cancela la IA. Si la IA llegó primero, conservar el borrador, mostrar su respuesta y pedir que el operador confirme si aún quiere enviar un complemento. La toma manual sigue disponible como acción explícita.

### Cuándo responder, preguntar o derivar

| Situación | Comportamiento propuesto | Modo posterior |
|---|---|---|
| Saludo, agradecimiento o pregunta sobre lo que puede hacer | Saludar brevemente y ofrecer hasta tres acciones disponibles. Evitar una segunda bienvenida si ya hay una consulta concreta. | Asistente |
| Consulta clara sobre el negocio | Contestar en lenguaje natural con información confirmada. Varias frases distintas con la misma intención usan la misma capacidad. | Asistente |
| Mensaje ambiguo | Preguntar una sola cosa útil según el contexto reciente. Sin opciones inventadas. | Asistente |
| Sigue sin entender o faltan datos confirmados | Reconocer el límite, ofrecer ayuda humana y marcar el hilo para revisión. Si el cliente cambia de tema, atender la nueva consulta. | Asistente hasta que alguien tome el chat o el cliente acepte la derivación |
| Pedido explícito de una persona, aceptación vigente o regla obligatoria de seguridad | Confirmar una sola vez y avisar al equipo con motivo. Si ya está en Manual, no mandar otro aviso automático. | Manual |
| Falla del proveedor, límite o salida inválida | Mostrar incidencia al operador. Si es seguro, avisar una vez que la respuesta no se pudo completar y ofrecer ayuda. Conservar las protecciones de seguridad y los envíos inciertos. | Mantener el modo salvo regla de protección obligatoria |
| Operador envía texto mientras la IA prepara una respuesta | Evitar una segunda salida para ese turno. Si eligió seguir atendiendo, anunciar esa prioridad al equipo. | Sin cambio |
| Operador elige tomar o devolver la atención | Usar el cambio de modo explícito y registrar quién lo hizo. | El elegido |

**Límites de la propuesta.** Una aclaración por asunto pendiente, no una por cada reformulación. No repetir una oferta de ayuda ante «gracias», ni interpretar un «sí» aislado como aceptación sin una oferta vigente y vinculada. Cerrar esa oferta al cambiar de asunto, al intervenir el operador, al vencer la ventana o al cambiar de modo. Una alerta para revisión no equivale a atención manual. Un pedido de persona tiene prioridad sobre un saludo. Los casos explícitos y las restricciones configuradas se respetan. No inventar precios, horarios, compromisos ni capacidades. La charla social no autoriza consultas de datos privados ni escrituras.

**Qué configura el negocio.** Mantener perfil, tono, información confirmada, casos especiales, permisos y límites. Proponer al crear el agente una bienvenida y una aclaración útiles por defecto. Las instalaciones con agente guardado conservan sus reglas hasta que el responsable pruebe y guarde el nuevo comportamiento. Mostrar en «Probar» qué pasa con un mensaje que no entra en ningún caso y cómo sumarle un caso propio (desde el 2026-12-21 no hay «Cualquier otra cosa»: ese mensaje no se responde). Conservar la opción de derivar directamente si el negocio la eligió y la conducta vigente sin agente. No crear reglas particulares por cliente.

### Fases de implementación

Usar @executing-plans al ejecutar. Las rutas del módulo se indican desde `src/ArquitecturaBase.Application/Modules/WhatsApp/` salvo que se indique otra raíz. Los unitarios indicados como `Servicios` viven en `tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/Services/`. El front se indica desde `../ArquitecturaBaseFront/src/features/whatsapp/`. Antes de cada fase, leer los AGENTS del área, [WhatsApp](../features/whatsapp.md), [IA](../features/inteligencia-artificial.md) y [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md). Cada fase empieza con su prueba en rojo y se revisa por separado.

#### 0. Quitar la espera fija de una entrada lista

- [ ] En Servicios, usar `WhatsAppAssistantReplyTests.cs` y `WhatsAppInboundRoundServiceTests.cs`. Con reloj detenido al recibir un texto elegible, exigir que se prepare trabajo en la primera vuelta y no se programe otra sólo por silencio. Confirmar que falla con el comportamiento actual. Mantener pruebas específicas de bloqueo, descarga pendiente, cancelación y reintento.
- [ ] En `Services/WhatsAppAssistantDispatchService.cs`, `Services/WhatsAppAssistantAutomaticPolicy.cs`, `Services/WhatsAppAssistantReplyPolicy.cs` y `Services/WhatsAppInboundRoundService.cs`, eliminar la condición de silencio para texto listo y su reconsulta. El turno común reúne mensajes mediante el historial del agente. Las cargas usan `BurstTextAsync`. Probar ambos caminos, sin confundir la fecha de encolado de una salida con la entrega de una respuesta. Revisar los usos de `src/ArquitecturaBase.Domain/Modules/WhatsApp/WhatsAppAssistantAgentModels.cs` y de `FindWaitingSourceAsync` antes de retirar código. No poner las esperas globales en cero, porque una descarga pendiente o un bloqueo podrían provocar un ciclo de reintentos.
- [ ] Reutilizar el pedido vigente y el reemplazo de solicitudes obsoletas. Si llegan B y C mientras se interpreta A, registrar ambas, invalidar la respuesta vieja antes de aplicar efectos y procesar juntas las entradas aún sin atender al finalizar o cancelar A. Antes de invocar al proveedor, al aplicar la decisión y al reservar la salida, verificar vigencia bajo el control de concurrencia del contacto. No depender del éxito de una cancelación HTTP. Si A ya se envió, atender B y C como continuación sin repetir A.
- [ ] En `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/WhatsAppInboundProcessor.cs` y `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Messaging/WhatsAppInboundPendingHandler.cs`, asegurar el avance cuando preparar un turno reemplaza al anterior y devuelve trabajo nulo. Si B reemplaza a A antes de iniciar el modelo, preparar B en la misma vuelta o dejar un aviso durable para B al confirmar el reemplazo. No depender de una tercera entrada ni de un cierre que nunca llegará. Reprogramar sólo si hubo avance comprobable y queda una entrada identificada. Garantizar que ni el cierre tardío ni un reinicio pierdan la última entrada. Si la ráfaga es continua, limitar las generaciones por contacto, registrar el caso y avisar al operador al alcanzar el presupuesto. No abrir una cadena ilimitada de cancelaciones ni dejar un contacto esperando indefinidamente.
- [ ] En `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/WhatsAppAssistantAutomaticIntegrationTests.cs`, reproducir A sola, A+B+C antes del consumo, B y C durante la primera llamada, mensaje nuevo tras la reserva, dos contactos, aviso duplicado y reinicio. Usar barreras, sin dormir el test. Verificar que B avanza aunque A nunca haya llegado al motor y no llegue C, incluso si cae el proceso tras el reemplazo. Para tres textos ya disponibles exigir un solo turno con A, B y C en orden de secuencia, aunque compartan segundo. Probar también once fragmentos y un texto de más de 500 caracteres. Las entradas fuera del contexto acotado deben conservarse para procesamiento o revisión visible, sin marcarlas como atendidas por omisión. Si dos llegan durante A y antes de su cierre, admitir como máximo un turno adicional para el conjunto. Comprobar además `WhatsAppConversationalLoadTurnTests.cs` en Servicios con texto junto a foto, audio o documento. No interpretar archivos todavía incompletos ni ejecutar dos veces una acción.
- [ ] Comparar en dev el tiempo hasta iniciar la primera llamada, las llamadas descartadas, el costo por conversación resuelta y las respuestas fuera de contexto. Bloquear la promoción si hay duplicados, fuentes perdidas o consumo sin límite. Commit sugerido `perf(whatsapp): procesar el texto disponible al recibir el evento`.

#### 1. Probar la conversación sin enviar mensajes reales

- [ ] Dibujar en [el diseño existente](../../../ArquitecturaBaseFront/docs/design/asistente-casos.md) la vista previa del saludo, la aclaración, la oferta de ayuda y una derivación obligatoria. Validar con el operador el texto, la señal de revisión y qué verá el cliente.
- [ ] En Servicios, extender `WhatsAppAssistantAgentTestPolicyTests.cs`, `WhatsAppAssistantReplyTests.cs` y `WhatsAppAssistantHandoffTests.cs`. Probar la tabla anterior, la prioridad ante «hola, quiero hablar con alguien», un nuevo asunto, una regla explícita de derivación y un agente anterior sin cambios. Ejecutar el comando de unitarios por clase y verificar el fallo esperado.
- [ ] En `Channels/WhatsAppAssistantAgentCapabilitySource.cs`, `Services/WhatsAppAssistantReplyPolicy.cs` y `Services/WhatsAppAssistantAgentTestPolicy.cs`, compartir la selección del comportamiento de prueba y real. Reutilizar texto, botones y respuestas fundamentadas. Si hace falta ampliar el contrato de capacidades, versionarlo y conservar los turnos ya sellados. No ejecutar texto libre del modelo.
- [ ] En `pages/AssistantAgentPage.test.tsx` probar antes de implementar en `pages/AssistantAgentPage.tsx` la simulación de varios mensajes seguidos. Verificar que no cambia el agente vigente ni genera salidas a Meta. Ejecutar las pruebas de nuevo y revisar el cambio. Commit sugerido `feat(whatsapp): previsualizar bienvenida y aclaraciones`.

#### 2. Separar una duda, una falla técnica y una derivación

- [ ] En Servicios, extender `WhatsAppAssistantAutomaticTests.cs` y `WhatsAppAssistantHandoffTests.cs`. Reproducir la derivación prematura, un segundo mensaje ambiguo, la aceptación de una oferta vigente, una aceptación vencida, un rechazo, una respuesta duplicada de Meta y los errores `InvalidOutput` y `LimitExceeded`. Verificar que el primer mensaje ambiguo no cambia el modo ni crea un pedido de atención humana.
- [ ] En `Services/WhatsAppAssistantAutomaticPolicy.cs`, `Services/WhatsAppAssistantTerminalPolicy.cs` y `Services/WhatsAppAssistantHandoffPolicy.cs`, separar los motivos antes de cambiar el modo. Conservar la derivación actual para decisiones obligatorias. Distinguir el aviso de revisión de la toma de atención en el contrato del hilo, las traducciones es/en y la bandeja.
- [ ] Vincular la aclaración y la oferta a la conversación, el mensaje de origen, la revisión de modo y la salida efectivamente enviada. Reutilizar el historial y el registro durable de respuesta. Si falta esa información, añadir sólo el estado mínimo con migración y vencimiento comprobado al consumir el siguiente evento. No contar como ofrecida una salida rechazada ni dejar que un segundo host la repita.
- [ ] En `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/WhatsAppAssistantAutomaticIntegrationTests.cs` demostrar la secuencia tras reinicio, la separación entre contactos y la conservación de formularios, botones, soporte, adjuntos y límites diarios. Repetir unitarios e integración. Commit sugerido `feat(whatsapp): aclarar antes de ofrecer atención humana`.

#### 3. Permitir responder una vez sin apagar el asistente

**Contrato propuesto para el texto con Asistente.** Al empezar un borrador, conservar `ModeRevision`, la revisión del vínculo, `LastInboundSequence` vista y la última salida relevante vista, que puede ser nula. Validar bajo el bloqueo del contacto. Si sólo llega texto adicional del mismo cliente, avisar al operador sin imponer 409 por cada fragmento. El envío no marca como leídas o atendidas las entradas posteriores que el operador no vio. Si cambió el vínculo, el destino, el modo, la prioridad de otro operador o ya salió una respuesta, exigir recargar y confirmar el complemento. Comprobar siempre permisos vigentes y ventana de envío. Recuperar un recibo idéntico antes de rechazarlo por cambios posteriores, sin divulgarlo a otro actor.

**Experimento posterior a las fases 3 y 4.** Entregar primero Enviar y Tomar atención manual. Evaluar «Enviar y seguir yo» sólo si las pruebas muestran que el operador necesita sostener varias respuestas sin tomar el chat. Los requisitos de prioridad y vencimiento de las dos fases aplican únicamente a ese experimento. Probar en dev una vigencia de cinco minutos renovable con cada envío de la persona que tomó la intervención. Persistir titular, revisión y vencimiento según el reloj UTC inyectado. Al iniciar, liberar o renovar, publicar un aviso en la misma transacción. No mantener la prioridad por abrir el hilo ni enviar una señal por tecla. El primer texto de la reserva y las renovaciones deben respetar los mismos controles de entrega que un envío normal.

Durante la prioridad, las entradas quedan visibles y pendientes para el equipo. Conservar avisos, acuses y capturas de negocio. Si el navegador se cierra, la prioridad sigue siendo recuperable. Al vencer o liberar, las entradas nuevas vuelven a la IA. Si hay mensajes previos sin atender, conservar la señal de revisión para el equipo y ofrecer resolverlos explícitamente, sin respuesta automática retroactiva. El vencimiento se evalúa al recibir un evento o al consultar el hilo. Para avisar del pendiente sin actividad nueva usar como máximo un evento programado por reserva y comprobar su revisión al consumirlo. No sondear ni generar avisos duplicados.

La intervención cubre sólo las entradas vistas al confirmar. No pausar ni reanudar cargas por enviar un texto. Si parte de una respuesta múltiple ya está reservada, tratar el grupo como iniciado y mostrar el estado. No cancelar a ciegas el resto de una operación que requiera varias partes. Una salida obsoleta todavía no reservada e independiente debe pasar por la validación de vigencia. Si no se puede demostrar que es independiente, no intercalar otro envío.

**Permisos.** Hoy `Services/WhatsAppChatModeService.cs` exige `Send` para tomar y `ConfigureAssistant` para devolver. Separar «liberar mi prioridad temporal» de «activar un asistente para el chat». Probar que un operador con lectura y envío pueda liberar su propia prioridad sin editar el agente. Para devolver desde Manual, proponer un permiso operativo independiente, con compatibilidad para quienes ya pueden hacerlo. No concederlo a todos los remitentes por defecto. Si se incorpora, actualizar autorización, inventario, menú, pruebas 401/403 y auditoría. Mientras tanto conservar las reglas vigentes.

- [ ] En Servicios, agregar a `WhatsAppChatServiceTests.cs` y `WhatsAppChatModeServiceTests.cs` pruebas de texto con Asistente, modo sin cambios, permisos revocados, ventana cerrada, repetición del mismo pedido y pantalla desactualizada. Ejecutarlas y verificar que hoy el texto falla con `ManualRequired`.
- [ ] Revisar `Models/WhatsAppChatResponse.cs`, `Validation/SendWhatsAppTextRequestValidator.cs`, `src/ArquitecturaBase.Api/Modules/WhatsApp/Contracts/WhatsAppChatHttpRequests.cs` y `Controllers/WhatsAppChatsController.cs` en ese módulo de Api. Mantener el envío existente. En Asistente incluir la revisión y el mensaje al que se contesta, junto con el identificador de pedido. Un contrato anterior sin ese contexto conserva el comportamiento anterior. Actualizar OpenAPI, ejemplos y DTO del front.
- [ ] En `Services/WhatsAppChatService.cs`, revalidar bajo el bloqueo del contacto la última entrada relevante, la revisión, el permiso y el estado de salida. Guardar en una transacción el texto, la autoría, la intervención para ese turno y el aviso de salida. Usar la deduplicación actual por pedido y comprobar que la misma clave no se reutilice para otro destino, texto o turno. El cambio de modo sigue en `Services/WhatsAppChatModeService.cs`.
- [ ] Usar como referencia `src/ArquitecturaBase.Domain/Modules/WhatsApp/WhatsAppContact.cs` y `WhatsAppOutgoingMessage.cs` en esa carpeta. Conservar la secuencia atendida por la persona para descartar respuestas tardías del mismo grupo de entradas, incluso tras reiniciar. No incrementar la revisión de modo por enviar un texto. Si se requieren columnas, mapearlas en `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Configurations/` y seguir la [guía de migración](../guides/migracion.md).
- [ ] En `Services/WhatsAppAssistantDispatchService.cs`, `Services/WhatsAppAssistantAutomaticPolicy.cs` y `Services/WhatsAppOutgoingSendGuard.cs` comprobar la intervención al iniciar, al aplicar el resultado y antes de reservar el envío. Respetar los mismos permisos de `Services/WhatsAppManualSendGuard.cs`. La excepción sólo alcanza texto humano. Mantener las reglas de plantillas, archivos, botones, sugerencias y formularios. No cancelar capturas, comprobantes ni escrituras de negocio ya aceptadas.
- [ ] Agregar pruebas en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/WhatsAppChatInterventionTests.cs` con dos hosts y barreras. Cubrir la tabla, prioridad de otro operador, caducidad, aviso viejo tras renovación, liberación, reinicio, revocación y desconexión con mensajes pendientes. Usar `FakeTimeProvider`. Verificar aceptación y llegada al doble de Meta. Repetir unitarios e integración y revisar el diff. Commit sugerido `feat(whatsapp): coordinar la respuesta humana con el turno automático`.

| Qué ocurre al intentar enviar | Resultado exigido |
|---|---|
| La IA sigue pensando o su salida aún se puede cancelar | Gana el primer envío humano confirmado en la transacción. El resultado tardío queda descartado y auditable. |
| La IA ya reservó el envío, lo envió o hay incertidumbre sobre Meta | No prometer cancelación. Bloquear el envío en competencia, actualizar el hilo y conservar el borrador. Permitir un complemento explícito cuando se conozca el resultado. |
| Apareció otra salida de IA u otro operador | Un envío basado en la versión anterior recibe 409. Se conserva el texto. Revisar el complemento y confirmarlo con un identificador nuevo permite enviarlo una sola vez. |
| Entró otro fragmento de texto y nada más cambió | Avisar sin bloquear el texto humano por ese solo motivo. Preservar la nueva entrada y reconsiderar sólo lo pendiente con el mensaje del operador en contexto. |
| El operador falla al enviar o se pierde el acuse | Mostrar el estado y recuperar por el mismo identificador. No liberar una segunda respuesta automática ni repetir un envío incierto. |
| Llega un mensaje después de la intervención | Con envío puntual, la IA puede responder. Con prioridad humana, recibe el aviso la persona que atiende. En ambos casos conservar el mensaje humano en el contexto. |
| Se toma Manual mientras hay trabajo en curso | Invalidar los resultados automáticos anteriores mediante la revisión existente. Nunca publicar una respuesta tardía al devolver Asistente. |

#### 4. Mostrarlo de forma clara en el chat

- [ ] Dibujar la composición anterior en escritorio y móvil según la [guía visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md). Incluir el caso en que el cliente escribe mientras el operador redacta y los estados de envío incierto.
- [ ] Escribir primero los casos que fallan en `lib/replyAvailability.test.ts`, `hooks/useChatThreadActions.test.tsx` y `pages/WhatsAppChatPage.test.tsx`. Conservar permisos, ventana, borrador y foco de teclado en ambos modos. Una sesión antigua no puede enviar sobre otro turno.
- [ ] Separar la disponibilidad del texto humano de las demás acciones en `lib/replyAvailability.ts`. Revisar `api/chat.ts`, `components/ChatComposer.tsx`, `components/ChatThread.tsx` y `hooks/useChatThreadActions.ts`. El botón Enviar no invoca el cambio de modo. Mostrar «El asistente ya respondió. Revisá tu mensaje antes de enviarlo» cuando corresponda. Refrescar por los avisos existentes sin consultar periódicamente. Incluir el titular de la prioridad, cómo liberarla y los mensajes que requieren atención tras el vencimiento. Validar con teclado y pantalla angosta que Enviar por defecto no cambia de modo ni inicia una reserva sin intención.
- [ ] Ejecutar pruebas y escenas afectadas en ambos idiomas. Registrar por separado los cambios del front. Commit sugerido `feat(whatsapp): escribir con el asistente activo`.

#### 5. Reducir llamadas sin perder controles

- [ ] En `tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantExecutionServiceTests.cs` y `tests/ArquitecturaBase.Api.IntegrationTests/Modules/ArtificialIntelligence/AiAssistantProviderContractTests.cs` fijar el comportamiento actual y crear un caso rojo para una respuesta simple validada en una llamada. Medir aparte saludos, información de empresa, acciones múltiples y consultas que requieren lecturas. No forzar una única llamada para todo.
- [ ] Probar una decisión estructurada de un paso sólo para el canal automático `whatsapp-assistant`, con capacidades declaradas por el canal y sin referencias del motor a WhatsApp. Reutilizar las validaciones del dueño antes de aceptar una respuesta. Comparar precarga acotada de datos confirmados contra lectura bajo demanda. Versionar el contrato, respetar los turnos actuales y conservar el camino existente para Inicio, `whatsapp-manual`, acciones sensibles, cargas y formularios. Ninguna escritura ni llamada a Meta desde el modelo.
- [ ] En `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/` calificar OpenAI, Anthropic, Gemini y Chat Completions con respuestas simuladas. Incluir rechazo, texto libre, argumentos inválidos, agotamiento y respuesta incompleta. No enviar texto crudo como alternativa ni repetir llamadas facturables de resultado incierto. Mantener el contrato vigente si el proveedor no admite el nuevo. No habilitar herramientas paralelas globalmente.
- [ ] En Servicios, ampliar `WhatsAppDraftedReplyPolicyTests.cs` con horas, fechas, importes decimales, enlaces, correos y teléfonos. Probar valores respaldados y otros inventados antes de ajustar las validaciones. Contrastar instrucciones en español e inglés y verificar que un mensaje previo del operador no habilita una promesa ni una herramienta privada.
- [ ] Evaluar el costo de precargar datos que el turno no necesita. Medir tokens de entrada, salida y caché cuando el proveedor los informe. Coordinar con el trabajo de consumo de IA existente, sin duplicar contadores. Excluir del experimento las lecturas externas, incluso cuando el canal ya las admita. Dejar para otra decisión modelos secundarios, memoria adicional y múltiples agentes. Commit sugerido `perf(ia): validar respuestas simples en un paso para canales habilitados`.

### Verificación y salida

Desde backend, para la fase 0 ejecutar primero estas clases. La prueba de intervención de la fase 3 todavía no existe.

```powershell
$unit = 'ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services'
dotnet test --project tests/ArquitecturaBase.Application.UnitTests/ArquitecturaBase.Application.UnitTests.csproj -- --filter-class "$unit.WhatsAppInboundRoundServiceTests" "$unit.WhatsAppAssistantReplyTests" "$unit.WhatsAppConversationalLoadTurnTests"
dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp.WhatsAppAssistantAutomaticIntegrationTests
```

Para las fases siguientes, repetir por cada clase afectada y cerrar con las comprobaciones completas.

```powershell
dotnet test --project tests/ArquitecturaBase.Application.UnitTests/ArquitecturaBase.Application.UnitTests.csproj -- --filter-class ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services.WhatsAppChatServiceTests
dotnet build ArquitecturaBase.slnx
dotnet test --project tests/ArquitecturaBase.Domain.UnitTests/ArquitecturaBase.Domain.UnitTests.csproj
dotnet test --project tests/ArquitecturaBase.Application.UnitTests/ArquitecturaBase.Application.UnitTests.csproj
dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj
dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp.WhatsAppAssistantAutomaticIntegrationTests ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp.WhatsAppChatInterventionTests
```

Desde `../ArquitecturaBaseFront`.

```powershell
npm test -- src/features/whatsapp/lib/replyAvailability.test.ts src/features/whatsapp/hooks/useChatThreadActions.test.tsx src/features/whatsapp/pages/WhatsAppChatPage.test.tsx src/features/whatsapp/pages/AssistantAgentPage.test.tsx
npm run build
npm run lint
```

- [ ] Build sin advertencias, suites y escenas afectadas en verde. Verificar recuperación y reposo con la [medición estricta](../guides/mensajeria-rabbitmq.md). Durante diez minutos sin trabajo, verificar cero consultas periódicas de descubrimiento en SQL, Redis, broker o HTTP, incluidas dependencias. Clasificar por separado salud, latidos y reintentos identificados. No equiparar recorridos de tablas con número de sentencias.
- [ ] Medir primero la versión base y después cada fase con el mismo modelo, casos y configuración. En dev, con datos ficticios, dos sesiones y un teléfono autorizado, separar recepción del webhook, preparación, llamadas a IA, reserva, aceptación de Meta y entrega. Registrar tamaño de muestra, mediana y percentil 95 por escenario, consumo por conversación, descartes, duplicados, aclaraciones resueltas y derivaciones por motivo. Sin cuerpos ni teléfonos en métricas.
- [ ] Para el texto listo y sin contención, exigir cero espera fija antes del primer intento incluso sin avanzar el reloj. Evaluar si se llega a una llamada en el 90 % de las consultas simples y a una mediana de cuatro segundos hasta aceptación por Meta. Son objetivos experimentales. No prometer mejoras de latencia, ahorro ni compatibilidad con modelos sin medirlos. Probar también cuotas agotadas, formularios activos y agentes anteriores.
- [ ] Antes de habilitar en clientes, exigir cero duplicados en las carreras probadas, cero derivaciones por la primera duda en el comportamiento nuevo, cero cambios de modo por enviar texto y cero envíos fuera de permisos o ventana. Validar que se conserva una derivación expresamente pedida y que los formularios siguen funcionando.
- [ ] Activar por instalación después de validar dev. Si hay regresión, volver al comportamiento previo para entradas nuevas, preservar historial y resolver salidas ya reservadas antes de retroceder de versión. Actualizar [WhatsApp](../features/whatsapp.md), ayuda y diseño al implementar. Ningún cambio de producción forma parte de esta propuesta.

## Para decidir: un formulario junto con otras acciones

Lo decidido el 2026-10-21 admitía «un texto y un formulario, o dos formularios», y AS3 muestra una ráfaga que responde con un
texto y dos formularios. Lo programado deja ir solo un formulario, o la pregunta de cuál: mezclado con otras acciones no sale
nada y deriva (`replyNotAllowed`, en `WhatsAppAssistantReplyPolicy.PrepareAsync`). El usuario acepta la diferencia o pide que
se programe la mezcla ([W-1](../reviews/2026-11-18-barrido-documental.md#w-1-un-formulario-junto-con-otras-acciones-en-una-respuesta-del-agente)).

## Lo que queda de fotos y documentos

Documentos por WhatsApp entregó la copia, la lectura y el prellenado ([formularios](../features/formularios.md#la-bandeja-documentos-recibidos--doc5-a-2026-11-12)).
Quedan dos cosas, que se deciden junto con ese circuito:

- **Casos por tipo de entrada foto o documento** («cuando manda una foto de un ticket»): hoy el tipo de entrada es Cualquiera,
  Texto o Audio ([W-15](../reviews/2026-11-18-barrido-documental.md#w-15-casos-con-tipo-de-entrada-foto-o-documento)).
- **Probar el asistente con archivos:** «Probar» acepta sólo texto.

## Consultas a la base de la empresa (CQ), 2026-12-13

El [plan AB-352](2026-12-17-ab-352-herramientas-del-asistente.md) concentra CQ, el cliente común, la publicación de herramientas y la guía de instalación por empresa.

### Piloto SQL MCP Server

Retirado de la API, Inicio y WhatsApp el 17/12/2026. El [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) conserva la referencia histórica. El túnel, las conexiones y el cliente MCP siguen disponibles.

## Herramientas visuales y publicación MCP

El [plan único](2026-12-17-ab-352-herramientas-del-asistente.md) reúne las decisiones, dependencias y pruebas de aceptación.

## Tercera etapa: agentes

**Qué cambia.** El asistente ya se modela como el **agente principal**, una fila con su perfil, conocimiento, casos, límites y acciones permitidas, así esta etapa agrega más filas y su ruteo sin rehacer nada. Un agente es un asistente especializado: perfil e instrucciones propias, solo el conocimiento que le corresponde, sus casos, sus acciones permitidas y su tono. En la primera etapa hay uno solo, el principal. En esta, el negocio crea varios desde un menú «Agentes». Por ejemplo:
- ventas: catálogo, precios y pedidos;
- soporte: reclamos y el formulario de visita;
- personal interno: licencias y recibos.

**Qué se construye:**
1. **Crear agentes** con su prompt de «qué hace», más casos, conocimiento, acciones y límites, y «Probar el agente».
2. **Ruteo:** a qué agente va una conversación, de una de tres formas:
   - por número de WhatsApp o canal;
   - por tipo de contacto (empleados o clientes, según su cuenta o su rol);
   - un clasificador que lee el primer mensaje y elige el agente. El clasificador es lo último y lleva su propia calificación.
3. **Pases:** un agente pasa la conversación a otro o a una persona, con el motivo visible en el chat.
4. **Un solo motor:** cada agente es una configuración de canal con su conjunto de capacidades, sin otro motor ([ADR 0020][0020]).

**Cuándo conviene.** Cuando el público o el propósito cambian mucho (empleados frente a clientes, o números distintos), o cuando un solo agente junta tantos casos que empieza a confundirse. Mientras tanto, alcanza un agente con casos.

[0020]: ../decisions/0020-motor-unico-de-ia-con-capacidades.md
