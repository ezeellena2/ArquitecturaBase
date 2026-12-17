# Arquitectura de Bases externas

El aporte del [ADR 0052](../../../../docs/decisions/0052-piloto-sql-mcp-server.md) reserva a `SqlMcpCapabilitySource` el catálogo, el lector de conexión, la comprobación de permisos y el contador. No tiene caso de escritura ni interrumpe la inspección de dependencias.
