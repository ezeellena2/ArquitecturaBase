# ADR 0046: Proveedor y modelo de texto elegidos por cada instalación, sin calificación previa por modelo

## Estado

**Aceptada**, 2026-12-12, por pedido del titular («Cada cliente debe poder elegir desde Configuración → IA el proveedor y el modelo que quiera usar»). Rige desde el corte P4 de [Proveedores y modelos elegidos por cada instalación](../plans/2026-10-04-panel-conversaciones-inicio.md#proveedores-y-modelos-elegidos-por-cada-instalación--2026-12-12). **Enmienda el [ADR 0021](0021-respuestas-redactadas-por-el-asistente.md)**: reemplaza su punto 8 (calificación del redactado por perfil). Lo demás del 0021 y del [0020](0020-motor-unico-de-ia-con-capacidades.md) sigue vigente. **Enmendada el 2026-12-28 (AB-352)** en su punto 6 ([enmienda](#enmiendas)).

## Contexto

El asistente de Inicio y el agente de WhatsApp usan el motor común. Hasta ahora el modelo de texto sólo se usaba si la instalación declaraba en su configuración un perfil (`ArtificialIntelligence:Assistant:ModelProfiles`) con ese proveedor y ese identificador exactos, y el redactado de WhatsApp exigía además `QualifiedToDraft`, que se ponía después de pasar el arnés de calificación con el modelo real. Cada modelo nuevo pedía una variable en Azure, una corrida técnica y una publicación. Sólo había dos proveedores (OpenAI y Anthropic).

El titular quiere que cada empresa elija el proveedor, use su propia clave, lea los modelos que su cuenta ve y elija cualquiera, también uno que el proveedor sume mañana, sin que nosotros intervengamos.

## Decisión

1. **La conexión guardada es la autoridad.** Proveedor, identificador del modelo, destino (región o URL, según el proveedor) y clave cifrada se guardan por instalación en `AiConnections`, con su revisión. No hay lista de modelos ni perfiles por modelo en variables. Cualquier identificador con forma válida se puede guardar e intentar usar.
2. **Proveedores iniciales:** OpenAI (Responses), Anthropic (Messages), Google Gemini API (`generateContent`), DeepSeek y Alibaba Cloud Model Studio (Chat Completions de cada uno) y un **servicio compatible con la API de OpenAI** (Chat Completions) con URL HTTPS propia. Cada uno tiene su adaptador; compartir el formato no acredita compatibilidad, y lo no verificado con la API real se registra como tal.
3. **La clave va sólo a su destino.** La clave se cifra con el proveedor y, cuando lo hay, con el destino en los datos asociados: descifrarla para otro proveedor o para otra URL falla. Cambiar de proveedor o de destino exige ingresar una clave nueva. La URL del servicio compatible tiene que ser HTTPS y pública: se valida al guardar y en cada conexión (DNS, sin loopback, link-local ni rangos privados, conectando a la dirección validada), y no se siguen redirecciones.
4. **Sin calificación previa.** El turno sella un **perfil técnico neutral** (`connection@1`): adaptador, proveedor, modelo y revisión de la conexión, con las capacidades (herramientas y salida estructurada) como **desconocidas** salvo que la prueba de esa misma revisión las haya observado. El motor revalida el sello contra la conexión antes de cada paso, como hasta ahora: si cambió la revisión, el turno termina con «La conexión cambió», sin seguir con otra clave ni otro modelo.
5. **Prueba voluntaria.** Desde Configuración → IA se puede probar la conexión guardada con datos ficticios: una llamada con una herramienta simulada y otra que devuelve su resultado y pide una respuesta estructurada. Avisa antes que consulta al proveedor y puede consumir saldo. Se guarda con su identificador de pedido, su estado (pendiente, aprobada, fallida o incierta) y la revisión; un cambio de la conexión la deja de mostrar. Nunca se repite sola, no manda WhatsApp ni toca datos del negocio. Informa lo observado: no es un permiso ni una garantía.
6. **El redactado de WhatsApp ya no exige `QualifiedToDraft`.** `whatsapp.draft-reply@1` se ofrece con cualquier modelo elegido. Lo que protege sigue siendo del servidor: las fuentes cerradas, `WhatsAppDraftedReplyPolicy` antes de encolar (largo, idioma, enlaces y datos de contacto), la derivación ante la duda, los topes y que el negocio puede apagar «Responder con la información del negocio». Una salida del modelo nunca ejecuta una acción por sí sola.
7. **Fallas por capacidad.** Si el modelo no admite herramientas, rechaza el pedido, devuelve un formato inválido, se queda sin saldo o sin cuota, el turno termina con el motivo y sin efectos; un resultado incierto no se repite. Audio y lectura de documentos siguen con sus perfiles técnicos de OpenAI: elegir otro proveedor apaga esas dos funciones con su motivo, sin bloquear el texto.

## Consecuencias

- `ModelProfiles` y `QualifiedToDraft` dejan de decidir algo nuevo. Se siguen leyendo un despliegue más, sólo para terminar los turnos sellados con un perfil viejo; después se retiran las variables de cada instalación (`ArtificialIntelligence__Assistant__ModelProfiles__*`). Un turno viejo sin su perfil termina como no disponible, sin efectos.
- Volver a una versión anterior: los proveedores nuevos se leen como desconocidos (I4) y la conexión queda pausada; los sellos `connection@1` no se reconocen y el turno termina como no disponible. No hay datos que se pierdan.
- La calidad del contenido depende del modelo que elige cada empresa. El riesgo de un texto correcto en forma con un error de contenido, que el 0021 acotaba también con la calificación, queda acotado por las fuentes cerradas, la validación del servidor, la derivación y que el negocio ve el «por qué» de cada respuesta. El arnés `assistant-qualification` queda como herramienta opcional para evaluar un modelo, no como requisito.
- Un proveedor nuevo es un adaptador nuevo, con sus pruebas de contrato simuladas y una prueba real con datos ficticios antes de decir que anda.

## Alternativas descartadas

- **Perfiles habilitados por nosotros en cada instalación** (propuesta del 11/12): mantiene la intervención técnica por modelo que el titular no quiere.
- **Exigir la prueba antes de usar un modelo:** es un permiso manual disfrazado y cobra al cliente por habilitar; la prueba informa, no habilita.
- **Un único adaptador Chat Completions para todos:** Anthropic y Gemini tienen protocolos propios (bloques de herramientas, firmas de pensamiento) y OpenAI ofrece Responses; forzar un solo formato pierde capacidades o falla en silencio.

## Enmiendas

**Enmienda (2026-12-28, decisión del titular en AB-352):** en el punto 6, la capacidad que se ofrece con cualquier modelo es `whatsapp.draft-reply@2`, que también redacta sin un caso, y entre lo que protege ya no está la derivación ante la duda: si no sabe, el asistente lo dice y cuenta en qué puede ayudar ([ADR 0021](0021-respuestas-redactadas-por-el-asistente.md#enmiendas)). Las demás protecciones del servidor siguen igual.
