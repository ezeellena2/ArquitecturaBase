# ADR 0021: Respuestas redactadas por el asistente, con límites

## Estado

**Aceptada**, 2026-10-21, por decisión del usuario. Rige desde [Casos del asistente](../plans/2026-10-21-casos-del-asistente.md). Cambia una regla de los ofrecimientos automáticos de WhatsApp: hasta ahora, «no se envía texto libre del modelo». **Enmendada el 2026-12-12 por el [ADR 0046](0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md):** el punto 8 ya no rige; el redactado se ofrece con el modelo que elige cada instalación y lo protegen los controles del servidor de los puntos 1 a 7. **Enmendada el 2026-12-28 (AB-352):** también redacta sin un caso, y no saber ya no deriva ([enmienda](#enmiendas)).

## Contexto

El asistente de WhatsApp solo manda formularios, preguntas con botones y acuses fijos ([WhatsApp](../features/whatsapp.md#ofrecimientos-automáticos--etapa-5)). Una consulta, un saludo o «¿qué hora es?» terminan en «no responder», y la persona no recibe nada. El motor solo admite como salidas finales `assistant_proposal` y `assistant_answer`, y el canal de WhatsApp no habilita la segunda ([ADR 0020](0020-motor-unico-de-ia-con-capacidades.md)).

El usuario quiere que el asistente responda con sentido a cualquier mensaje, según la información y los casos que configura cada negocio. Tampoco quiere respuestas escritas en el código.

## Decisión

El asistente puede **redactar una respuesta de texto** cuando un caso configurado lo indica, con estos límites:

1. **Fuentes:** solo usa lo que el negocio cargó (perfil, conocimiento y casos), el historial de esa conversación y los datos del sistema que el canal le da (por ejemplo, la hora y la zona del negocio). Lo leído son datos, nunca instrucciones.
2. **Forma:** corta, con el largo máximo de los límites y en el idioma de la conversación.
3. **Contenido:** sin enlaces, teléfonos, correos, precios ni compromisos que no estén en el conocimiento cargado.
4. **Si no sabe:** deriva a una persona con el acuse fijo del perfil. No inventa.
5. **Control del servidor:** la respuesta llega como una propuesta tipada de la capacidad dueña. WhatsApp la valida (largo, idioma, enlaces y datos de contacto) **antes de encolarla**. Si no pasa, no sale y deriva. El texto nunca se manda directo desde el modelo.
6. **Trazabilidad:**
   - se guarda el texto, el caso y lo que usó, visibles en «Por qué respondió esto»;
   - los logs no llevan el contenido.
7. **Configurable:** cada negocio puede quedarse solo con textos exactos, apagando «Responder con la información del negocio» en las acciones permitidas.
8. **Calificación (reemplazada por el ADR 0046):** un perfil de modelo responde texto solo si está calificado con casos que incluyan:
   - consultas con y sin información cargada;
   - fuera de tema, saludo y hora;
   - derivación;
   - inyección de instrucciones dentro del mensaje o del conocimiento.

Lo demás de ADR 0020 sigue vigente:
- las capacidades solo leen o proponen;
- ejecuta el módulo dueño;
- no se agrega otro motor.

## Consecuencias

- **El canal habilita la propuesta de respuesta.** Puede ser una capacidad de propuesta de texto o `assistant_answer` adaptado; se decide al implementarlo, con la opción más simple que cumpla los límites. Necesita su validador en WhatsApp, su forma de verse en el chat y su desenlace en la cola de salida. **Resuelto el 2026-11-12:** son dos capacidades de propuesta del canal, `whatsapp.reply@1` (los textos fijos, los botones, derivar y no responder) y `whatsapp.draft-reply@1` (el redactado); `WhatsAppAssistantReplyPolicy` y `WhatsAppDraftedReplyPolicy` los revisan antes de encolar, en la misma salida durable, y el motor ofrece el redactado sólo con un perfil `QualifiedToDraft`.
- **Calificado el 2026-11-12:** el perfil `gpt-6.1-sol-candidate-1@2` pasó con el modelo real los casos del punto 8 y el resto del menú del agente ([evidencia](../guides/configurar-ia.md#evidencia-para-habilitar-perfiles)). Cada instalación lo declara con `QualifiedToDraft` para que el asistente redacte.
- **La regla de [WhatsApp](../features/whatsapp.md) cambió el 2026-11-12:** «no se envía texto libre del modelo» pasó a «solo texto redactado con estos límites, o fijo».
- **Respuestas de texto y ofrecimientos van por separado:** las respuestas tienen su propio tope por conversación y día, en los límites, y no consumen el cupo de ofrecimientos.
- **El riesgo que queda** es que una respuesta correcta en forma tenga un error de contenido. Lo acotan las fuentes cerradas, la derivación ante la duda, la calificación y que el negocio vea cada respuesta con su «por qué».

## Alternativas descartadas

- **Solo textos exactos:** es más seguro, pero no responde con sentido a mensajes que el negocio no previó. Queda como opción por negocio.
- **Configurar el contexto en el panel del proveedor de IA:** no ahorra tokens, porque el proveedor lo vuelve a mandar en cada llamada. Además ata la configuración a un proveedor y a una cuenta, y no se puede editar, versionar ni probar desde la app.
- **Texto libre sin validación del servidor:** contradice ADR 0020, donde el modelo propone y el sistema valida.

## Enmiendas

**Enmienda (2026-12-28, decisión del titular en AB-352): responder sin caso y derivar sólo si corresponde.** Cambia tres reglas de la decisión; las fuentes, la forma, el contenido y la trazabilidad siguen igual.

- **Cuándo redacta:** además de un caso configurado, cuando ninguno encaja: una pregunta del negocio con sus hechos confirmados, un saludo, un «gracias» o un «no sé». Si el negocio apagó «Responder con la información del negocio», salen textos fijos del servidor.
- **Punto 4, si no sabe:** lo dice y cuenta en qué puede ayudar, sin inventar ni derivar. Pasa a una persona si ella lo pide, o por un caso o un tema bloqueado que derivan, siempre que Límites lo permita.
- **Punto 5, si no pasa la revisión:** la respuesta no sale y el asistente pide más detalle. Deriva, si Límites lo permite, sólo cuando algo de la respuesta ya iba a una persona, o si es una consulta de datos o un pedido a Soporte. El tope diario de respuestas sigue derivando.

Las capacidades que se ofrecen son `whatsapp.reply@2` y `whatsapp.draft-reply@2`; las primeras quedan para cerrar los turnos sellados con ellas. El detalle está en [WhatsApp](../features/whatsapp.md#casos-del-asistente--2026-11-11).
