# Infrastructure/Modules/Mcp

Persistencia, anillo externo, Streamable HTTP y acceso privado a DAB.

Conservá HTTPS, DNS fijado, límite de cuerpo y tiempo. El cliente admite JSON y eventos del POST, y usa la instancia aprobada durante toda la sesión.

Sólo el adaptador de gestión puede consultar el DAB local en la dirección fija de la réplica. Conservá el cliente HTTP separado, sin proxy, redirecciones, credenciales ni reenvío de pedidos. Preservá los esquemas, los argumentos y la paginación de las herramientas de lectura de DAB.

- [ADR 0042](../../../../docs/decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).
- [ADR 0053](../../../../docs/decisions/0053-sql-mcp-en-la-replica-de-la-api.md).
