# Bases externas

**Administración › Integraciones › Bases externas** administra las conexiones SQL Server de una instalación.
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

## Consultas personales

Con al menos una conexión activa probada con éxito, `externaldatabases.query` permite preguntar desde Inicio y desde WhatsApp automático con la cuenta vinculada y un agente que admita redactar respuestas. Administrar conexiones y leer datos son permisos independientes. Quien pueda consultar tiene el alcance de lectura de la cuenta SQL. Si hay varias, el asistente recibe sus códigos y pide aclaración cuando la pregunta no identifica una. La conexión queda fija durante el turno. Si venció la prueba, vuelve a comprobar los permisos al iniciar la consulta.

El proveedor propone términos, recibe nombres de tablas y descripciones bajo demanda y propone una lectura. El conector valida una única sentencia SELECT contra objetos descritos en ese turno. El proveedor de IA configurado recibe el resultado acotado de la consulta y su estado para redactar la respuesta. Esto puede incluir datos comerciales y personales. Puede corregir el SQL después de un error o afinar la búsqueda en la misma conexión antes de responder. Las páginas de metadatos permiten seguir explorando tablas y columnas. El turno conserva el plazo y los presupuestos de bytes, sin cupos de palabras, tablas por término, caracteres de SQL ni pasos fijos para esta lectura. El recibo de conexión nunca se envía al proveedor. En una repregunta se conserva la pregunta previa sin su respuesta ni las filas. Los formularios y catálogos conservan su recorrido.

El motor verifica la cuenta y la revisión de la conexión. WhatsApp vuelve a comprobarlas al encolar y antes del envío. El cuerpo de esa respuesta queda fuera de la bandeja de operadores y del historial para la IA.

## Red

**La red de la instalación.** Una instalación conecta su primera base externa real sólo con la salida de red de su Api
restringida: sin redes privadas ni direcciones link-local. El servidor que tiene la clave del certificado fijo todavía
puede desviar la conexión hacia otra dirección, y la red es la que lo contiene (ADR 0041, punto 5). Restringirla exige
un entorno de Azure nuevo para la instalación, la migración de la instalación con túnel existente se sigue por separado
([diseño](../specs/2026-12-13-salida-de-red-restringida-design.md),
[AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357)).

- [ADR 0041 y límites del módulo](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
- [Receta para SQL Server, Cloudflare y Azure](../guides/conectar-base-externa-por-tunel.md).
- [Lienzo de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md).
