# Application/Modules/ExternalDatabases

El adaptador de consultas personales valida cuenta, permiso y revisión en cada paso. Entrega evidencia acotada al motor para que el proveedor redacte la respuesta. Cada canal revalida su entrega.

Casos de uso, contratos y catálogo de permisos de Bases externas.

`ExternalDataReader` es la lectura fija de otro módulo (`IExternalDataReader`): busca la conexión por su código, renueva la prueba que venció o que falló porque el servidor no respondía, y no reintenta una que el servidor rechazó. Ver [lecturas de un módulo](../../../../docs/features/bases-externas.md#lecturas-de-un-módulo).

La prueba de SQL corre fuera de la transacción de PostgreSQL. Guardá su resultado con la revisión exacta que se probó. Los DTO excluyen la contraseña y el material de cifrado.

Al renovar una verificación vencida, sólo se comparte el éxito vigente de la revisión inmediata siguiente con fecha de prueba posterior. Una edición y una prueba tienen que seguir avanzando la revisión por separado. Ver [Bases externas](../../../../docs/features/bases-externas.md).

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
