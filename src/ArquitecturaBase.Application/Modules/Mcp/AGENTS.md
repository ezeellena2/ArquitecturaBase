# Application/Modules/Mcp

Administración, descubrimiento, oferta de herramientas para Inicio y publicación de lecturas por recurso.

El HTTP corre fuera de la transacción. La revisión protege lo aprobado. Cada invocación valida permiso y esquema en la sesión del turno.

La publicación requiere configuración explícita por instalación. Al listar, invocar y entregar comprobá la cuenta activa con un identificador confirmado y los permisos efectivos sin caché. Gestión requiere `mcp.query` y conserva los argumentos nativos de las lecturas de DAB.

- [ADR 0042](../../../../docs/decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).
