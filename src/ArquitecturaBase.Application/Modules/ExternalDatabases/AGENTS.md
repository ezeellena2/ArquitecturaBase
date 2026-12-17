# Application/Modules/ExternalDatabases

El adaptador de consultas personales valida cuenta, permiso y revisión en cada paso. Entrega evidencia acotada al motor para que el proveedor redacte la respuesta. Cada canal revalida su entrega.

Casos de uso, contratos y catálogo de permisos de Bases externas.

La prueba de SQL corre fuera de la transacción de PostgreSQL. Guardá su resultado con la revisión exacta que se probó. Los DTO excluyen la contraseña y el material de cifrado.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
