# Arquitectura de Bases externas

El aporte del [ADR 0052](../../../../docs/decisions/0052-piloto-sql-mcp-server.md) reserva a `SqlMcpCapabilitySource` el catálogo, el lector de conexión, la comprobación de permisos, el contador y el lector de páginas de DAB. No tiene caso de escritura ni interrumpe la inspección de dependencias.
