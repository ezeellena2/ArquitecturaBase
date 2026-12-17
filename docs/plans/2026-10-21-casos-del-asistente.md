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

**Revisión del 17/12/2026.** Sobre `1399f6c33` y el borrador local de `business.propose-read`. El [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) cubre un conteo de desarrollo en Inicio. El [cliente MCP remoto](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md) y el [piloto de SQL MCP](#piloto-sql-mcp-server) tienen transportes distintos. El borrador amplía Inicio a consultas sucesivas sobre una misma publicación y ensaya la entrega de filas y agregados a empleados por WhatsApp. Cada ampliación requiere su propia verificación.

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

**Prioridad del 17/12.** Continuar el [piloto SQL MCP Server](#piloto-sql-mcp-server) en Inicio. CQ-E0 a CQ-E3 describen la alternativa de lecturas definidas. Evitar implementar ambos recorridos para la misma consulta. Para extender el piloto a WhatsApp, resolver primero el alcance y las [pruebas del canal](#límites-entre-conversación-y-consultas-externas).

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

**Objetivo del 17/12/2026.** Demostrar qué contesta el asistente cuando recibe nombres de campos sin relaciones ni consultas por pregunta, con SQL separado como referencia. Priorizar Microsoft Data API builder dentro de CQ. Las etapas CQ-E0 a CQ-E3 de lecturas definidas quedan como alternativa pendiente. El piloto de laboratorio puede ejecutarse sin BX-E1 y no modifica BX.

**Arquitectura propuesta.** Primero laboratorio aislado con DAB 2.1.7 por stdio y el proveedor OpenAI de la instalación. Después, solo si pasa los controles, una capacidad de conteo en Inicio, sobre una entidad y con el catálogo precargado. Aplicar .NET 10, SQL Server, PostgreSQL, xUnit v3 y las reglas de [validación](../guides/validar-un-cambio.md). Avanzar paso a paso con la guía de ejecución de planes disponible en el entorno.

[Especificación](../specs/2026-12-16-sql-mcp-server.md) · [Ficha](../features/sql-mcp-server.md) · [ADR del piloto de Inicio](../decisions/0052-piloto-sql-mcp-server.md) · [Receta](../guides/probar-sql-mcp-server.md) · [Evidencia](../reviews/2026-12-16-prueba-sql-mcp.md)

#### DAB-0 · Prueba manual y preparación

- [x] Verificar acceso solo lectura y certificado, ejecutar las series de una y tres tablas, y las cuatro preguntas comerciales. Registrar las consultas del modelo por separado de los controles SQL.
- [x] Revisar diferencias de período, universo, moneda, tamaño de respuesta y llamadas encadenadas. Conservar cifras y listas fuera de la plantilla.
- [x] Repetir el 17/12 con la receta, sin modificar el prompt. Entre las 00:05 y las 00:06 de Argentina coincidieron total, filtro y cero real con SQL y se rechazó la lectura de once filas. Los cuatro casos comerciales repitieron el resultado cualitativo del día anterior. Ver [perfil y resultados](../reviews/2026-12-16-prueba-sql-mcp.md#repetición-del-17122026).
- [ ] Revisar con el responsable los criterios del anexo. Cerrar como ensayo de capacidades, dejando sin habilitar informes que mezclen monedas, omitan filas o devuelvan importes sin validar.

#### DAB-1 · Calificación repetible en aislamiento

- [x] Crear `harnesses/sql-mcp/AGENTS.md`, `CLAUDE.md` con `@AGENTS.md`, `README.md` y `run.ps1`. Registrar el área en `harnesses/README.md` y el [mapa](../architecture/mapa-de-instrucciones.md) cuando se implemente. Separar validación sin red, SQL sintético y proveedor real optativo. No reutilizar secretos de la aplicación en archivos.
- [x] Escribir primero `harnesses/sql-mcp/cases.json` y `fixture.sql` con dos monedas, dos zonas, un vendedor ausente, un código cero, un nulo, una venta exactamente en el corte, una factura con dos líneas y un remito. El resultado esperado vive fuera del mensaje de la IA.
- [x] Añadir `harnesses/sql-mcp/verify.ps1`. En rojo, rechazar una suma mixta, un total presentado como subconjunto, una muestra presentada como completa y una operación no permitida. En verde, aceptar el conteo, el cero real y la aclaración sin cifra según cada caso.
- [x] Ejecutar `./harnesses/sql-mcp/run.ps1 -SelfTest` sin secretos y `./harnesses/sql-mcp/run.ps1 -Fixture` con SQL Server efímero. Exigir que la evidencia solo contenga caso, versión, rondas, clase de resultado y diferencias sin datos de negocio. Commit sugerido `test: calificar las lecturas de SQL MCP con datos ficticios`.

**Resultado del 17/12/2026.** El [laboratorio](../../harnesses/sql-mcp/README.md) pasó los controles sin red y los cuatro conteos contra SQL Server efímero. Se aisló la proyección en una vista después de comprobar que el permiso parcial sobre la tabla impedía a DAB cargar su esquema. La columna excluida es deliberadamente ficticia.

#### DAB-2 · Resolver el contrato antes de programar Inicio

- [x] Verificar contra los esquemas reales de DAB que `McpToolSchema` rechaza estructuras anidadas. Reproducir la política en `tests/ArquitecturaBase.Domain.UnitTests/Modules/Mcp/McpToolSchemaTests.cs`. No ampliar el cliente genérico por defecto.
- [x] Probar en laboratorio un adaptador con la operación plana de la especificación, una conexión fijada por el servidor para esa sesión, aislada por instalación y sin acceso a herramientas de escritura. Validar tipos y comparar el conteo con el de SQL sintético. Bloquear campos ajenos, filtros libres y un segundo destino.

**Resultado técnico del 17/12/2026.** El adaptador de laboratorio admite un conteo o una aclaración. Se contrastaron las formas nativas de las tres herramientas con DAB 2.1.7. La conexión queda fijada al contenedor efímero por sesión. Con OpenAI se verificaron cuatro conteos y dos aclaraciones, además de una pregunta libre. Ver [evidencia](../reviews/2026-12-16-prueba-sql-mcp.md#laboratorio-con-datos-ficticios-del-17122026). El [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) precisa el aislamiento del piloto de desarrollo.

- [ ] Resolver y registrar transporte autenticado, provisión, rotación, aislamiento, límite de tiempo, red, aprobación de columnas y acceso efectivo. Revisar [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) y [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md). Decidir el ADR 0052 antes de habilitar un recorrido nuevo. Si no hay transporte admisible, mantener solo el laboratorio.

#### DAB-3 · Publicación y primer conteo

**Corte para pruebas del 17/12/2026.** El [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) acota la integración a una revisión de instalación con una sola tabla y campos enteros publicados. Se implementó una oferta exclusiva con permiso propio, revisión, TLS fijado y DAB por stdio, sin cambiar el cliente MCP remoto. Se verificaron tres conteos por el túnel y el recorrido HTTP de Inicio con proveedor y contador simulados. Siguen pendientes la administración visual, el catálogo editable y la validación de red productiva.

- [ ] Dibujar y aprobar primero la selección de campos en el [tablero de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md). Definir permiso de negocio, alcance de todas las filas, aviso al proveedor y revocación. Documentar la responsabilidad en las instrucciones de las carpetas afectadas y el mapa.
- [ ] En `tests/ArquitecturaBase.Api.IntegrationTests/Modules/ExternalDatabases/ExternalDatabaseSqlServerTests.cs` reproducir primero fuente sin clave comprobable, cambio de tipo, columna nueva, autorización vencida y conexión pausada. Exigir que no se consulte ninguna de ellas.
- [ ] Extender `src/ArquitecturaBase.Application/Modules/ExternalDatabases/Services/ExternalDatabaseService.cs` y los puertos de su módulo para descubrir metadatos a pedido y guardar la revisión aprobada. Aplicar transacción explícita, 409 por conflicto y procedimiento de migración del repositorio. Publicar solo la revisión aprobada. Probar una edición concurrente y la baja de una columna.
- [ ] En `tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantExecutionServiceTests.cs` escribir casos rojos de revocación durante la lectura, nueva llamada después de un resultado y mezcla con archivo o propuesta. Antes de despachar, rechazar la tanda completa si una lectura de uso exclusivo viene con otra invocación. Probar DAB+DAB, DAB+MCP y MCP+DAB, además de mantener la prueba vigente de MCP+MCP. Conservar el cupo común y expresar la exclusividad en el contrato neutral de capacidades, sin nombres de módulos en el motor.
- [ ] Respetar I4 de las [instrucciones de IA](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/AGENTS.md). Si se incorpora una capacidad o versión sellada, desplegar primero el lector con la oferta apagada y habilitarla en otro despliegue. Verificar que los turnos anteriores se siguen leyendo.
- [ ] Implementar el adaptador aprobado en el módulo dueño, revalidar antes de ejecutar y entregar, distinguir cero, rechazo y resultado incompleto. Cubrir filtros omitidos y campos no publicados. Probar que deshabilitar la fuente no afecta las demás herramientas. Cada cambio de contrato exporta DTO, OpenAPI y ejemplos, con pruebas y escenas del front afectado.
- [ ] Ejecutar desde la raíz `dotnet build ArquitecturaBase.slnx`, los unitarios y ArchitectureTests completos y la integración afectada. Para el corte de SQL usar `dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases.ExternalDatabaseSqlServerTests"`. Cierre con cero advertencias, resultados documentados y permisos revocados sin entrega de datos. Separar commits de publicación y ejecución.

**Salida y reversión.** Para el primer corte, autorizar solo el caso simple que iguala SQL y bloquea accesos fuera del alcance. Si cambia el catálogo o falla una verificación, pausar la fuente y retirar su oferta. No poner en producción los cruces del laboratorio, WhatsApp ni las cuatro respuestas comerciales por haber completado la demostración.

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
