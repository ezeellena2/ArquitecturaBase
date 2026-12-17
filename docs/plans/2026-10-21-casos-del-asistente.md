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

### Cómo se sentiría usarlo

> **Cliente** — Hola, ¿en qué me podés ayudar?
> **Asistente** — ¡Hola! Te puedo contar sobre nuestros servicios y ayudarte a completar un formulario. ¿Qué necesitás?
> **Cliente** — Quiero hacer eso que me dijeron ayer.
> **Asistente** — ¿Te referís al formulario o a una consulta sobre los servicios?
> **Operadora** — Hola, soy Ana. Lo vimos ayer, te ayudo con la inscripción.
> **Cliente** — Gracias. ¿En qué horario atienden?

La operadora escribió en el mismo chat. Su respuesta reemplazó la que se estaba preparando para ese mensaje. El asistente puede contestar la nueva pregunta sobre horarios si tiene datos confirmados. Si Ana quiere llevar la gestión entera, elige **Tomar atención manual**. Los ejemplos son ilustrativos. Las opciones visibles y las respuestas dependen de lo que cada instalación tenga habilitado.

**Dos modos, sin un tercer modo mixto.** En Asistente pueden escribir las personas autorizadas y la IA sigue disponible. En Manual sólo se envía lo que decide el operador y se mantienen las sugerencias actuales. Volver a Asistente aplica a mensajes nuevos. Sin reenvíos de conversaciones anteriores ni temporizadores que devuelvan el control solos.

```text
Asistente activo                         [Tomar atención manual]
El asistente está preparando una respuesta.
[Escribí una respuesta…                              ] [Enviar]
Si enviás primero, el asistente espera el próximo mensaje.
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
| Operador envía texto mientras la IA prepara una respuesta | Coordinar una sola contestación para ese turno y conservar la autoría real. | Sin cambio |
| Operador elige tomar o devolver la atención | Usar el cambio de modo explícito y registrar quién lo hizo. | El elegido |

**Límites de la propuesta.** Una aclaración por asunto pendiente, no una por cada reformulación. No repetir una oferta de ayuda ante «gracias», ni interpretar un «sí» aislado como aceptación sin una oferta vigente y vinculada. Cerrar esa oferta al cambiar de asunto, al intervenir el operador, al vencer la ventana o al cambiar de modo. Una alerta para revisión no equivale a atención manual. Un pedido de persona tiene prioridad sobre un saludo. Los casos explícitos y las restricciones configuradas se respetan. No inventar precios, horarios, compromisos ni capacidades. La charla social no autoriza consultas de datos privados ni escrituras.

**Qué configura el negocio.** Mantener perfil, tono, información confirmada, casos especiales, permisos y límites. Proponer al crear el agente una bienvenida y una aclaración útiles por defecto. Las instalaciones con agente guardado conservan sus reglas hasta que el responsable pruebe y guarde el nuevo comportamiento. Mostrar en «Probar» el efecto de «Cualquier otra cosa» y cómo cambiarlo. Conservar la opción de derivar directamente si el negocio la eligió y la conducta vigente sin agente. No crear reglas particulares por cliente.

### Fases de implementación

Usar @executing-plans al ejecutar. Las rutas del módulo se indican desde `src/ArquitecturaBase.Application/Modules/WhatsApp/` salvo que se indique otra raíz. Los unitarios indicados como `Servicios` viven en `tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/Services/`. El front se indica desde `../ArquitecturaBaseFront/src/features/whatsapp/`. Antes de cada fase, leer los AGENTS del área, [WhatsApp](../features/whatsapp.md), [IA](../features/inteligencia-artificial.md) y [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md). Cada fase empieza con su prueba en rojo y se revisa por separado.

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

**Contrato propuesto para el texto con Asistente.** Al empezar un borrador, conservar `ModeRevision`, `LastInboundSequence` y la referencia a la última salida de conversación vista (puede no haber ninguna). La revisión de modo sola no detecta que ya contestó otra persona. Para una operación nueva, comparar los tres valores con el estado actual bajo el mismo bloqueo. Si alguno cambió, devolver 409, mostrar la novedad y dejar que el operador revalide el borrador. Un reintento idéntico recupera su recibo antes de comparar el estado actual. No actualizar el contexto del borrador silenciosamente al recibir un aviso.

La marca de intervención cubre sólo las entradas conversacionales que el operador vio al confirmar, hasta la secuencia indicada. No pausar ni reanudar una carga conversacional por enviar un texto. En una respuesta de varias partes, si alguna ya está reservada, tratar al grupo como envío iniciado. No interrumpirlo a mitad de camino. El permiso de enviar texto no otorga el de configurar el asistente.

- [ ] En Servicios, agregar a `WhatsAppChatServiceTests.cs` y `WhatsAppChatModeServiceTests.cs` pruebas de texto con Asistente, modo sin cambios, permisos revocados, ventana cerrada, repetición del mismo pedido y pantalla desactualizada. Ejecutarlas y verificar que hoy el texto falla con `ManualRequired`.
- [ ] Revisar `Models/WhatsAppChatResponse.cs`, `Validation/SendWhatsAppTextRequestValidator.cs`, `src/ArquitecturaBase.Api/Modules/WhatsApp/Contracts/WhatsAppChatHttpRequests.cs` y `Controllers/WhatsAppChatsController.cs` en ese módulo de Api. Mantener el envío existente. En Asistente incluir la revisión y el mensaje al que se contesta, junto con el identificador de pedido. Un contrato anterior sin ese contexto conserva el comportamiento anterior. Actualizar OpenAPI, ejemplos y DTO del front.
- [ ] En `Services/WhatsAppChatService.cs`, revalidar bajo el bloqueo del contacto la última entrada relevante, la revisión, el permiso y el estado de salida. Guardar en una transacción el texto, la autoría, la intervención para ese turno y el aviso de salida. Usar la deduplicación actual por pedido y comprobar que la misma clave no se reutilice para otro destino, texto o turno. El cambio de modo sigue en `Services/WhatsAppChatModeService.cs`.
- [ ] Usar como referencia `src/ArquitecturaBase.Domain/Modules/WhatsApp/WhatsAppContact.cs` y `WhatsAppOutgoingMessage.cs` en esa carpeta. Conservar la secuencia atendida por la persona para descartar respuestas tardías del mismo grupo de entradas, incluso tras reiniciar. No incrementar la revisión de modo por enviar un texto. Si se requieren columnas, mapearlas en `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Configurations/` y seguir la [guía de migración](../guides/migracion.md).
- [ ] En `Services/WhatsAppAssistantDispatchService.cs`, `Services/WhatsAppAssistantAutomaticPolicy.cs` y `Services/WhatsAppOutgoingSendGuard.cs` comprobar la intervención al iniciar, al aplicar el resultado y antes de reservar el envío. Respetar los mismos permisos de `Services/WhatsAppManualSendGuard.cs`. La excepción sólo alcanza texto humano. Mantener las reglas de plantillas, archivos, botones, sugerencias y formularios. No cancelar capturas, comprobantes ni escrituras de negocio ya aceptadas.
- [ ] Agregar pruebas de integración en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/WhatsAppChatInterventionTests.cs` con dos hosts y barreras explícitas. Probar todos los casos de concurrencia de abajo, repetir unitarios e integración y revisar el diff. Commit sugerido `feat(whatsapp): coordinar la respuesta humana con el turno automático`.

| Qué ocurre al intentar enviar | Resultado exigido |
|---|---|
| La IA sigue pensando o su salida aún se puede cancelar | Gana el primer envío humano confirmado en la transacción. El resultado tardío queda descartado y auditable. |
| La IA ya reservó el envío, lo envió o hay incertidumbre sobre Meta | No prometer cancelación. Bloquear el envío en competencia, actualizar el hilo y conservar el borrador. Permitir un complemento explícito cuando se conozca el resultado. |
| Dos operadores responden al mismo turno o llega otra entrada antes de confirmar | Aun si la primera salida ya fue aceptada por Meta, el segundo intento con contexto viejo recibe 409 y conserva el texto. Tras actualizar, revisar y confirmar el complemento con un identificador nuevo, se acepta una sola vez. |
| El operador falla al enviar o se pierde el acuse | Mostrar el estado y recuperar por el mismo identificador. No liberar una segunda respuesta automática ni repetir un envío incierto. |
| Llega un mensaje nuevo después de la intervención | Puede responder la IA si sigue en Asistente. El mensaje humano forma parte del contexto siguiente. |
| Se toma Manual mientras hay trabajo en curso | Invalidar los resultados automáticos anteriores mediante la revisión existente. Nunca publicar una respuesta tardía al devolver Asistente. |

#### 4. Mostrarlo de forma clara en el chat

- [ ] Dibujar la composición anterior en escritorio y móvil según la [guía visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md). Incluir el caso en que el cliente escribe mientras el operador redacta y los estados de envío incierto.
- [ ] Escribir primero los casos que fallan en `lib/replyAvailability.test.ts`, `hooks/useChatThreadActions.test.tsx` y `pages/WhatsAppChatPage.test.tsx`. Conservar permisos, ventana, borrador y foco de teclado en ambos modos. Una sesión antigua no puede enviar sobre otro turno.
- [ ] Separar la disponibilidad del texto humano de las demás acciones en `lib/replyAvailability.ts`. Revisar `api/chat.ts`, `components/ChatComposer.tsx`, `components/ChatThread.tsx` y `hooks/useChatThreadActions.ts`. El botón Enviar no invoca el cambio de modo. Mostrar «El asistente ya respondió. Revisá tu mensaje antes de enviarlo» cuando corresponda. Refrescar por los avisos existentes sin consultar periódicamente.
- [ ] Ejecutar pruebas y escenas afectadas en ambos idiomas. Registrar por separado los cambios del front. Commit sugerido `feat(whatsapp): escribir con el asistente activo`.

### Verificación y salida

Desde backend, ejemplo de prueba individual para repetir por cada clase afectada, seguido de las comprobaciones de cierre.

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

- [ ] Build sin advertencias, suites y escenas afectadas en verde. Verificar recuperación y reposo con la [medición estricta](../guides/mensajeria-rabbitmq.md). Ningún temporizador de consulta para descubrir si escribió el operador o si terminó la IA.
- [ ] Probar en dev con datos ficticios, dos sesiones y un teléfono autorizado. Comparar hora de entrada, decisión, envío y entrega, respuestas duplicadas, aclaraciones útiles, derivaciones por motivo y errores de sugerencias manuales. No guardar cuerpos ni teléfonos en métricas.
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

**Prioridad del 16/12.** Empezar por el [piloto SQL MCP Server](#piloto-sql-mcp-server). El diseño de lecturas definidas de esta sección conserva la alternativa original.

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
- **WhatsApp, después y sólo con los datos del propio contacto.** El sistema pone la clave que filtra, por ejemplo el CUIT
  de la cuenta vinculada; nunca la elige el modelo. Necesita su propio ADR y va con la [etapa de agentes](#tercera-etapa-agentes),
  porque depende de saber qué tipo de contacto escribe.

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

[Especificación](../specs/2026-12-16-sql-mcp-server.md) · [Ficha](../features/sql-mcp-server.md) · [ADR propuesto](../decisions/0052-piloto-sql-mcp-server.md) · [Receta](../guides/probar-sql-mcp-server.md) · [Evidencia](../reviews/2026-12-16-prueba-sql-mcp.md)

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
