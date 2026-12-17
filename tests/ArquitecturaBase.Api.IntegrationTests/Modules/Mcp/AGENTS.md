# Api.IntegrationTests/Modules/Mcp

Contratos HTTP, permisos, descubrimiento y vigencia del catálogo MCP.

Probá el recurso `/mcp/arquitecturabase` con un navegador simulado, la cookie real de la aplicación y códigos PKCE de un solo uso. Cubrí rechazo, mezcla de audiencias, revocación y permisos cambiantes.

El servidor simulado atiende el protocolo con HttpMessageHandler. Las pruebas no contactan servidores MCP externos.

- [ADR 0042](../../../../docs/decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).
