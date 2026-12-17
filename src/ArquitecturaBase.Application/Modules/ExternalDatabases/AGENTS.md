# Application/Modules/ExternalDatabases

Casos de uso, contratos y catálogo de permisos de Bases externas.

El [acceso por SQL MCP](../../../../docs/features/sql-mcp-server.md) es una oferta externa exclusiva. Validá permiso, revisión y prueba de lectura antes y después de llamar. La exploración requiere permiso propio y proyección explícita. Devolvé evidencia al modelo en cada lectura personal. Conservá la misma selección durante el turno y revalidala al entregar al titular sin repetir la consulta.

La prueba de SQL corre fuera de la transacción de PostgreSQL. Guardá su resultado con la revisión exacta que se probó. Los DTO excluyen la contraseña y el material de cifrado.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
