# Api/Modules/Mcp

Rutas MVC, contratos y límite de descubrimiento.

El servidor publicado usa el protocolo propio de MCP y los clientes delegados. El desafío y los metadatos parten del issuer HTTPS configurado. Verificá el alcance y la audiencia de `/mcp/arquitecturabase` y los permisos actuales al listar, llamar y entregar.

Ver pide mcp.read. Las escrituras y el descubrimiento piden mcp.manage. Agregá cada ruta al inventario.

- [ADR 0042](../../../../docs/decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).
