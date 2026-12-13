# Casos del asistente

**Estado:** decidido el 2026-10-21 (AS1-A y AS2–AS6), programado en back y front del 2026-11-11 al 2026-11-14, calificado y
probado en la prueba integral; condensado el 2026-11-26. Las reglas están en
[WhatsApp](../features/whatsapp.md#casos-del-asistente--2026-11-11), las lecturas precargadas en
[IA](../features/inteligencia-artificial.md#lecturas-precargadas-y-varias-propuestas--casos-del-asistente-2026-11-12), la
decisión en el [ADR 0021](../decisions/0021-respuestas-redactadas-por-el-asistente.md) y las pantallas en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/asistente-casos.md). Lo programado se recupera desde la
[procedencia](../history/README.md#cierre-del-2026-11-26). Acá queda lo que sigue abierto. El 2026-12-13 se sumaron las
[consultas a la base de la empresa](#consultas-a-la-base-de-la-empresa-cq-2026-12-13) (CQ), en propuesta.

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
