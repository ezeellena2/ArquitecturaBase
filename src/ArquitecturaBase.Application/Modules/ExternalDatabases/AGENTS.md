# Application/Modules/ExternalDatabases

Casos de uso, contratos y catálogo de permisos de Bases externas.

La fuente de IA ofrece la proyección, los filtros y el conteo del [ADR 0051](../../../../docs/decisions/0051-consultas-estructuradas-del-asistente.md). Conservá la revisión, la vigencia de la prueba y el permiso en ambos extremos de la lectura. Las entidades concretas se configuran por instalación.

La prueba de SQL corre fuera de la transacción de PostgreSQL. Guardá su resultado con la revisión exacta que se probó. Los DTO excluyen la contraseña y el material de cifrado.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
