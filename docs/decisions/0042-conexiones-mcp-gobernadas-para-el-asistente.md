# ADR 0042: conexiones MCP gobernadas para el asistente de Inicio

## Estado

**Aceptada**, 2026-12-07, por el titular, con los ajustes de la revisión de ese día. Rige desde la Etapa 4 del
[plan de módulos por instalación](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#7-etapa-4--especificación-técnica-y-lienzo-3-modulesmcp-mcp-1-consultas-en-inicio)
(`MCP-1`). Su pantalla es el tablero MC, con ruta hija ([registrado en el front](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md)).

Enmienda el [ADR 0017](0017-inicio-asistente-y-operaciones-durables.md) y el [0020](0020-motor-unico-de-ia-con-capacidades.md),
que dejaban afuera el MCP externo. Sigue el [0014](0014-credenciales-de-ia-fuera-de-la-base.md) para las credenciales.

## Contexto

Una instalación quiere que el asistente de Inicio consulte en vivo servidores `MCP Streamable HTTP` de terceros. Los ADR
0017 y 0020 los dejaron afuera por tres riesgos:
- herramientas que nadie gobierna;
- prompt injection desde las descripciones remotas;
- datos internos que salen en los argumentos.

La especificación de MCP dice lo mismo: el nombre, la descripción y las `annotations` que manda un servidor son pistas no
confiables.

## Decisión

1. **Módulo opcional `Mcp`** (`Modules/Mcp` en cada capa, interruptor del [0040](0040-modulos-habilitados-por-instalacion.md),
   apagado por defecto).
   - Registra servidores por HTTPS. La credencial (Bearer o un encabezado) se cifra con `Mcp:SecretProtection`.
   - Permisos: `mcp.read` y `mcp.manage`, que incluye al primero.
   - No referencia al módulo de IA ni el de IA a él (`ModuleBoundaryTests`). Entra al asistente sólo como
     `IAssistantCapabilitySource`, como Formularios y Soporte.
2. **Descubrir a pedido, habilitar a mano.**
   - «Descubrir herramientas» hace `initialize` y `tools/list`.
   - Guarda cada herramienta apagada, con un `SchemaSha256` calculado sobre la forma canónica de sus parámetros.
   - Una herramienta compatible usa parámetros escalares, listas tipadas u objetos con campos declarados que el cliente puede validar.
   - Queda fuera la herramienta con esquema inválido o restricciones no admitidas y la que se declara de escritura
     (`readOnlyHint: false` o `destructiveHint: true`). Esa pista se respeta porque restringe; que diga «sólo leo» no
     prueba nada.
3. **Lo que lee el modelo lo escribió el administrador.** Para habilitar una herramienta, el administrador elige el
   permiso requerido, del catálogo activo, y aprueba la descripción para el asistente, de 10 a 300 caracteres.
   - La pantalla la prellena con la del servidor como punto de partida.
   - El modelo recibe sólo la descripción aprobada y el esquema canónico de parámetros, nunca el texto de
     `tools/list`.
4. **Un esquema que cambió no se ejecuta.** Antes de invocar, el turno compara el `SchemaSha256` aprobado con el
   `tools/list` de su propia sesión MCP: una lectura por turno, no un sondeo.
   - Si cambió, no invoca, y la herramienta queda en «Requiere revisión» hasta que un administrador apruebe el esquema
     nuevo.
   - Volver a descubrir marca lo mismo.
5. **Tope de herramientas por instalación.** El máximo de herramientas habilitadas es un valor de Configuración, con un
   límite técnico en el código (4 por defecto), para no degradar la elección de herramientas del modelo.
6. **El resultado es un dato externo no confiable.**
   - `mcp.tool@1` se ofrece sólo en Inicio, nunca por WhatsApp.
   - Su salida va truncada y saneada.
   - No autoriza ni prellena propuestas de escritura.
   - **Lectura interna sensible:** cada capacidad declara en su definición si lee datos internos sensibles. Dentro de un
     mismo turno, una capacidad MCP y una de esas lecturas se excluyen en los dos sentidos: lo primero que se usa saca a
     lo otro del turno.
   - **Una sola tanda externa por turno** ([enmienda del 2026-12-13](#enmiendas)): después de ver un resultado externo,
     el modelo ya no recibe ninguna herramienta MCP, de esa conexión ni de otra, y el motor rechaza la llamada.
7. **Transporte cerrado.**
   - Sólo `https://` y `AllowAutoRedirect = false`.
   - Un `ConnectCallback` resuelve el DNS una vez por conexión y rechaza: loopback, privadas (`10/8`, `172.16/12`,
     `192.168/16`), `100.64/10`, `0.0.0.0/8`, link-local e IMDS (`169.254/16`, `fe80::/10`), `fc00::/7`, multicast,
     reservadas y las IPv4 escritas como IPv6.
   - Tiempo límite por invocación de 5 a 15 s; lee hasta 256 KB.
   - El cliente usa el SDK oficial de MCP para .NET si cumple estas reglas con un `HttpClient` propio. Si no, uno
     propio que soporte JSON y SSE y `Mcp-Session-Id`. Se decide al empezar la etapa.

   MCP-1 usa el cliente acotado de Streamable HTTP con `initialize` para 2025-11-25, 2025-06-18 y 2025-03-26. El intercambio
   de las respuestas de POST admite JSON y SSE. La línea moderna del SDK también admite el protocolo 2026-07-28,
   cuya negociación y sesiones son distintas. El cliente acotado conserva el contrato de esta etapa y verifica el
   límite de lectura antes de entregar el resultado. [Transporte MCP 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports).

## Consecuencias

- **Arnés:** `harnesses/assistant-qualification` suma un servidor MCP de prueba y casos de selección, de esquema
  alterado y de instrucciones inyectadas en un resultado.
- **Dependencias entre módulos:** el permiso por defecto se elige del catálogo en la pantalla; el módulo no nombra
  permisos de otro módulo.
- **Fuera de `MCP-1`:** escrituras, OAuth y WhatsApp. Cada uno necesita su ADR.
- **El costo de una herramienta:** cada invocación es una llamada HTTP a un tercero que el administrador eligió, sin
  reintentos automáticos.

## Alternativas descartadas

- **Conectar el modelo directo al servidor o exponer todo lo descubierto:** le pasa al modelo texto no confiable y
  satura las herramientas.
- **Detectar el cambio de esquema sólo al volver a descubrir:** una herramienta cambiada se seguiría ejecutando hasta
  que alguien mire.
- **Un tope fijo en el código:** es una regla de negocio y va a Configuración.
- **Una casilla «Apruebo el esquema» en el diálogo:** habilitar ya aprueba el esquema que se ve.
- **Ofrecerlo en WhatsApp o con escrituras en la primera etapa:** amplía el riesgo a interlocutores externos y a efectos
  sin confirmación.

## Enmiendas

**17/12/2026 · Esquemas compuestos.** Los catálogos de distintos proveedores necesitan listas, filtros anidados y
límites numéricos. El cliente los interpreta por su estructura, sin excepciones por nombre. La revisión, el sello y
la normalización de argumentos usan los mismos [tipos y límites](../features/mcp.md). Un cambio de contrato dentro
de un objeto o lista también exige revisión. Se conserva el sello de los esquemas escalares ya aprobados.

**Enmienda (2026-12-13, M11 de la [revisión integral del 12/12](../reviews/2026-12-12-claude-revision-integral.md),
AB-339): una sola tanda externa por turno.** El punto 6 separaba lo externo de lo interno sensible, pero dos llamadas
externas convivían en un turno, aun de conexiones distintas. Un resultado con instrucciones del servidor A podía hacer
que el modelo mandara datos de A, o la pregunta, como argumentos a una herramienta de B, o que llamara a una que
escribe (`readOnlyHint` es sólo una pista).
- **Regla:** las herramientas MCP se usan en una sola tanda del turno. Después de ver un resultado externo, el pedido
  siguiente ya no las ofrece, de esa conexión ni de otra, y una llamada a una que no se ofreció es `ToolRejected`.
- **Las llamadas de una misma tanda corren todas:** el modelo las pide juntas, antes de ver ningún resultado, así que
  ninguna lleva datos de otra.
- **Consecuencia con Anthropic y OpenAI:** Anthropic manda `disable_parallel_tool_use = true`
  (`AnthropicConversationClient.cs`) y OpenAI `parallel_tool_calls = false` (`OpenAiConversationClient.cs`), así que con
  esos dos proveedores una tanda trae una sola llamada. El asistente hace entonces una única llamada MCP por turno, y ya
  no puede encadenar (buscar y después pedir el detalle) ni paginar:
  - sólo como primera acción, porque una lectura interna (todas son sensibles) o una propuesta antes saca las externas;
  - sin reintento: un timeout deja el resultado `unavailable` y cierra lo externo del turno.
- **Varias llamadas en la misma tanda**, como en la prueba de dos conexiones, sólo se dan con Gemini o con Chat
  Completions, que no limitan las llamadas en paralelo.
- **Se descartó un ámbito externo por conexión:** el motor no sabe de qué conexión es cada oferta. Habría que sellar la
  conexión en el turno (un valor nuevo del sello, que se escribe un despliegue después del que lo lee) y recordarla en
  cada observación. Además, seguiría dejando que un resultado dirigiera otra llamada al mismo servidor.
- **Prueba:** `AiAssistantExecutionServiceTests`, con dos conexiones: después de leer de A, ni A ni B se ofrecen y una
  llamada a cualquiera de las dos queda rechazada; las dos pedidas en la misma tanda corren.
