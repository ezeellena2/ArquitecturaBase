# Bases externas

**Administración › Configuración › Bases externas** administra las conexiones SQL Server de una instalación.
El módulo se habilita con `Modules:ExternalDatabases:Enabled`. La presentación publica `external-databases`
al habilitarlo. `externaldatabases.read` permite ver las conexiones. `externaldatabases.manage` incluye
ese permiso y permite guardar, probar y eliminar.

La lista admite búsqueda por nombre, código, host y base, filtros de estado y orden paginado. Si cambiás
el host, el puerto, la base, el usuario SQL, el modo TLS, el nombre del certificado o el certificado del servidor,
ingresá una contraseña para el nuevo destino. Con la misma identidad, dejar el campo vacío conserva la contraseña
guardada.

Por el túnel, la conexión usa **Fijar el certificado del servidor**, sólo con `127.0.0.1`. Guarda el certificado que
presenta el SQL Server, que el administrador exporta del servidor y sube en el diálogo como `.cer`, `.crt` o `.pem`, sin
la clave privada. La pantalla muestra para quién se emitió, la huella digital que muestra Windows y el vencimiento.
**Probar conexión** manda la contraseña sólo si el servidor presenta exactamente ese certificado; si presenta otro, da
«Certificado distinto». Los otros dos modos validan el certificado con una autoridad y el nombre del certificado.
Una revisión desactualizada devuelve 409. Cambiar el destino, el tiempo límite o la credencial deja la
conexión sin probar.

**Probar conexión** abre SQL Server, lee sus permisos efectivos y guarda el resultado con fecha, duración
y código de error si falla. Cada operador puede hacer seis pruebas por minuto. Una revisión nueva impide que
ese resultado se aplique a otra configuración.
La pantalla muestra la duración al terminar la prueba.

La prueba pasa sólo si el usuario SQL lee y nada más: en el servidor, en cada base que puede abrir y sin
servidores vinculados que pueda usar. Un permiso que escribe, ejecuta o administra en cualquiera de ellos da
«Usuario con permiso de escritura»; un servidor vinculado utilizable, o con mapeos que el usuario no puede ver,
da «Sólo lectura sin verificar». También da «Sólo lectura sin verificar» si el usuario no tiene
`VIEW ANY DATABASE`, porque no ve las demás bases, o si una base que puede abrir no responde. Una prueba exitosa
vence a las 24 horas: lo que lea datos por la conexión exige una prueba vigente.

La prueba no ve lo otorgado a `public` sobre objetos del sistema de SQL Server: un permiso así, que SQL Server no
da por defecto, queda bajo la responsabilidad de quien administra el servidor.

- [ADR 0041 y límites del módulo](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
- [Receta para SQL Server, Cloudflare y Azure](../guides/conectar-base-externa-por-tunel.md).
- [Lienzo de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md).
