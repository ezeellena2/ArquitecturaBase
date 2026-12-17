# Consultas a SQL Server desde el asistente

**Piloto de lectura, apagado por defecto.** La instalación publica tablas y columnas una sola vez. El modelo elige filtros y operaciones para cada mensaje. El servidor de Microsoft construye la consulta. No se habilitan SQL libre, escritura, procedimientos ni relaciones automáticas. [Bases externas](bases-externas.md) administra el túnel. [Conexiones MCP](mcp.md) gobierna los servidores remotos por separado.

## Activación

1. Desplegá la versión que reconoce `external.query@1` con la oferta apagada. Usá una conexión de solo lectura con el certificado fijado. En **Bases externas** ejecutá **Probar conexión**. La verificación dura 24 horas y debe repetirse al cambiar credencial, destino o certificado.
2. En la configuración de la instalación definí `ExternalDatabases:SqlMcp` con `ConnectionId`, `Schema`, `Label`, `Description` y `Entities`. Cada entrada de `Entities` usa el nombre de la tabla y como valor la lista de columnas separadas por comas. Incluí los campos de la clave primaria. Por ejemplo, `Entities:Products = Id,Category` y `Entities:Inventory = ProductId,WarehouseId,Quantity`. Se admiten hasta 64 tablas con 64 columnas cada una. Las tablas y columnas futuras no se publican automáticamente. No incluyas secretos ni datos personales.
3. Aprobá que las filas, los filtros y la evidencia publicada puedan llegar al proveedor de IA. Asigná `externaldatabases.query` y el permiso de uso del canal. Administrar conexiones o consultar conteos no concede este permiso. Activá `Enabled`. Para retirar la publicación desactivá esa opción o pausá la conexión.
4. Desde **Inicio** abrí una conversación sin adjuntos. Probá «¿Cuánto stock tiene el producto 12 en cada depósito?» y cotejá la evidencia con la base. Se ofrecen `describe_entities`, `read_records` y `aggregate_records`. El descubrimiento muestra los nombres publicados. Para comprobar datos se requiere una lectura o un agregado en vivo. Cada llamada puede consultar una sola tabla. El modelo puede usar el código obtenido en una lectura como filtro de otra, dentro del mismo turno y publicación. Una página tiene hasta diez filas o grupos. La aplicación indica si faltan resultados.
5. Para permitir preguntas desde WhatsApp activá también `PersonalReadsEnabled` en esa instalación. Requiere conversación automática del propio usuario vinculado y autorizado, agente con respuesta de texto exacto, sin adjuntos. El modelo selecciona una propuesta de lectura con la proyección disponible. Solo se ejecuta una consulta por respuesta y el canal entrega su resultado directamente al empleado, sin devolver filas al modelo. Usá el código del producto para evitar necesitar una segunda lectura. Siguen vigentes el largo máximo, el cupo y las comprobaciones de identidad y permisos del canal.

El modo inicial sin `Entities` sigue usando `Table`, `Key`, `Filters` y `externaldatabases.count` para el conteo de Inicio. No concede acceso a las herramientas nuevas. Cada instalación sigue administrando sus propios límites del asistente. La publicación de entidades no modifica las cuotas.

## Interpretación

Un conteo de filas puede incluir varias campañas de un lote o varias series del mismo producto. Si se pide un único producto o depósito, usá su código. Si falta una definición comercial, pedí aclaración. No interpretes una muestra como la población ni sumes monedas o unidades incompatibles. Una lectura vencida o rechazada no equivale a cero.

## Administración visual propuesta para una etapa posterior

En Bases externas, el administrador selecciona las tablas o vistas y los campos de una conexión verificada. Ve qué información recibirá el proveedor de IA, asigna un permiso de lectura efectivo y publica una revisión. Una columna nueva queda excluida hasta que la apruebe. Las vistas comerciales requieren validación con el responsable del sistema de origen. El acceso a todas las filas publicadas debe ser aceptable para el permiso elegido.

[Prueba manual](../guides/probar-sql-mcp-server.md) · [Especificación](../specs/2026-12-16-sql-mcp-server.md) · [Resultados](../reviews/2026-12-16-prueba-sql-mcp.md)
