# Application/Modules/ExternalDatabases

Casos de uso, contratos y catálogo de permisos de Bases externas.

El [conteo de Inicio](../../../../docs/features/sql-mcp-server.md) es una oferta externa exclusiva. Validá permiso, revisión y prueba de lectura antes y después de llamar. El modelo solo recibe nombres lógicos y el conteo.

La prueba de SQL corre fuera de la transacción de PostgreSQL. Guardá su resultado con la revisión exacta que se probó. Los DTO excluyen la contraseña y el material de cifrado.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
