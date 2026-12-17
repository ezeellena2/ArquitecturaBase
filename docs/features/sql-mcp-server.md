# Consultas a SQL Server desde el asistente

**Piloto experimental de Inicio, apagado por defecto.** El asistente puede contar registros de una única tabla publicada en una instalación. Permite el total o una igualdad por código entero. En una conversación nueva sin adjuntos preguntá «¿Cuántos clientes tenemos en la zona 3?», si la fuente expone esa dimensión. Revisá la evidencia de la respuesta y el filtro aplicado. [Bases externas](bases-externas.md) verifica la conexión. [Conexiones MCP](mcp.md) gobierna servidores remotos por separado.

## Activación para pruebas

1. Desplegá con la oferta apagada hasta que todas las réplicas reconozcan `external.count@1`. Usá la imagen de la API que incluye DAB 2.1.7 y una conexión habilitada de solo lectura por túnel con certificado fijo. En **Bases externas** pulsá **Probar conexión**. Si la última prueba exitosa cumplió 24 horas, repetila.
2. Publicá en la configuración de esa instalación `ExternalDatabases:SqlMcp` con `ConnectionId` de la conexión existente, `Schema`, `Table`, `Key` de la clave primaria simple, `Label`, `Description` y `Filters` como mapa de nombre lógico a columna física. Por ejemplo, `Filters:Zona = RegionId`. Los identificadores SQL solo admiten letras ASCII, números y guion bajo y empiezan por una letra. Se verifican los tipos enteros o numéricos sin decimales. Usá una descripción de 10 a 300 caracteres, sin datos personales, con la semántica de cada filtro y cuándo omitir ambos parámetros. No copies credenciales en la configuración.
3. Aprobá el acceso a conteos sobre todas las filas, incluido el envío al proveedor del filtro y el resultado. Activá `Enabled` en una segunda revisión. Se requieren `ai.assistant.use` y `externaldatabases.count`. Administrar conexiones no incluye ese permiso. El piloto comparte el cupo de herramientas externas. Puede ejecutar una sola lectura simultánea por proceso con un plazo máximo de 25 segundos. Una lectura fallida queda sin cifra.
4. Para retirar la fuente, pausá la conexión o desactivá `Enabled`. La API coteja vigencia, permisos y revisión después de ejecutar. La fuente queda excluida de WhatsApp y de conversaciones con adjuntos. Para comprobar el contrato sin usar información comercial, seguí el [laboratorio ficticio](../../harnesses/sql-mcp/README.md).

## Alcance y criterios de evaluación

Un empleado autorizado pregunta en Inicio «¿Cuántos clientes hay en la zona 3?». El administrador eligió la fuente y las columnas una vez. El modelo propone una operación de lectura. El servidor verifica la autorización y DAB ejecuta la consulta. La respuesta debe identificar la fuente, el filtro y cualquier límite que afecte la interpretación.

| Si la persona pide… | Resultado esperado en la primera versión propuesta |
|---|---|
| Un conteo con un filtro explícito en una entidad autorizada | Cantidad que coincide con SQL, incluidos resultados de cero. |
| Clientes activos sin definición de activo | Pedir el criterio. Mostrar un conteo por código solo si se identifica como tal. |
| Un período relativo sin fecha de referencia confiable | Pedir fechas exactas. Nunca usar la fecha máxima de los datos como reloj. |
| Ventas con más de una moneda o varios tipos de comprobante | Pedir la definición que falta. No sumar importes incompatibles. |
| Un cruce, un complemento de dos conjuntos o una lista que excede el alcance | Explicar el límite. Una muestra o una página no cubren el universo. |
| Una fuente deshabilitada o un dato fuera del permiso | Denegar la lectura sin revelar el dato ni el esquema restringido. |

## Administración visual propuesta para una etapa posterior

En Bases externas, el administrador selecciona las tablas o vistas y los campos de una conexión verificada. Ve qué información recibirá el proveedor de IA, asigna un permiso de lectura efectivo y publica una revisión. Una columna nueva queda excluida hasta que la apruebe. Las vistas comerciales requieren validación con el responsable del sistema de origen. El acceso a todas las filas publicadas debe ser aceptable para el permiso elegido.

La prueba con varias llamadas y datos de movimientos se usa para medir límites. El primer corte de Inicio se restringe a conteos sobre una fuente aprobada. El [plan](../plans/2026-10-21-casos-del-asistente.md#piloto-sql-mcp-server) indica qué hace falta para avanzar.

[Prueba manual](../guides/probar-sql-mcp-server.md) · [Especificación](../specs/2026-12-16-sql-mcp-server.md) · [Resultados](../reviews/2026-12-16-prueba-sql-mcp.md)
