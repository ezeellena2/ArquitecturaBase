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

**Qué configura el negocio.** Mantener perfil, tono, información confirmada, casos especiales, permisos y límites. Proponer al crear el agente una bienvenida y una aclaración útiles por defecto. Las instalaciones con agente guardado conservan sus reglas hasta que el responsable pruebe y guarde el nuevo comportamiento. Mostrar en «Probar» qué pasa con un mensaje que no entra en ningún caso y cómo sumarle un caso propio. Desde el 2026-12-21 no hay «Cualquier otra cosa»; qué recibe ese mensaje lo fija [CO4-B](#ordenar-los-casos-y-responder-sin-caso-co1-e-co2-c-y-co4-b-2026-12-21), que también cubre la fila «Consulta clara sobre el negocio» de la tabla. Conservar la opción de derivar directamente si el negocio la eligió y la conducta vigente sin agente. No crear reglas particulares por cliente.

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

## Ordenar los casos y responder sin caso (CO1-E, CO2-C y CO4-B), 2026-12-21

**Decidido el 2026-12-21, sin programar.** El titular eligió en el lienzo [Asistente · ordenar los casos](https://claude.ai/artifact/2fc81XvqQ9sw6eYxhsvyNu) y el diseño quedó en [asistente-casos.md](../../../ArquitecturaBaseFront/docs/design/asistente-casos.md#ordenar-los-casos-co1-e-co2-c-y-co4-b--2026-12-21); cada tarea del front se compara elemento por elemento con su tablero. No tiene ticket: el titular pidió el 21/12 que no se abran sin su pedido.

### Qué cambia

- **CO1-E · Una lista con etiquetas.** Casos deja los bloques «Casos propios», «De los formularios» y «De Soporte», las flechas y los números. Queda una sola lista: cada caso muestra sus etiquetas delante de «Cualquier entrada → acción», y arriba van «Buscar un caso» y los filtros «Etiqueta» y «Qué hace». El asistente elige con el [orden confirmado el 2026-12-23](#circuitos-armados-por-el-negocio-ci-2026-12-22), no el primero de arriba abajo.
- **CO2-C · «De Soporte» es un caso propio.** Se va el caso fijo con candado. Donde estaba activo pasa a ser un caso propio «Cuenta un problema con la app o pide una mejora. → Pedir al soporte», que se edita, se pausa o se borra como cualquier otro.
- **CO4-B · Sin caso, responde lo que puede.** Una pregunta de datos sigue yendo a la consulta habilitada. Una pregunta sobre el negocio se responde con la información del negocio. Lo demás recibe un «no sé» redactado, con lo que sí sabe hacer. Un caso «No responder» sigue ganando, y un tema de Límites sigue derivando. Reemplaza la regla del mismo día, «lo que no encaja en ningún caso no se responde».

### Lo que el tablero no fija

Se resuelve con la opción más simple:

- **Etiquetas.** Hasta 5 por caso, de hasta 30 caracteres, sin repetir (sin distinguir mayúsculas). Se guardan en cada caso, dentro del JSON de `Cases`, sin migración de esquema; un caso guardado antes lee una lista vacía. Se cargan con el mismo patrón de «Temas que no responde» (`AssistantLimitsTab`): un cuadro con «Agregar» y las etiquetas debajo, que sugiere las ya usadas en el agente y en los formularios. El modelo no las lee: sirven para que el admin ordene y encuentre.
- **Etiquetas de un formulario.** Van en `BusinessFormDefinition`, junto a `OfferWhen` y con la misma revisión del borrador. Como «Cuándo lo ofrece», no cambian versiones ni piden publicar. Necesitan migración. El puerto que le da los formularios al agente suma sus etiquetas, sin que WhatsApp nombre a BusinessForms. Las de las consultas armadas se suman con AB-352 (CA-E1), cuando esas consultas existan.
- **Nombre del caso.** Hoy un caso es sólo su «cuándo»: nadie puede nombrarlo ni entra en un botón. Suma un nombre de hasta 20 caracteres, el tope de un botón de WhatsApp, con traducción optativa. Va en el mismo JSON de `Cases`, sin migración. Un caso guardado antes queda sin nombre: funciona igual, pero no entra en la pregunta «cuál» hasta que se lo pongan.
- **Orden de la lista.** Primero los casos propios, en su orden guardado (uno nuevo va al final); después los formularios, en el orden en que llegan hoy. No se reordena nada.
- **Filtros.** «Etiqueta» y «Qué hace» van en la pieza para elegir, sin cantidades (DS1-A), y la búsqueda mira el «cuándo» y la acción. Si hay filtros pero ningún caso coincide, se ve el vacío de «no hay coincidencias» con su botón para quitar los filtros.
- **El caso de Soporte en una instalación sin Soporte.** La migración no sabe qué módulos tiene cada instalación. Por eso un caso propio con `SupportRequest` se guarda igual: el editor sólo lo ofrece con Soporte, la fila dice «Soporte no está instalado» (motivo de lo apagado) y el turno no lo usa. Hoy esa capacidad ya se ofrece sólo con `ISupportRequestChannel` habilitado. El 400 de `cases[i].action.kind` sin Soporte se va.
- **El «no sé» sin perfil calificado para redactar.** Sale un texto fijo de los recursos del módulo (es y en): «No sé contestarte sobre eso. Te puedo ayudar con:» y un renglón por cada cosa que sabe hacer. Los renglones son los formularios que puede ofrecer, por su nombre; «Consultas de datos», si hay una consulta habilitada; «Información del negocio», si hay hechos confirmados; y «Hablar con una persona», si puede derivar. Cuenta contra el tope de respuestas del día, como cualquier texto.

### Tareas

TDD: cada paso empieza con su prueba en rojo. Rutas del módulo desde `src/ArquitecturaBase.*/Modules/WhatsApp/`; el front, desde `../ArquitecturaBaseFront/src/features/`.

- [ ] Antes de programar el front, sumar al lienzo lo que el plan nombra y los tableros no dibujan, con la confirmación del titular: el vacío de «no hay coincidencias», la fila del caso de Soporte sin Soporte instalado, las etiquetas en el editor del caso y en el del formulario, el nombre del caso, la pregunta «cuál» con sus botones, el aviso de un «cuándo» parecido y el «no sé» en Probar.

#### 1. CO2-C · Soporte como caso propio

- [ ] Dominio: `WhatsAppAssistantAgent` pierde `SupportCaseActive` y el `Update` que lo recibe (`WhatsAppAssistantAgentTests`).
- [ ] Migración `ConvertWhatsAppAssistantSupportCase`: donde `SupportCaseActive` es verdadero, agrega al final de `Cases` el caso con `SupportRequest`, entrada Cualquiera, activo y el «cuándo» fijo en el idioma original del agente. Antes, consultar en dev y en cada cliente que ningún agente tenga 20 casos. La columna se borra en el despliegue siguiente, junto con `Fallback` ([convivencia](../guides/migracion.md#convivencia-de-versiones)). Prueba en `WhatsAppAssistantAgentMigrationTests`.
- [ ] Contrato: `GET` deja de traer `supportCase` y `PUT` rechaza `supportCaseActive`, como se hizo con `fallback`. `WhatsAppAssistantAgentReadPolicy`, `WhatsAppAssistantAgentService`, `WhatsAppAssistantAgentViewPolicy` y `WhatsAppAssistantSupportPolicy` dejan de leerlo. `WhatsAppAssistantCapabilityPolicy` ofrece `helpdesk.propose-request@1` sólo con un caso propio activo con `SupportRequest` o sin agente guardado. `whatsapp.agent@1` deja de nombrar `supportCase`.
- [ ] Front: sin bloque ni candado. La fila es la de un caso propio, con su motivo si Soporte no está instalado; el editor ofrece «Pedir al soporte» sólo con Soporte. Revisar `AssistantCasesTab`, `AssistantCaseEditor`, `assistantAgentDraft`, `api/assistantAgent` y la revisión del 409 (`AssistantConflictReview`).
- [ ] Pruebas de la clase: `WhatsAppAssistantAgentServiceTests`, `WhatsAppAssistantSupportTests` y, con PostgreSQL, `WhatsAppAssistantAgentEndpointsTests` y `WhatsAppAssistantSupportIntegrationTests`. Commit sugerido `feat(whatsapp): el caso de Soporte pasa a ser un caso propio (CO2-C)`.

#### 2. CO1-E · Etiquetas y el caso que mejor encaja

- [ ] Dominio: `WhatsAppAssistantCase` suma `Labels` y `Name`. `WhatsAppAssistantAgent.Rules` normaliza (recorta y quita repetidos) y valida los topes con sus errores en `WhatsAppAssistantAgentErrors`, traducidos en es y en. `BusinessFormDefinition` suma sus etiquetas con las mismas reglas, en su propio `Errors`.
- [ ] API: el caso propio del `PUT` y el borrador del formulario reciben las etiquetas, con su problema por ruta (`cases[2].labels[1]`), y el caso, además, su nombre. El `GET` del agente devuelve las etiquetas de cada caso y de cada formulario, y el nombre de cada caso. Se actualizan el OpenAPI, los ejemplos y la cohorte `whatsapp-assistant-agent-http`.
- [ ] Modelo: la descripción de `whatsapp.agent@1` cambia «the first active case, in order» por «the case or form the person names; otherwise the active one whose «when» best matches; when two fit, the more specific one; if still in doubt, ask which». Los casos siguen llegando en su orden, sin que el orden decida.
- [ ] Preguntar cuál: hoy sólo existe entre dos o tres formularios (`forms.clarify-registration@1`). `whatsapp.reply` suma en su versión siguiente el tipo «cuál», con dos o tres casos o formularios leídos en ese turno. El servidor pone la pregunta fija y los nombres en los botones, y el toque sigue con el elegido. Se agrega a esa capacidad, no como una nueva: un turno de WhatsApp ya ofrece 15 de las 16 que admite, o las 16 con una planilla.
- [ ] Front: `AssistantCasesTab` como el tablero CO1-E, con búsqueda, los dos filtros, las etiquetas y la lista sin flechas ni números; el nombre y las etiquetas en `AssistantCaseEditor`; las etiquetas también en `business-forms/pages/FormEditorPage`, debajo de «Cuándo lo ofrece». Escenas `assistant-agent-cases` y las del editor del formulario en es y en, a 1440, 390 y 320, con el vacío de «no hay coincidencias».
- [ ] Pruebas de la clase: `WhatsAppAssistantAgentTests`, `WhatsAppAssistantAgentServiceTests`, `WhatsAppAssistantAgentCapabilitySourceTests`, las del borrador de BusinessForms, `WhatsAppAssistantAgentEndpointsTests` y la integración del borrador del formulario. En el front, `assistantAgentDraft.test.ts`, `AssistantAgentPage.test.tsx` y los tests del editor del formulario. Commits sugeridos `feat(whatsapp): etiquetas en los casos y el caso que mejor encaja (CO1-E)` en el back y en el front.

#### 3. CO4-B · Responder sin caso

- [ ] `whatsapp.draft-reply@1` vuelve a aceptar `caseSource: "fallback"` («sin caso») para dos cosas. Una es responder una pregunta sobre el negocio con sus hechos. La otra es el «no sé», que nombra el tema y lista lo que sabe hacer a partir de lo leído: el agente, los formularios candidatos, la información del negocio y la consulta habilitada. Ese «sólo `own`» del 2026-12-21 no salió de `main`. `WhatsAppDraftedReplyPolicy` lo valida igual que un redactado de un caso.
- [ ] `whatsapp.reply@2` suma el tipo `cannotHelp` (sin caso), y el servidor contesta con el texto fijo y la lista. La `@1` sigue cerrando los turnos ya sellados. El modelo lo usa cuando no tiene la capacidad de redactar, porque el motor la deja afuera sin perfil calificado.
- [ ] La descripción de `whatsapp.agent@1` reemplaza «anything else gets noReply with caseSource fallback» por el recorrido de CO4-B: primero una pregunta de datos, después una del negocio, después el «no sé». Un caso «No responder» y un tema de Límites conservan su conducta. `WhatsAppAssistantAgent.NoCase` queda sólo para lo que el modelo marque «no responder» sin caso, y su documentación cambia.
- [ ] Probar y el chat ya muestran «sin caso» (sin la fila «Caso»). Cambian la (i) de «Casos» (`cases.help`, es y en) y los ejemplos de Probar.
- [ ] Enmienda del [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md): sin caso, el asistente redacta con la información del negocio o con lo que sabe hacer, con los mismos límites.
- [ ] Pruebas de la clase: `WhatsAppAssistantReplyTests`, que cubre la pregunta del negocio, el «no sé» redactado, el fijo sin perfil, un caso «No responder» que gana, un tema bloqueado que deriva y el tope del día. También `WhatsAppDraftedReplyPolicyTests`, `WhatsAppAssistantAgentCapabilitySourceTests`, `WhatsAppAssistantAgentTestPolicyTests`, `WhatsAppAssistantDraftContextTests` y, con PostgreSQL, `WhatsAppAssistantAgentEndpointsTests`. Commit sugerido `feat(whatsapp): sin caso, responder lo que puede o decir qué sabe hacer (CO4-B)`.

#### 4. Calificación y cierre

- [ ] Volver a calificar `channel-agent` en vivo, con el visto bueno del titular y la máquina quieta. Una sola corrida cubre lo pendiente del 21/12 y los casos nuevos: dos casos que se pisan (gana el más específico), uno pedido por su nombre, dos que encajan igual (pregunta cuál), una pregunta del negocio sin caso, «¿quién ganó el partido?», cadenas con un caso «No responder», una pregunta de datos y Soporte como caso propio. Se suman al set del arnés antes de correr.
- [ ] Docs: [WhatsApp › Casos del asistente](../features/whatsapp.md#casos-del-asistente--2026-11-11) y su sección de Soporte; el `AGENTS.md` de `Domain/Modules/WhatsApp` (`NoCase` y `SupportCaseActive`); las diferencias de lo programado en el diseño del front; y el plan se retira con la auditoría documental.
- [ ] Al terminar: build sin advertencias, Domain, Application y `ArchitectureTests` enteros (incluido `ModuleBoundaryTests`), la integración de WhatsApp y BusinessForms que cambió y, en el front, los tests y escenas afectados.
- [ ] Publicación: el front primero. El titular pidió el 2026-12-23 publicar todo lo que está en `main`, así que «Cualquier otra cosa» (back `10ec82cf`, front `3eb24cb1`) sale antes que CO4-B: hasta programarla, lo que no encaja en ningún caso no recibe respuesta. La migración de CO2-C corre en cada instalación.

## Circuitos armados por el negocio (CI), 2026-12-22

**En pausa desde el 2026-12-22, a pedido del titular:** antes se ordena el motor ([UA6](2026-12-17-ab-352-herramientas-del-asistente.md#primero-ordenar-el-motor-ua6-propuesta-del-2026-12-22)).

**CI1, CI3 y CI4 a CI9 decididas; falta confirmar las piezas (CI10). Sin programar.** El titular pidió crear los casos «de manera totalmente dinámica», como los formularios
y los catálogos, después de comparar con dos bots de WhatsApp: uno de atención con menús y otro de consultas sobre datos propios.

**Decidido el mismo día: derivar sólo si la persona lo pide.** Si falta un dato, el asistente contesta que no lo tiene y no
deriva. Se va el motivo `unknown` de `whatsapp.reply` y se suma el pedido explícito de una persona, que hoy sin un caso propio
no tiene motivo. Un caso o un tema de Límites que el administrador configuró para derivar se conservan. Los cuatro casos
`agent-unknown-*` del arnés pasan a esperar la respuesta. Entra con CO4-B y se califica en su misma corrida.

**Qué falta.** Un caso de hoy es «cuándo» y **una** acción. No encadena pasos ni recuerda en cuál va la persona. Los botones
son hasta tres y llevan a un formulario, un texto o una derivación, nunca a otra pregunta.

**La propuesta.** Un circuito es un caso con varios pasos, guardado como dato y con revisión. Se programan una sola vez las
piezas; el negocio arma con ellas los circuitos que quiera:

| Pieza | Estado |
|---|---|
| Responder con un texto o con la información del negocio | Existe |
| Pedir datos con un formulario, abierto o conversando | Existe |
| Pasar a una persona | Existe; falta el horario de atención |
| Menú de opciones que lleva a otro paso | Falta; hoy hay hasta tres botones con destinos fijos |
| Consultar un dato y contestarlo | Falta; es la consulta verificada de UA-E3 |
| Seguir por un camino u otro según lo elegido o un dato | Falta |

La IA elige el circuito, entiende lo que la persona escribe y contesta si cambia de tema. El servidor lleva el paso actual y
ejecuta sólo lo definido, según el [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md). No es el «Flujos» (C6)
de ese ADR: aquel sigue los estados de una respuesta ya cargada; éste, la conversación. Se complementan.

**Para decidir (CI1), cómo se arma.** Tableros del 2026-12-22 en la página «Circuitos» del lienzo
[Asistente · ordenar los casos](https://claude.ai/artifact/2fc81XvqQ9sw6eYxhsvyNu): CI0, CI2, CI1-A1 a A3, CI1-B y CI1-M.

- **A (recomendada):** se describe con palabras, la IA lo arma y queda una lista de pasos que se edita y se prueba.
- **B:** un diagrama con cajas y flechas. Muestra mejor muchos caminos, pero es más difícil de armar y de usar en el celular.
- **C:** sólo instrucciones escritas. Es lo más corto, pero el recorrido depende del modelo y no se puede garantizar.

**CI1 decidida el 2026-12-22: las dos, con el diagrama como vista principal.** La IA propone el diagrama, como hoy propone un
formulario, y una persona lo revisa y lo guarda. Sigue sin programar.

- **Una definición, dos vistas.** Lista y diagrama leen y guardan los mismos pasos. En el celular abre la lista.
- **El diagrama se acomoda solo.** La IA propone los pasos, no las posiciones. Mover una caja es optativo.
- **La IA propone, no aplica.** Al cambiar un circuito que ya existe, el diagrama marca lo que agrega, cambia y quita.
- **Referencias.** [Copilot Studio](https://learn.microsoft.com/en-us/microsoft-copilot-studio/authoring-create-edit-topics) edita
  temas en un diagrama y [los crea o cambia desde una descripción](https://learn.microsoft.com/en-us/microsoft-copilot-studio/nlu-authoring);
  [Twilio Studio](https://www.twilio.com/docs/studio) arma flujos arrastrando piezas.
- **Biblioteca candidata del front:** [React Flow](https://reactflow.dev/) (MIT). No acomoda las cajas sola: su guía remite a
  Dagre o ELK. Se confirma con una prueba chica de teclado, celular y peso antes de sumarla.

**CI3-B decidida el 2026-12-22: circuitos y formularios, en la primera entrega.** Un solo editor de diagramas para los dos, con
motores separados: la conversación dura minutos y espera a quien escribe; una respuesta puede esperar días a otra persona.

- El recorrido del formulario dibuja las reglas de hoy (según un dato, pedir aprobación, armar el PDF y avisar) y las guarda con
  sus revisiones. La aprobación sigue siendo de un nivel.
- Comprobado en el código: las reglas son independientes y pueden cumplirse varias a la vez, así que se dibujan como caminos paralelos.
  «Si no» no existe hoy y se agrega.
- Los estados propios («Flujos», C6 del ADR 0033) no entran en esta entrega.

**Tableros confirmados el 2026-12-22,** en la página «Circuitos» del mismo lienzo: CI4 (la IA propone y marca los cambios), CI5 (el recorrido de un
formulario), CI6 (probar), CI7 (publicar), CI8 (cuando algo se sale del camino, con valores ya elegidos) y CI9 (seguimiento por paso).

**Las piezas (CI10), por confirmar.** El [ADR 0056](../decisions/0056-piezas-y-recorridos-en-un-diagrama.md) define qué hace cada una, qué
salidas tiene y con qué se une.

**La IA entiende y explica cada circuito, pedido del 2026-12-22.** Nadie la programa para cada uno. Cada pieza sabe contarse en palabras y, en
cada pregunta, el servidor arma con eso el texto del circuito guardado. Con ese texto la IA lo elige, lo sigue, propone cambios y contesta
«¿cómo funciona?», «¿qué pasa si…?» y «¿en qué paso estoy?».

- Muestra los pasos reales, como hoy las filas de una consulta. Si el circuito no lo dice, contesta que no está definido.
- Quien conversa ve su propio recorrido. A quién se le avisa y los importes que piden aprobación, sólo quien puede ver los circuitos.
- Vale también para las reglas de los formularios, que hoy la IA no lee. Esa parte no depende de los circuitos.
- Falta su tablero, en Inicio y en WhatsApp. Se califica con circuitos ficticios: cada respuesta nombra los pasos que son y ninguno más.

**Cómo sabe la IA que un circuito existe.** En el código se anotan tres capacidades, las mismas para todos: ver los circuitos, leer cómo
funciona uno y proponer empezarlo. Los circuitos salen de la base en cada mensaje, como hoy los casos y los formularios, así que uno recién
publicado aparece en el mensaje siguiente. La IA propone empezar; el servidor controla el permiso y la versión, guarda el paso y avanza. En
los mensajes que siguen le dice a la IA en qué paso va la persona. Entran después de UA5-A: un turno de WhatsApp ya ofrece 15 o 16 de las 16
capacidades que admite.

**Por MCP, fuera de esta entrega.** La app ya tiene su propio [MCP para Claude](../features/mcp.md#servidor-de-arquitecturabase-para-claude),
apagado por defecto y hoy sólo con un resumen de usuarios; los reportes se suman con AB-451. Un circuito no se ofrece ahí. Si se decide,
sigue la regla de los reportes: cada uno dice dónde se ofrece y empieza apagado.

**Qué gana cuando dos cosas encajan, confirmado el 2026-12-23.** Casos, circuitos y formularios comparten la elección, en Inicio y en
WhatsApp, en este orden:

1. El circuito en curso. Si la persona cambia de tema, se le contesta y se le ofrece seguir (CI8).
2. Lo que la persona nombra: «empecemos Reclamo por un cobro». Un caso hoy no tiene nombre; lo suma CO1-E.
3. Lo que mejor encaja y, si encajan dos, lo más específico.
4. Un circuito antes que el formulario que usa adentro.
5. Si todavía hay duda, pregunta cuál, con botones. No adivina.

Los puntos 2, 3 y 5 entran con CO1-E; el 1 y el 4, con los circuitos. Se califica con pares ficticios que se pisan.

Al guardar un caso o publicar un circuito, la pantalla avisa si su «cuándo» se parece a otro y dice a cuál. No lo impide. Falta su tablero,
que define también cómo se mide el parecido.

**Aristas que el diseño tiene que resolver antes de programar:**

| Tema | Qué tiene que quedar definido |
|---|---|
| Cambiar un circuito en uso | Quien ya empezó termina con la versión que empezó; los nuevos usan la publicada. Borrador y publicado separados |
| Abandono | Cuánto espera cada paso, y qué pasa al vencer o cuando se cierran las 24 horas de WhatsApp |
| Interrupciones | Cambia de tema, pide una persona, quiere volver atrás o cancelar; un operador toma el chat en medio |
| Respuesta inesperada | Escribe en vez de elegir, manda un audio o una foto, toca un botón viejo o dos veces |
| Dos circuitos a la vez | Uno activo por conversación, que manda mientras dura. Si la persona nombra otro, falta definir si el primero se cierra o queda para retomar |
| Consultar | De dónde sale cada dato: una consulta armada, la base externa o un reporte con su ficha (ADR 0055). La misma lectura que usa el resto de la app, sin repetir el cálculo |
| Datos entre pasos | Lo contestado y lo consultado pasa a los pasos siguientes y completa el formulario, con su tipo y su vencimiento |
| Condiciones | Por lo elegido, un dato, el rol o el horario; siempre con un camino para «ninguna de las anteriores» |
| Fallas | La consulta no responde, el formulario se dio de baja o el envío quedó incierto: un camino de error por paso |
| Permisos | Quién arma, quién publica y qué datos puede consultar quien escribe |
| Quién escribe | Hoy el asistente sólo contesta a quien tiene cuenta activa y el teléfono vinculado (`CaptureAsync`). Atender a clientes sin cuenta, como los bots de referencia, es otra decisión y cambia el motor: se toma antes de su diseño |
| Validación al publicar | Pasos sueltos, vueltas sin salida, destinos borrados y límites de WhatsApp (tres botones; más opciones van en lista) |
| Reutilizar | Un circuito que llama a otro, sin llamarse a sí mismo; copiar y exportar |
| Probar y mirar | Recorrerlo sin mandar mensajes; ver en qué paso está cada conversación y dónde abandona la gente |
| Canales | Los mismos pasos en Inicio y en WhatsApp (UA2-A) |
| Costo | Avanzar con un botón no usa la IA; sólo se usa al elegir el circuito y al entender texto libre |

**Orden propuesto,** todo antes de entregar: confirmar los tableros; el ADR; el editor de diagramas con las reglas de los formularios, que ya
tienen motor; el motor de circuitos con preguntar, pedir datos, responder y derivar; la IA que propone en los dos; las condiciones y la
consulta de datos; probar, publicar y seguimiento.

CO1-E y CO2-C cambian la misma pestaña: conviene fijar los tableros de CI antes de programar su front.

## Para decidir: un formulario junto con otras acciones

Se sigue en [AB-352](2026-12-17-ab-352-herramientas-del-asistente.md), después de M2: el titular pidió el 2026-12-25 que una
consulta de datos pueda salir junto con otra respuesta, y el 2026-12-26 sumó los formularios y los archivos. Los casos con foto o
documento y los agentes quedan en espera, porque nadie los pidió (AB-52, cerrado el 2026-12-26).

Lo decidido el 2026-10-21 admitía «un texto y un formulario, o dos formularios», y AS3 muestra una ráfaga que responde con un
texto y dos formularios. Lo programado deja ir solo un formulario, o la pregunta de cuál: mezclado con otras acciones no sale
nada y deriva (`replyNotAllowed`, en `WhatsAppAssistantReplyPolicy.PrepareAsync`). La evidencia está en el
barrido ([W-1](../reviews/2026-11-18-barrido-documental.md#w-1-un-formulario-junto-con-otras-acciones-en-una-respuesta-del-agente)).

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
