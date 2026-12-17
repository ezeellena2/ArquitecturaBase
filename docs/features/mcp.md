# Conexiones MCP

**Administración › Configuración › Conexiones MCP** registra servidores Streamable HTTP y gobierna qué herramientas de
lectura puede usar el asistente de Inicio. El módulo se habilita con `Modules:Mcp:Enabled`. La presentación publica
`mcp` al habilitarlo. `mcp.read` permite ver las conexiones y sus herramientas. `mcp.manage` incluye ese permiso y
permite administrarlas.

## Dos recursos publicados para Claude

La publicación requiere `Modules:Mcp:Enabled`, el origen HTTPS de la instalación en `Authentication:Issuer` y habilitar individualmente las lecturas. Por defecto no se publica ninguna. La instalación aporta su marca, su base de usuarios y sus propios permisos. Estas rutas reciben pedidos directos del consumidor externo y funcionan sin un proveedor de IA activo.

| Recurso | Ruta en el origen público | ID de cliente público | Alcance |
|---|---|---|---|
| ArquitecturaBase | `/mcp/arquitecturabase` | `claude-arquitecturabase` | `arquitecturabase.read` |
| Gestión | `/mcp/gestion` | `claude-gestion` | `gestion.read` |

El [ingreso delegado](identidad.md#clientes-delegados-con-una-audiencia) usa Authorization Code con PKCE S256. Al iniciar la autorización, `resource` identifica la URL HTTPS exacta de una fila y el alcance se puede acompañar de `offline_access` para renovación. El cliente del front conserva su propio ingreso. Cada POST sin token válido devuelve 401 con la dirección de sus metadatos en `WWW-Authenticate`. Un token que sigue vigente pero sin permisos suficientes recibe 403. El servidor usa Streamable HTTP sin sesión persistente con el consumidor y negocia `2025-11-25`, `2025-06-18` o `2025-03-26`.

### Habilitar una lectura

Configuración de ejemplo para una instalación de prueba. Reemplazá el permiso y los nombres de gestión por los de la proyección aprobada. El permiso del ejemplo sirve solo para datos ficticios.

```json
{
  "Mcp": {
    "Published": {
      "UserSummary": true,
      "Management": [
        { "Name": "products", "Entity": "Products", "Columns": ["Name"], "Permission": "users.read" }
      ]
    }
  }
}
```

- `UserSummary` ofrece `user_summary` con `users.read` y devuelve cantidades de cuentas activas e inactivas.
- Gestión consulta únicamente [DAB privado](../deploy/sql-mcp.md) en la misma réplica. Usá entidades que garanticen las filas autorizadas para todas las personas con ese permiso. Si hace falta filtrar filas por titular, dejá esa proyección apagada. La cuenta SQL requiere solo lectura. La identidad de Claude y los encabezados entrantes terminan en la API.
- Se admiten hasta 128 definiciones y 24 columnas por definición. Los nombres de entidad y columna aceptan letras ASCII, números y guion bajo. Los nombres duplicados sin distinguir mayúsculas y las proyecciones inválidas quedan afuera. El consumidor aporta un objeto vacío. La respuesta contiene hasta diez filas con valores escalares y `hasMore`. El consumidor no elige SQL, entidad, campos, filtros ni rol.

### Configurar el cliente

Seguí la [guía de conectores remotos de Claude](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp). Para cada recurso agregá la URL pública completa, elegí usar tu propio cliente OAuth e ingresá el ID de la fila, sin secreto. El callback fijo es `https://claude.ai/api/mcp/auth_callback`. Comprobá el dominio, la cuenta y el recurso antes de autorizar cada conexión. Si la organización restringe conectores, verificá ambas direcciones con su administrador. La compatibilidad real en cada instalación queda sujeta a una prueba desde Claude.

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
