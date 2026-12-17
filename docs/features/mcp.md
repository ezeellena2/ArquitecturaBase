# Conexiones MCP

**Administración › Configuración › Conexiones MCP** registra servidores Streamable HTTP y gobierna qué herramientas de
lectura puede usar el asistente de Inicio. El módulo se habilita con `Modules:Mcp:Enabled`. La presentación publica
`mcp` al habilitarlo. `mcp.read` permite ver las conexiones y sus herramientas. `mcp.manage` incluye ese permiso y
permite administrarlas.

## Conexiones y herramientas

Cada conexión tiene una dirección HTTPS pública, autenticación opcional y estado. Guardá el secreto en su campo
correspondiente. La dirección se muestra en la lista y admite el endpoint sin una consulta ni credenciales embebidas.
Al cambiar el endpoint o el tipo de autenticación de una conexión con clave, la Api pide la credencial de ese destino.
Pausar la conexión deja sus herramientas fuera del asistente y conserva su configuración.

**Descubrir herramientas** abre una sesión, lista el catálogo y guarda el resultado de la comprobación. Las nuevas
quedan apagadas. Si una herramienta tiene un esquema que el cliente no puede validar, figura como incompatible.
Las indicaciones de escritura del servidor bloquean la habilitación. El administrador revisa la
descripción, el esquema y el permiso antes de habilitar. Guardar usa la revisión del registro. Habilitar también
verifica el sello del esquema mostrado.

El cliente negocia las versiones `2025-11-25`, `2025-06-18` y `2025-03-26`. Admite texto, booleanos, enteros,
números, opciones escalares, objetos con campos declarados y listas con elementos tipados. Conserva `minimum`,
`maximum`, `minItems` y `maxItems`. Valida hasta cinco niveles debajo de la raíz, 24 campos por objeto y 64 elementos
por lista como máximo. La aprobación muestra los límites efectivos. Una lista sin tipo de elemento, un objeto
abierto, una referencia o una restricción no admitida impiden aprobar esa herramienta. Para revisar las que
antes figuraban como incompatibles, volvé a descubrir el catálogo.

El permiso requerido, la descripción aprobada y los parámetros normalizados forman el contrato de cada herramienta.
El asistente ofrece sólo las herramientas habilitadas para la cuenta en una conexión activa. Compara el sello actual
con lo que el servidor devuelve en la sesión del turno y consulta de nuevo el permiso justo antes de llamar.
Si cambió el sello, registra **Requiere revisión** y bloquea la llamada.
El resultado se trata como dato externo, sin autoridad para una operación de escritura. Dentro de un turno, las
herramientas externas y las lecturas internas sensibles se excluyen mutuamente según la que se usó primero. Las
herramientas externas se usan en una sola tanda por turno: después de ver un resultado, el asistente no llama a otra,
de esa conexión ni de otra, así un resultado no puede mandar datos ni la pregunta a otro servidor. Con Anthropic y
OpenAI, que piden una sola herramienta por respuesta, eso es una única llamada MCP por turno, sólo como primera acción
y sin reintento (un timeout la deja no disponible): el asistente no puede encadenar una búsqueda con su detalle ni
paginar. Varias llamadas en la misma tanda sólo se dan con Gemini o Chat Completions
([ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md#enmiendas)).

## Configuración y prueba local

- Al abrir una conexión, el cliente resuelve el nombre una vez y comprueba todas las direcciones. Si alguna está
  bloqueada, rechaza el destino completo. Si falla el socket de una dirección pública, intenta la siguiente de esa
  lista dentro del mismo plazo. El cliente no repite el pedido HTTP ni la operación MCP.
- `Mcp:MaxEnabledTools` admite de 1 a 4, con 4 por defecto. Cuenta las herramientas habilitadas en la instalación.
  Al bajar el tope, Inicio deja de ofrecerlas mientras la cantidad habilitada supere el nuevo máximo.
- `Mcp:TimeoutSeconds` admite de 5 a 15, con 10 por defecto. El transporte lee hasta 256 KB por respuesta
  y comparte ese presupuesto entre las páginas del catálogo. El descubrimiento admite hasta ocho páginas y
  128 herramientas por conexión.
- `Mcp:SecretProtection` lleva un `InstallationId`, `ActiveKeyId` y `Keys:<ActiveKeyId>` de 32 bytes aleatorios en
  Base64. El provisionador crea el anillo al habilitar el módulo y conserva la clave activa en las siguientes corridas.
- La calificación local usa `harnesses/assistant-qualification/run.ps1 -CaseSet mcp-read -Mock` con un servidor simulado.

[ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md) ·
[Lienzo aprobado](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md).
