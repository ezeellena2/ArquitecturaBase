# Bases externas

**Administración › Configuración › Bases externas** administra las conexiones SQL Server de una instalación.
El módulo se habilita con `Modules:ExternalDatabases:Enabled`. La presentación publica `external-databases`
al habilitarlo. `externaldatabases.read` permite ver las conexiones. `externaldatabases.manage` incluye
ese permiso y permite guardar, probar y eliminar.

La lista admite búsqueda por nombre, código, host y base, filtros de estado y orden paginado. La edición
conserva la clave guardada cuando el campo queda vacío y devuelve 409 si la revisión cambió. Cambiar el
destino, los parámetros de conexión o la credencial deja la conexión sin probar.

**Probar conexión** abre SQL Server, lee sus permisos efectivos y guarda el resultado con fecha, duración
y código de error si falla. Cada operador puede hacer seis pruebas por minuto. Una revisión nueva impide que
ese resultado se aplique a otra configuración.
La pantalla muestra la duración al terminar la prueba.

- [ADR 0041 y límites del módulo](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
- [Receta para SQL Server, Cloudflare y Azure](../guides/conectar-base-externa-por-tunel.md).
- [Lienzo de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md).
