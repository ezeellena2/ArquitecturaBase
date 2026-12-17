# Casos del asistente

**Estado:** decidido el 2026-10-21 (AS1-A y AS2–AS6), programado en back y front del 2026-11-11 al 2026-11-14, calificado y
probado en la prueba integral; condensado el 2026-11-26. Las reglas están en
[WhatsApp](../features/whatsapp.md#casos-del-asistente--2026-11-11), las lecturas precargadas en
[IA](../features/inteligencia-artificial.md#lecturas-precargadas-y-varias-propuestas--casos-del-asistente-2026-11-12), la
decisión en el [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md) y las pantallas en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/asistente-casos.md). Lo programado se recupera desde la
[procedencia](../history/README.md#cierre-del-2026-11-26). Acá queda lo que sigue abierto. El 2026-12-13 se sumaron las
[consultas a la base de la empresa](#consultas-a-la-base-de-la-empresa-cq-2026-12-13) (CQ), en propuesta.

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

**Revisión del 17/12/2026.** Se retiró el [piloto SQL integrado](../decisions/0052-piloto-sql-mcp-server.md). Las pruebas de WhatsApp con datos externos quedan pendientes del [cliente MCP remoto](2026-12-07-modulos-por-empresa-tuneles-y-mcp.md).

**Orden recomendado.** Avanzar con las fases 0 a 4 con las consultas externas de WhatsApp apagadas. Ejecutar por separado las pruebas de Inicio. Integrar los cambios compartidos de acceso y respuesta sobre una misma revisión antes de habilitar datos en el canal. Dejar la prioridad temporal y la fase 5 como experimentos independientes. El primer envío humano sólo necesita resolver quién contestó ese turno.

| Responsable | Decisión que le corresponde |
|---|---|
| WhatsApp | Identificar al destinatario y al operador, decidir si el turno sigue vigente, respetar la intervención humana y reservar una sola salida. Saludar, aclarar y ofrecer ayuda sin consultar el ERP. |
| Motor de IA | Filtrar por permisos y adjuntos, aplicar un cupo común y validar la propuesta elegida. Evitar excepciones por nombre de herramienta. |
| Bases externas | Publicar las operaciones permitidas, fijar el alcance de filas y columnas, validar filtros, ejecutar la lectura y comprobar su vigencia. Devolver el resultado autorizado o explicar por qué falta. |

Reutilizar el catálogo y la selección de propuestas existentes. El canal necesita la respuesta autorizada y una referencia para verificarla antes del envío. Mantener los campos, filtros y operaciones SQL dentro de Bases externas. Evitar un puerto del núcleo y una rama en el motor por cada operación nueva. Conservar el flujo de RabbitMQ existente, sin otra cola, otro agente ni consultas periódicas para esperar resultados.

**Pruebas de integración.** Repetir sobre la revisión que se vaya a integrar. Estos riesgos se observaron en el borrador y no acreditan una falla en producción. La primera prueba corresponde a Inicio. Las restantes condicionan la habilitación de datos por WhatsApp.

- [ ] **Inicio.** Probar descubrimiento, lectura y agregado sólo sobre la misma publicación vigente, con el mismo permiso y dentro del presupuesto del turno. Ante una instrucción incrustada en una fila, impedir que se pase a otra conexión, un MCP remoto o una escritura. Mantener el cliente remoto limitado a una tanda. Verificar que un resultado parcial nunca se presente como total.
- [ ] **Cupo.** Con agente, perfil de redacción, formularios, soporte, todos los permisos y texto sin adjuntos, probar el pedido real al doble del proveedor. El catálogo acepta hasta 17 al reservar un lugar adicional para la lectura y `LlmConversationHttpTransport` rechaza más de 16. Contar también el cierre. Si no hay lugar, omitir la nueva oferta opcional antes de sellar el turno. Conservar soporte y formularios. Repetir con archivo y sin el módulo externo.
- [ ] **Alcance.** El borrador combina `externaldatabases.query` y `PersonalReadsEnabled` para que un empleado vinculado consulte filas y agregados publicados, incluso sin filtro. Esto requiere autorizar ese alcance para el canal. Para los datos del propio contacto de [CQ2](#consultas-a-la-base-de-la-empresa-cq-2026-12-13), el servidor debe imponer la identidad aun si el modelo omite o cambia el filtro. Probar dos cuentas con datos distintos, un filtro ajeno, un contacto sin vínculo y la revocación.
- [ ] **Cantidad de datos.** La propuesta le indica al modelo de una a tres filas o grupos. El validador común permite diez y usa diez por defecto. Fijar el límite del canal en el servidor y comprobar `first` ausente, 1, 3, 4 y 10, selección omitida, columnas sin publicar y página parcial. Mantener el límite propio de Inicio.
- [ ] **Falla sin derivación involuntaria.** En `WhatsAppAssistantReplyPolicy`, `Check` rechaza la propuesta de lectura y el caso especial sólo borra el error si obtiene texto válido. Resolver la propuesta elegida una sola vez. Distinguir cero real, página vacía, aclaración, rechazo, tiempo agotado y resultado incompleto. Una indisponibilidad por sí sola conserva Asistente y ofrece ayuda, salvo regla obligatoria.
- [ ] **Entrega y memoria.** Invalidar una lectura si cambia la publicación, la conexión, el permiso o el vínculo entre lectura y reserva. Verificar la referencia de la lectura usada en esa salida. Quitar el permiso de consulta no debe invalidar un saludo independiente. Intercalar un mensaje humano durante la lectura y reiniciar antes de enviar. Comprobar que el resultado tardío no sale y que el siguiente turno no reenvía datos externos al modelo por el historial de WhatsApp sin autorización.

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

**Qué configura el negocio.** Mantener perfil, tono, información confirmada, casos especiales, permisos y límites. Proponer al crear el agente una bienvenida y una aclaración útiles por defecto. Las instalaciones con agente guardado conservan sus reglas hasta que el responsable pruebe y guarde el nuevo comportamiento. Mostrar en «Probar» el efecto de «Cualquier otra cosa» y cómo cambiarlo. Conservar la opción de derivar directamente si el negocio la eligió y la conducta vigente sin agente. No crear reglas particulares por cliente.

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

**Prioridad del 17/12/2026.** El [plan de herramientas visuales y publicación MCP](#herramientas-visuales-y-publicación-mcp) parte de un servidor independiente registrado por URL.

**Qué resuelve.** Que el asistente conteste en vivo con datos del ERP de la empresa: «¿cuánto stock hay de este artículo?»,
«¿qué pedidos abiertos tiene este cliente?». Estos datos se leen en el momento y no se copian. Para copiar una lista está el
[origen base externa](2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13) de los catálogos.
Las dos cosas usan la misma lectura definida del [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md), en
propuesta, sobre la conexión por túnel del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
Ticket: AB-352. La [revisión independiente del 2026-12-13](../reviews/2026-12-13-codex-lecturas-definidas-bx-cq.md) se
verificó contra el código y está incorporada.

**Un motor, dos puertas.** El chat de Inicio y el asistente de WhatsApp son canales del mismo motor ([ADR 0020][0020]), con
reglas distintas porque del otro lado hay alguien distinto:
- **Inicio, primero.** Lo usa un empleado con `ai.assistant.use`, y cada consulta pide además su propio permiso.
- **WhatsApp, acceso personal propuesto en CQ2.** El servidor fija la clave de la cuenta vinculada. Esta propuesta requiere un ADR propio y depende de identificar al contacto. Un informe general para empleados por WhatsApp es un alcance distinto. Antes de habilitarlo, documentar quién puede recibirlo, qué datos abarca y qué permiso específico lo permite en ese canal. Mantenerlo apagado mientras falte esa decisión.

**Recorrido en Inicio:**
1. En Bases externas › «Lecturas», el administrador agrega una lectura de uso «Asistente» y define:
   - la tabla o vista y las columnas que ve el modelo;
   - los filtros fijos;
   - los parámetros, por ejemplo «artículo» sobre la columna de la descripción, con «contiene»;
   - el tope de filas, hasta 50;
   - la descripción para el asistente, de 10 a 300 caracteres;
   - el permiso que hace falta.
2. Antes de habilitarla, la prueba con valores de ejemplo muestra lo que vería el modelo, y la pantalla avisa que los
   valores de esas columnas se mandan al proveedor de IA de la instalación y quedan en la conversación según su retención.
   Metadatos y filas de ejemplo los ve sólo quien tiene `externaldatabases.manage`, y sólo de las columnas elegidas.
3. Habilitada, el chat de Inicio la ofrece a quien tenga ese permiso. El modelo elige la consulta y completa los parámetros.
4. La respuesta cita la consulta como fuente. Si la base no responde, lo dice y el turno sigue.

**Piezas.** La familia de lecturas externas ya existe para MCP; el motor sólo cambia en cómo reparte el cupo (abajo).

| Pieza | Dónde | Patrón | Trabajo |
| --- | --- | --- | --- |
| `ExternalDatabaseRead` de uso asistente | Domain del módulo, la misma de BX | Query Object | parámetros tipados, descripción aprobada y permiso |
| `ExternalDatabaseAssistantCapabilitySource` | `Modules/ExternalDatabases/Channels` | Adapter de `IAssistantCapabilitySource`, con `ExternalToolFamily` | `externaldb.read@1`, una oferta por lectura habilitada, como `McpAssistantCapabilitySource` |
| `IExternalDatabaseReadRunner` | el de BX | Builder | corre la lectura con los valores como parámetros y sus topes |
| `AiAssistantCapabilityCatalogPolicy.ListExternalToolsAsync` | motor de la IA | — | alternar entre familias al llenar el cupo, sin nombrar a ninguna |

Antes de ejecutar, como `McpAssistantCapabilitySource`, la fuente vuelve a leer la lectura (activa y con la revisión que se
ofreció), la conexión con su prueba vigente, el permiso efectivo de la persona y la selección sellada.

Hereda las reglas del [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md):
- sólo en Inicio;
- descripción aprobada y esquema plano;
- permiso sellado en el turno;
- resultado truncado y marcado como dato externo no confiable (baja el riesgo de una fila con instrucciones, no lo elimina);
- una sola tanda externa por turno;
- exclusión con las lecturas internas sensibles y las propuestas;
- un máximo de lecturas habilitadas en Configuración, que es administración y no el cupo de ofertas.

**El cupo de ofertas es uno solo, y ya está lleno.** El motor da a las familias externas, juntas, como mucho
`min(4, 16 − terminales − capacidades no externas)` ofertas. En Inicio, con todo prendido, hay 5 consultas fijas, 6 de
Formularios (dos lecturas y dos propuestas de autoría, más la lectura y la propuesta de filtros) y la terminal: quedan justo
4 lugares para MCP y esta familia juntas. Importar una planilla no cuenta, porque exige un adjunto, y con un adjunto no se
ofrecen externas. Hoy el motor llena el cupo en el orden del Id, así que `externaldb.read` dejaría afuera a `mcp.tool`: por
eso pasa a alternar entre familias, una oferta de cada una por vuelta. Contado en el código el 2026-12-13
(`AiAssistantChannelPolicy`, `BusinessFormAuthoringAssistantCapabilitySource`,
`BusinessFormCatalogAssistantCapabilitySource` y `AiAssistantCapabilityCatalogPolicy`).

**Para decidir** (la recomendada primero), en un tablero de decisiones:

- **CQ1. Dónde se aprueban las consultas.**
  - **A (recomendada): en Bases externas,** con el mismo diálogo para habilitar que las herramientas MCP (descripción,
    permiso y esquema a la vista).
  - **B: en la configuración de la IA, junto a MCP.** Queda una sola lista de herramientas, pero la pantalla de la IA tendría
    que conocer otro módulo.
- **CQ2. WhatsApp** (el [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md) lo deja afuera mientras
  tanto).
  - **A (recomendada): sólo con los datos del propio contacto,** con su ADR en la etapa de agentes.
  - **B: nunca por WhatsApp.**

**Etapas.** Arrancan después de BX-E1, la lectura definida, y pueden ir en paralelo con BX-E2 y BX-E3:

| Etapa | Qué incluye | Cómo se prueba |
| --- | --- | --- |
| CQ-E0 | Tablero de decisiones CQ1 y CQ2 y, con lo elegido, la pantalla de una lectura de uso asistente (amplía el [tablero BE](../../../ArquitecturaBaseFront/docs/design/bases-externas.md) y toma el diálogo del [tablero MC](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md)) | se elige en el tablero |
| CQ-E1 | Lectura de uso asistente: parámetros tipados con operadores de su tipo, descripción, permiso, prueba con valores de ejemplo, aviso del proveedor y máximo en Configuración | unitarias del constructor con parámetros, del escape de comodines y del carácter de escape; integración con SQL Server en un contenedor |
| CQ-E2 | La alternancia de familias en el motor; `externaldb.read@1` registrada en un despliegue y ofrecida en Inicio en el siguiente (I4), con la revalidación antes de ejecutar | `AiAssistantExecutionServiceTests` con dos familias de prueba y el cupo lleno en los dos órdenes, permiso que falta, revocación y cambio de la lectura entre la oferta y la ejecución, y turnos sellados; arnés `assistant-qualification` con selección entre consultas e instrucciones dentro de una fila; prueba a mano con una base real |
| CQ-E3 | WhatsApp con la clave del contacto | ADR propio, después de la etapa de agentes, si en CQ2 se elige A |

### Piloto SQL MCP Server

Retirado de la API, Inicio y WhatsApp el 17/12/2026. El [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) conserva la referencia histórica. El túnel, las conexiones y el cliente MCP siguen disponibles.

## Herramientas visuales y publicación MCP

**Plan de desarrollo del 17/12/2026 · Propuesta sin implementar.** Ampliación de CQ (AB-352). El objetivo es que un administrador convierta una conexión verificada en herramientas de lectura, las pruebe sin código y elija cuáles ofrece en Inicio, WhatsApp y servidores MCP por URL. Una herramienta nueva se publica como configuración de la instalación, sin recompilar ni desplegar. El administrador puede construirla a mano aunque la IA esté apagada.

**Primera entrega útil.** Publicar por instalación el servidor SQL MCP de Microsoft conectado a la base de esa empresa. Registrar su URL HTTPS en [Conexiones MCP](../features/mcp.md), descubrir las herramientas de lectura nativas y verificar el resultado contra SQL. El editor visual y las herramientas de negocio propias son ampliaciones posteriores.

### Orden de trabajo compartido con Conexiones MCP

**Estado al 17/12/2026.** Se retiró el piloto integrado en `2397db780`. El [cliente común](../features/mcp.md) ya admite la versión `2025-06-18` y el validador acepta los tres esquemas de Microsoft guardados en el laboratorio. Conserva las listas, el objeto `having` y el mínimo de `first` al volver a leer el esquema aprobado. Falta verificar el catálogo por HTTPS con el servidor real y completar una consulta desde la aplicación.

**Despliegue propuesto para MCP-0.** Una instancia configurada de [SQL MCP Server de Microsoft](https://learn.microsoft.com/azure/data-api-builder/mcp/overview) es el servidor MCP de la empresa. La aplicación y los clientes externos autorizados pueden usar la misma URL. Verificar que el proceso tenga acceso al extremo del túnel desde su propia red. Antes de mantener una copia del código del proveedor o interponer otro servidor, evaluar si la operación se resuelve con configuración y [herramientas personalizadas](https://learn.microsoft.com/azure/data-api-builder/mcp/how-to-configure-custom-tools).

1. **Servidor y cliente.** Empezar por MCP-0 con datos ficticios. El servidor independiente conecta con SQL. El [plan del cliente común](2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#11-conexiones-mcp-personales-y-empresariales-en-inicio-y-whatsapp) concentra autenticación, permisos y compatibilidad de esquemas en los cortes 0 a 3. Registrar allí las pruebas de listas, objetos y límites con ejemplos de más de un proveedor. Evitar adaptaciones por nombre de herramienta.
2. **Inicio y WhatsApp.** Validar MCP-3 con las herramientas nativas y luego MCP-5 con el corte 4 del cliente. Probar «¿Cuál es el artículo 10?» y «¿Cuánto queda en el depósito 2?». Si falta un dato, pedirlo en la conversación. Para varias llamadas dentro de una misma respuesta, seguir el corte 5 del cliente. Conservar el límite vigente hasta validar ese cambio.
3. **Herramientas propias y página de instalación.** MCP-1 y MCP-2 agregan el editor visual. MCP-4 publica herramientas propias y su [guía por empresa](#página-de-presentación-e-instalación-del-mcp). Estos pasos pueden esperar a que funcione la conexión por URL. La página explica cómo conectarse y no reemplaza al servidor.

**Arquitectura propuesta.** El servidor de la empresa administra el acceso a SQL Server y las entidades publicadas. La aplicación consume su endpoint Streamable HTTP a través del cliente genérico. Coordinar el uso en Inicio y WhatsApp con el [plan de conexiones personales y empresariales](2026-12-07-modulos-por-empresa-tuneles-y-mcp.md). Evitar reintroducir un proceso DAB por turno o un tratamiento especial de SQL en los canales.

### Punto de partida y alcance

| Existe al planificar | Qué conservar y qué falta |
| --- | --- |
| [Bases externas](../features/bases-externas.md) | Conexión, credencial protegida, prueba de solo lectura, revisión, política de destino, túnel y certificado fijado. Añadir descubrimiento a demanda y aprobación visual de fuentes. Verificar la vigencia de 24 horas y la restricción de salida de red de AB-357 antes de ampliar producción. |
| [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) | Piloto retirado. El conector por URL aún no está publicado. |
| [Conexiones MCP](../features/mcp.md) | Consume servidores remotos. Mantener su dirección, permisos, políticas y límite de una tanda. Crear una pantalla diferenciada «Servidores MCP» para publicar operaciones locales. Excluir la reexportación de herramientas remotas. |
| [Identidad](../features/identidad.md) y [administración](../features/administracion.md) | Reutilizar cuentas, roles, permisos efectivos y OpenIddict. Faltan registro de clientes MCP, autorización por recurso, consentimiento, descubrimiento y revocación comprobada de ese acceso. |
| [IA](../features/inteligencia-artificial.md) | OpenRouter ya usa Chat Completions. Conservar catálogo, perfil, medición, costos y adaptadores directos. La conexión activa se determina en cada instalación. El servidor MCP responde a Codex sin invocar a otro modelo. |

**Cómo se integra con lo pendiente.** Este orden actualiza la prioridad anterior del piloto y desglosa CQ-E0 a CQ-E3. Tomar CQ1-A como propuesta de interfaz. Compartir con [BX-E1](2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13) la definición de fuente y la validación del [ADR 0047 en propuesta](../decisions/0047-lecturas-definidas-sobre-bases-externas.md). Coordinar su contrato antes de crear tablas. BX conserva la copia de listas. Este plan cubre consultas en vivo. El permiso de consulta y la publicación por canal se resuelven aquí. CQ2 para clientes externos de WhatsApp sigue pendiente y separado del empleado vinculado.

**Decisiones de arquitectura que exige el primer corte.** Actualizar el alcance propuesto del ADR 0047 para que las operaciones compatibles se traduzcan a DAB. Reservar el constructor SQL de BX para los usos justificados de BX. Documentar en un ADR la publicación remota, el límite entre módulos y el recorrido de autorización antes de abrir rutas. Mantener vigentes las restricciones del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) y del [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md). Una capacidad que el adaptador no soporte se muestra como no disponible. Nunca se reintenta con SQL libre.

### Contrato del diseñador y del ejecutor

| Pantalla | Decisión del administrador | Resultado persistido |
| --- | --- | --- |
| Bases externas → Modelo de datos | Elegir conexión, esquema, tabla o vista, clave, campos, tipo, significado, unidad, moneda, sensibilidad y qué representa una fila. | Fuente aprobada con revisión de la conexión y huella de la proyección. Las columnas nuevas quedan excluidas. |
| Herramientas de IA → Nueva | Definir nombre estable, descripción, listado, conteo o agregado, medida, agrupación, orden, tope, parámetros tipados con obligatoriedad, condiciones fijas y campos de salida. | Borrador editable y esquema de entrada y salida generado. Permiso por consulta del catálogo activo. Cambiar una condición invalida la prueba. |
| Probar | Elegir argumentos de ejemplo, ver etiquetas, filas, unidades, advertencias y el contrato que recibirá el consumidor. Comparar con el informe del sistema de origen. | Constancia de prueba por revisión, usuario y fecha. Nunca guardar la muestra en la definición. |
| Servidores MCP | Crear nombre y ruta estable, elegir herramientas y revisiones, previsualizar el catálogo por permiso, publicar, pausar o volver a una revisión. Inicio y WhatsApp se habilitan por separado. | Publicación con servidor, canales y herramientas autorizadas. Un mismo recurso lógico puede compartir una herramienta con otras publicaciones sin copiar su definición. |
| Presentación e instalación del MCP | Desde Servidores MCP, editar la descripción de la publicación, previsualizar la página con la marca de la empresa y copiar el enlace para compartirla. | Cada publicación tiene una guía en el dominio de su instalación. La página toma el catálogo vigente y respeta los permisos de quien la visita. |

**Ejemplo sintético de una definición guardada.** Los nombres comerciales apuntan a identificadores aprobados. El cliente solo envía `{"articulo":10}`. La unidad es parte de la medida aprobada. Si no está definida, el diseñador bloquea la suma.

```json
{
  "name": "stock_por_deposito",
  "description": "Consultá las existencias de un artículo por depósito en kilos.",
  "source": "existencias",
  "sourceRevision": 3,
  "inputs": [{ "name": "articulo", "type": "integer", "required": true }],
  "filters": [{ "field": "producto", "operator": "eq", "input": "articulo" }],
  "operation": "sum",
  "measure": "peso_neto_kg",
  "groupBy": ["deposito"],
  "order": ["deposito"],
  "limit": 10,
  "output": ["deposito", "peso_neto_kg"]
}
```

**Caso de aceptación reproducible.** Cargar en la fuente sintética el artículo 10 con 700 y 500 kg en Norte y 840 kg en Sur, y el 11 con 900 kg en Norte. La prueba y los consumidores autorizados deben devolver dos grupos, Norte 1.200 kg y Sur 840 kg. El total de referencia es 2.040 kg. No sumar páginas incompletas. Probar también ausencia de filas, cero explícito, medida nula, otra unidad, parámetro de texto, propiedad extra y depósito fuera del alcance. Rechazar el parámetro inválido antes de abrir SQL. Si la unidad es heterogénea, exigir agrupación compatible o bloquear la operación.

**Reglas de ejecución.**

1. Resolver instalación, actor, canal, publicación y revisión en el servidor. Cruzar permiso de canal, permiso de consulta, habilitación de herramienta y alcance de filas. Separar administrar la conexión, diseñar, probar con datos, publicar y ejecutar. Ninguna de esas operaciones otorga automáticamente las demás. En la primera entrega admitir únicamente fuentes cuyas filas completas pueda ver cada usuario autorizado, incluidos los agregados. Excluir del editor, las pruebas, Inicio, WhatsApp y el servidor MCP cualquier origen que necesite restringir filas por usuario hasta que el propio origen imponga esa política y se verifique con dos identidades distintas.
2. Validar contra un esquema cerrado. Combinar mediante `AND` las condiciones obligatorias del servidor, los filtros fijos y los parámetros admitidos. Estos filtros y la clave del vínculo son controles adicionales a la política del origen. Una entrada opcional ausente solo elimina su propio filtro. El solicitante nunca elige conexión, identidad, columnas, expresiones, destino ni límite. Generar la consulta desde identificadores aprobados y valores tipados, sin interpolar texto recibido.
3. Comprobar permisos actuales, vigencia, firma de la selección y metadatos al ejecutar. Leer fuera de la transacción de PostgreSQL. Acotar tiempo, bytes, concurrencia, filas y grupos. Devolver datos estructurados, unidad, alcance, indicación de resultado incompleto y referencia de evidencia. Distinguir cero, sin coincidencias, dato desconocido y fuente no disponible. Tratar todo texto de la fuente como dato sin autoridad.
4. Revalidar antes de entregar, con una lectura de permisos fresca incluso si el servicio memoizó el resultado en el mismo pedido. No repetir SQL para entregar. Si cambia una revisión o se revoca un permiso durante la ejecución, descartar la salida. Auditar actor, canal, cliente, identificadores de revisión, duración, cantidad y clase de resultado sin filas, parámetros sensibles, mensajes ni secretos.

### Secuencia de implementación

Cada casilla corresponde a una comprobación o cambio revisable. Primero escribir el caso rojo, ejecutar la prueba focal, implementar y repetirla en verde. Registrar resultado y commit chico en español por corte. Los nombres de archivos nuevos son propuestas. En las rutas abreviadas, `Application/`, `Api/`, `Domain/` e `Infrastructure/` parten de `src/ArquitecturaBase.<capa>/Modules/ExternalDatabases/`, `IT/` de `tests/ArquitecturaBase.Api.IntegrationTests/Modules/ExternalDatabases/` y `Front/` de `../ArquitecturaBaseFront/src/features/external-databases/`.

#### MCP-0 · Validar el servidor independiente y la conexión por URL

- [ ] Verificar identidad, conexión por túnel, certificado y acceso de lectura por instalación. Acordar qué entidades publica el servidor.
- [ ] Descubrir las herramientas nativas de DAB por HTTP. Comparar esquemas reales con los admitidos por el cliente. Registrar incompatibilidades y resolverlas en el cliente común.
- [ ] Cotejar con SQL las lecturas y los agregados. Probar una pregunta ambigua, un error de conexión y la revocación del acceso.
- [ ] Dibujar modelo, editor con vista previa, servidor y consentimiento antes de programar UI. Revisar con los [tableros de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md) y [MCP](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md). Mostrar conflicto, revocación, fuente vencida y datos que saldrán al destinatario. Registrar las decisiones de ADR indicadas arriba.

**Salida.** Referencia repetible y límites documentados. Ningún cambio de configuración de la instalación por preparar esta etapa.

#### MCP-1 · Descubrir y aprobar fuentes

- [ ] Extender `IT/ExternalDatabaseSqlServerTests.cs` para negar objetos sin lectura efectiva, tipos incompatibles, vista sin clave comprobable, prueba vencida, cambio de tipo y certificado distinto. Incluir una columna nueva que debe permanecer oculta. Confirmar que descubrir no devuelve filas de negocio. Probar dos identidades con filas disjuntas y una credencial compartida sin aislamiento. En este último caso rechazar la aprobación de la fuente restringida incluso cuando el editor proponga filtrar por titular.
- [ ] Implementar en `Infrastructure/Sql/ExternalDatabaseSchemaReader.cs` la lectura acotada y paginada de metadatos bajo la política SQL actual. En `Application/Services/ExternalDatabaseService.cs` exponerla por el puerto del módulo. Reutilizar la definición común BX-E1. Probar con DAB cada tipo y vista antes de ofrecerlos.
- [ ] Guardar la proyección aprobada y la revisión en `Domain/ExternalDatabaseRead.cs` y `Infrastructure/Persistence/Configurations/ExternalDatabaseReadConfiguration.cs`. Agregar migración según [la guía](../guides/migracion.md), con el modelo EF presente aunque el módulo esté apagado. Invalidar la aprobación si cambia un campo usado, el destino o la credencial. Bloquear la baja con dependencias activas.
- [ ] Ampliar `Api/Controllers/ExternalDatabasesController.cs`, `Front/api/externalDatabases.ts` y `Front/pages/ExternalDatabasesPage.tsx`. Agregar explorador con selección explícita y prueba de dos administradores editando la misma revisión. El segundo obtiene 409 y conserva su borrador.

**Salida.** Se puede elegir una fuente verificable sin editar configuración del host ni publicar datos al asistente.

#### MCP-2 · Crear, probar y versionar herramientas

- [ ] Crear `tests/ArquitecturaBase.Application.UnitTests/Modules/ExternalDatabases/ToolDefinitionTests.cs`. Cubrir nombres duplicados, palabras reservadas del asistente, tipos y valores fuera de rango, campos ocultos, filtros fijos, límite de diez, inyección en filtros, monedas mixtas y grupos truncados. Verificar equivalencia entre el esquema mostrado y el validador.
- [ ] Implementar `Domain/ExternalToolDefinition.cs`, `Application/Services/ExternalToolService.cs` y repositorio, lector y configuración EF del módulo. Separar borrador mutable de versiones publicadas inmutables. Hacer única la combinación servidor y nombre. Usar `IUnitOfWork` y revisión esperada para publicar solo lo probado. Una prueba obsoleta o fallida deja intacta la versión vigente.
- [ ] Comprobar la compatibilidad de la definición publicada con las herramientas de lectura y agregación del servidor. Verificar filtros, campos, agrupaciones y errores contra SQL.
- [ ] Registrar permisos siguiendo [permiso nuevo](../guides/permiso-nuevo.md). Implementar `Api/Controllers/ExternalToolsController.cs` con contratos MVC para listar, guardar borrador, probar, publicar, pausar y consultar revisiones bajo `api/external-tools`. La prueba usa el mismo ejecutor, permiso y alcance del operador, sin pasar por el modelo. Contrastar 401, 403, 409, límites y auditoría sin contenido.
- [ ] Crear `Front/pages/ExternalToolsPage.tsx`, `Front/components/ExternalToolEditor.tsx` y sus pruebas. Parametrizar listas, conteos y agregados admitidos sin texto SQL. Mostrar contrato, valores ficticios, resultado real solo al probar con permiso, advertencias y canales. Confirmar que el editor descarta la prueba al cambiar la entrada y que el servidor lo exige aunque se omita la pantalla.

**Salida.** Crear ambas herramientas del primer recorrido desde cero, sin cambio de código por herramienta. Una revisión nueva se puede pausar o reemplazar por la anterior después de revalidarla.

#### MCP-3 · Integrar Inicio mediante Conexiones MCP

- [ ] Repetir la matriz de [consultas externas](#límites-entre-conversación-y-consultas-externas) desde el cliente genérico con revisión cambiada, adjunto, entradas no confiables y permiso revocado.
- [ ] Descubrir, revisar y habilitar las herramientas por URL. Comprobar que la API no necesite instalar DAB ni conocer credenciales SQL para llamarlas.
- [ ] Repetir el ejemplo en Inicio con perfil de conversación simulado. Probar una segunda pregunta que requiere evidencia nueva, una lectura parcial y un modelo sin herramientas. Desplegar primero lectores de versiones selladas con oferta apagada y comprobar turnos antiguos antes de activar la nueva versión (I4).

**Salida.** El resultado de Inicio coincide con la consulta de referencia en SQL y, cuando exista la herramienta propia, con el editor. No se duplican consultas en un turno ni se pierde el historial anterior.

#### MCP-4 · Publicar un servidor y guiar la instalación en Codex

- [ ] Probar en `IT/McpPublicationTests.cs` dos servidores lógicos dentro de la misma instalación, permisos distintos y una segunda instalación independiente. Una herramienta compartida conserva su identidad y versión. Un token del primer recurso no accede al segundo. Cubrir acceso directo por nombre, publicación pausada, cambio entre descubrimiento y llamada y permiso revocado durante SQL.
- [ ] Crear `Domain/McpPublication.cs`, `Application/Services/McpPublicationService.cs`, su persistencia y `Api/Controllers/McpPublicationsController.cs` para administración bajo `api/mcp-publications`. Crear `Front/pages/McpPublicationsPage.tsx` con ruta única, selector de revisiones, permisos, prueba de visibilidad, copiar URL, pausar y revertir. Cambios atómicos y auditoría de publicación. Rutas estables por instalación como `/mcp/comercial`.
- [ ] Antes de exponer el transporte, ampliar `tests/ArquitecturaBase.Api.IntegrationTests/Auth/OpenIddictServerTests.cs`, `src/ArquitecturaBase.Infrastructure/Identity/OpenIddict/OpenIddictRegistration.cs` y `src/ArquitecturaBase.Api/Authentication/OpenIdPrincipalFactory.cs`. Resolver con las extensiones del host la [autorización MCP](https://modelcontextprotocol.io/specification/latest/basic/authorization). Exigir descubrimiento de recurso protegido y emisor, código con PKCE S256, redirecciones validadas, consentimiento explícito, recurso y audiencia exactos, alcance de lectura, expiración y revocación. Probar que la sesión web y el token normal de la API no conceden acceso MCP y viceversa. Mantener la identidad del núcleo independiente del módulo.
- [ ] Probar primero un cliente registrado explícitamente. Para conectar pegando solo la URL como en el MCP de referencia, probar con Codex el registro dinámico restringido de clientes públicos, límites de alta y redirecciones loopback válidas. Confirmar cancelación, renovación y revocación sin afectar al cliente web. No dar por terminado el flujo de URL hasta probarlo con un perfil limpio. Documentar los requisitos de cada cliente adicional.
- [ ] Implementar en `Api/Controllers/McpServerController.cs` el borde de protocolo propio, separado del CRUD, con servicios de Application. Evaluar el SDK de C# en el ADR y probar la versión negociada con el cliente. Cubrir inicio, notificaciones, [descubrimiento y ejecución](https://modelcontextprotocol.io/specification/latest/server/tools), cursores ligados a usuario y revisión, errores de protocolo, tipo de contenido, origen, límites y cancelación. Evitar capturar la ruta con la SPA. Aplicar [prefijo de backend](../guides/prefijo-de-backend.md), inventario de rutas y pruebas del proxy. Las llamadas resuelven la definición vigente y su contrato. Un cambio incompatible exige nombre nuevo o retirar el anterior.
- [ ] En Dev conectar Codex por HTTPS, autorizar, listar, llamar con datos sintéticos y repetir tras pausar y revocar. Comprobar con contadores que no se invoca a OpenRouter, OpenAI ni otro proveedor desde el servidor. Avisar que el cliente autorizado recibe el resultado y puede compartirlo con su propio proveedor. Registrar matriz de clientes y versiones realmente probadas.

##### Página de presentación e instalación del MCP

Cada empresa comparte una guía desde su aplicación. Al publicar un servidor, la misma plantilla genera su página sin programar ni desplegar un sitio por empresa. Instalar consiste en conectar un asistente a ese servidor. Para reutilizar definiciones en otra empresa con su propia base, ver MCP-7B.

- [ ] Dibujar la página en escritorio y móvil según la [guía visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md). Distinguir **Compartir guía** (`/integraciones/mcp/comercial`, página web) de **Copiar URL del servidor** (`/mcp/comercial`, dirección para el asistente). Generar ambas direcciones absolutas con el origen público de la instalación y la ruta de la publicación.
- [ ] En `IT/McpPublicationTests.cs` probar dos instalaciones con la misma ruta y marcas distintas, dos publicaciones en una instalación y dos usuarios con permisos diferentes. Sin sesión mostrar solo la marca y el acceso para iniciar sesión. Tras el ingreso, volver a la guía y mostrar únicamente las herramientas permitidas por el mismo criterio que usa `tools/list`. Una publicación pausada, inexistente o sin acceso deja la guía sin catálogo ni opción de conexión.
- [ ] En `Application/Services/McpPublicationService.cs` y `Api/Controllers/McpPublicationsController.cs` ofrecer la presentación al usuario autorizado sin exigir permisos de administración. Reutilizar nombre, descripción y revisión de la publicación. Incluir la URL del servidor y las descripciones aprobadas de sus herramientas. Excluir credenciales, datos de conexión SQL y resultados reales. Abrir la guía no ejecuta consultas ni concede acceso OAuth.
- [ ] Crear `Front/pages/McpInstallationPage.tsx` y enlazarla desde `Front/pages/McpPublicationsPage.tsx`. Reutilizar la [marca de la instalación](../features/administracion.md) de `api/settings/presentation`, con el nombre si falta el logo. Mostrar para qué sirve el servidor, qué puede consultar la cuenta y los pasos para copiar la URL, agregarla en Codex, autorizar el acceso y comprobar la conexión. Explicar qué datos recibe el asistente y cómo revocar el acceso. Ofrecer instrucciones solo para clientes verificados.
- [ ] Probar en `Front/pages/McpInstallationPage.test.tsx` y en escenas de escritorio y móvil la marca con y sin logo, el regreso tras iniciar sesión, la copia de cada enlace, el acceso denegado y la pausa. En Dev abrir la guía compartida con un perfil limpio sin permisos de administración, seguirla hasta la primera consulta de prueba en Codex, revocar el acceso y comprobar que el cliente ya no puede consultar.

**Salida del primer recorrido.** Publicar y retirar desde pantalla sin despliegue. Cada empresa puede compartir su guía con su propia marca, dominio y herramientas. Un operador puede conectar su asistente siguiendo la guía y usar las dos consultas según sus permisos. Las llamadas no autorizadas se rechazan antes de leer. Mantener apagada la exposición remota en otras instalaciones.

#### MCP-5 · WhatsApp con autorización propia

- [ ] Verificar con el cliente MCP genérico en WhatsApp el vínculo del titular, los permisos de la conexión y la entrega al mismo usuario en modo automático.
- [ ] Verificar que un cambio a atención manual, un mensaje más reciente, una desvinculación o una herramienta retirada antes del envío impidan entregar evidencia vieja. Probar el peor catálogo con formularios y soporte, el límite 16/17, el tiempo de vuelta al proveedor y la entrega única. Aplicar los controles compartidos con la [conversación natural](#conversación-natural-e-intervención-humana), sin duplicar colas ni reintentos.
- [ ] Probar con dobles de Meta y del modelo. Dejar separada la prueba real iniciada por un titular autorizado en un entorno aprobado. Para permitir consultas de clientes sobre sus propios datos, resolver CQ2 y su ADR, exigir el vínculo verificado y probar dos titulares cruzados. Hasta entonces denegar ese público.

**Salida.** Mismo cálculo que en Inicio, respuesta conversacional sustentada y cero entregas a un destinatario no autorizado. La habilitación de Inicio o Codex no cambia WhatsApp.

#### MCP-6 · Crear borradores en lenguaje natural con OpenRouter y proveedores directos

- [ ] Implementar en `Front/components/ExternalToolEditor.tsx` la opción «Proponer con IA». Mostrar proveedor, modelo, metadatos que saldrán y una vista de diferencias. Pedir, por ejemplo, «Contá los clientes por zona y permitime filtrar por vendedor». Si hay dos medidas posibles, pedir aclaración. Permitir completar a mano cuando la IA esté deshabilitada o falle.
- [ ] Reutilizar los contratos neutrales de IA y el adaptador `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/ChatCompletions/ChatCompletionsConversationClient.cs` para OpenRouter. Revisar la dependencia opcional mediante un puerto de Application con implementación apagada. Seleccionar la conexión y el perfil calificado de la instalación, conservar proveedores directos y separar credenciales y consumos de Dev y cada empresa. Verificar compatibilidad real del modelo con herramientas, esquema y cierre. No cambiar de proveedor automáticamente ante un error.
- [ ] Enviar solo el pedido revisado y los alias, tipos y operaciones aprobados necesarios. Excluir muestras, secretos y cadenas de conexión. Validar una propuesta estructurada con el mismo validador del diseñador. Impedir SQL, URL, permisos, publicación, ejecución y campos desconocidos desde la respuesta del modelo. Guardar únicamente como borrador tras revisión del operador. Exigir prueba y publicación explícitas.
- [ ] Con dobles de Chat Completions y del proveedor directo probar ambigüedad, contenido malicioso, respuesta inválida, modelo incompatible, falta de saldo, timeout, 429 y cancelación. Contabilizar llamadas, tokens y costo por instalación en Consumo. Distinguir estimación de costo de gasto acreditado por proveedor. Calificar en Dev con metadatos sintéticos y presupuesto aprobado antes de habilitar inferencia real.

**Salida.** La propuesta produce el mismo contrato que el editor manual. El modelo carece de autoridad para ampliar acceso. Sin saldo sigue operativo el camino manual y la ejecución MCP externa.

#### MCP-7 · Ampliaciones independientes después del primer recorrido

| Orden | Trabajo y archivos de partida | Condición de aceptación |
| --- | --- | --- |
| 7A | [ ] En el editor añadir medidas calculadas con operadores cerrados, precisión y división por cero definidas. Para cruces, empezar con vistas verificadas. Antes de relaciones visuales, ampliar el ADR 0047, registrar claves, cardinalidad y granularidad y calificar un ejecutor compatible. | Una factura con dos renglones no duplica la cabecera. Sin relaciones inferidas ni sumas de unidades incompatibles. Rechazar ciclos, expansión sin tope y campos no autorizados. |
| 7B | [ ] En `Application/Services/ExternalToolPackageService.cs` y el editor exportar e importar paquetes con versión de formato, mapeos semánticos y casos ficticios. Validar tamaño, referencias, nombres y conflictos. Excluir datos reales, destinos, credenciales, permisos efectivos y autorizaciones. | Importar en otra instalación sin tocar la original. Reasignar fuentes y permisos locales. Solo quedan borradores hasta repetir validación, prueba y publicación. |
| 7C | [ ] Diseñar en ADR separado una segunda fuente de lectura HTTP. Extraer un contrato común al existir el segundo consumidor. Definir en Configuración destinos previamente aprobados, métodos de lectura, parámetros y proyección de respuesta. Usar la política de salida del servidor y credenciales propias por instalación. | Probar un API simulado, timeout, redirección a red privada, cambio de destino y respuesta excesiva. Bloquear URL del modelo y filtración de credenciales. |
| 7D | [ ] Tratar acciones y flujos como una etapa separada con primer caso de negocio concreto. Antes de implementar, acordar ADR, puerto del servicio de negocio, permiso específico, vista previa, confirmación explícita ligada a actor, argumentos y vencimiento, idempotencia y conciliación de estado incierto. | Probar doble confirmación, autorización revocada, caída tras el efecto y reanudación. Un único efecto verificable. Mantener SQL externo de solo lectura y acciones deshabilitadas hasta su propia calificación. |

### Verificación y salida por instalación

Ejecutar desde la raíz del backend. Para cada clase nueva sustituir el filtro por su nombre completo. La prueba con SQL efímero requiere Docker. Al implementar el front, ejecutar los comandos en su repositorio.

```powershell
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet build ArquitecturaBase.slnx
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj
Push-Location ../ArquitecturaBaseFront
try {
    pwsh -NoProfile -File ../ArquitecturaBase/harnesses/carril/carril.ps1 -- npm run test -- src/features/external-databases
    pwsh -NoProfile -File ../ArquitecturaBase/harnesses/carril/carril.ps1 -- npm run test:visual -- externalDatabases
} finally { Pop-Location }
```

- [ ] **Por corte.** Aplicar [verificación y cierre](../guides/validar-un-cambio.md#verificación-y-cierre). Exigir build sin advertencias, unitarios y arquitectura completos al cerrar, integración afectada, contratos del front, escenas afectadas y corrida diaria según la guía. Revisar migración, prueba con módulo apagado, rutas en `tests/ArquitecturaBase.Api.IntegrationTests/Contracts/ExplicitRouteInventoryTests.cs`, OpenAPI o protocolo propio, ejemplos, textos es/en y límites entre módulos.
- [ ] **Dev.** Probar fallas de enlace, esquema, permisos y proveedor. Medir duración por tramo, consultas SQL, tamaño, llamadas al modelo y costo frente al piloto. Comprobar que sin uso no hay consultas periódicas. Guardar evidencia anonimizada con revisión, casos y diferencias. Bloquear la salida si hay fugas, resultados falsos, duplicación o regresión de límites sin resolver.
- [ ] **Instalación de prueba.** Con red verificada, comparar cada herramienta con el ERP en el mismo corte. Habilitar los canales por separado y comprobar el aislamiento entre instalaciones.
- [ ] **Reversión ensayada.** Pausar la publicación y revocar el acceso externo, descartar entregas pendientes de esa revisión, volver a la última definición aprobada y aún válida o restaurar la oferta anterior solo donde conserve autorización. Si falla la conexión o la autorización, mantener el canal sin esa lectura. Conservar historial y auditoría, sin revertir datos del ERP ni modificar el túnel.
- [ ] **Cierre documental.** Actualizar ficha, ADR, mapas y pares de instrucciones de las áreas creadas, premisas y [auditoría documental](../guides/auditar-documentacion.md). Pasar a las fuentes canónicas solo los cortes comprobados. Mantener abiertos por separado los de MCP-7 que no se hayan implementado.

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
