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
la clave privada. El archivo original admite hasta 16 KiB (16.384 bytes). La pantalla comprueba el tamaño antes
de leerlo y codificarlo en Base64. Muestra para quién se emitió, la huella digital que muestra Windows y el vencimiento.
**Probar conexión** manda la contraseña sólo si el servidor presenta exactamente ese certificado; si presenta otro, da
«Certificado distinto». Los otros dos modos validan el certificado con una autoridad y el nombre del certificado.
Una revisión desactualizada devuelve 409. Cambiar el destino, el tiempo límite o la credencial deja la
conexión sin probar.

Para eliminar se envía `DELETE /api/external-databases/{id}?expectedRevision=...` con la revisión que se vio
al confirmar. La API la exige (400 si falta) y la compara bajo el bloqueo de la fila. Ante un 409 la pantalla
vuelve a leer la lista. Para borrar la revisión nueva hay que confirmar otra vez con el nombre y el destino
actualizados. La API y la interfaz se publican juntas. Una pestaña anterior debe recargarse para poder eliminar.

**Probar conexión** abre SQL Server, lee sus permisos efectivos y guarda el resultado con fecha, duración
y código de error si falla. Cada operador puede hacer seis pruebas por minuto. Una revisión nueva impide que
ese resultado se aplique a otra configuración.
La pantalla muestra la duración al terminar la prueba.

La prueba pasa sólo si el usuario SQL lee y nada más: en el servidor, en cada base que puede abrir y sin
servidores vinculados que pueda usar. De `tempdb` mira el nivel de base y lo otorgado a `public`, sin recorrer su
catálogo: leerlo trababa la prueba detrás de las tablas temporales de otras sesiones (AB-371). Un permiso que escribe,
ejecuta o administra en cualquiera de ellos da
«Usuario con permiso de escritura»; un servidor vinculado utilizable, o con mapeos que el usuario no puede ver,
da «Sólo lectura sin verificar». También da «Sólo lectura sin verificar» si el usuario no tiene
`VIEW ANY DATABASE`, porque no ve las demás bases, o si una base que puede abrir no responde. Una prueba exitosa
vence a las 24 horas: lo que lea datos por la conexión exige una prueba vigente.

Al vencer, la consulta pide verificar la revisión que eligió. Si se adelantó otra consulta o una prueba manual,
se relee la misma conexión. Sólo se admite la revisión inmediata siguiente con una prueba exitosa más reciente
y vigente, mientras la conexión siga habilitada. Sólo registrar una prueba puede adelantar su fecha. Editar la
configuración y volver a probarla consume al menos dos revisiones. Si falla la prueba propia, la consulta se
detiene. Al abrir la conexión y antes de entregar la respuesta se sigue exigiendo la revisión elegida.

La prueba no ve lo otorgado a `public` sobre objetos del sistema de SQL Server: un permiso así, que SQL Server no
da por defecto, queda bajo la responsabilidad de quien administra el servidor.

## Consultas personales

Con al menos una conexión activa probada con éxito, `externaldatabases.query` permite preguntar desde Inicio y desde WhatsApp automático con la cuenta vinculada y un agente que admita redactar respuestas. Administrar conexiones y leer datos son permisos independientes. Quien pueda consultar tiene el alcance de lectura de la cuenta SQL. Si hay varias, el asistente recibe sus códigos y pide aclaración cuando la pregunta no identifica una. La conexión queda fija durante el turno. Si venció la prueba, vuelve a comprobar los permisos al iniciar la consulta.

El proveedor propone términos, recibe nombres de tablas y descripciones bajo demanda y propone una lectura. El conector valida una única sentencia SELECT contra objetos descritos en ese turno. El proveedor de IA configurado recibe el resultado acotado de la consulta y su estado para redactar la respuesta. Esto puede incluir datos comerciales y personales. Puede corregir el SQL después de un error o afinar la búsqueda en la misma conexión antes de responder. Las páginas de metadatos permiten seguir explorando tablas y columnas. El turno conserva el plazo y los presupuestos de bytes, sin cupos de palabras, tablas por término, caracteres de SQL ni pasos fijos para esta lectura. El recibo de conexión nunca se envía al proveedor. En una repregunta se conserva la pregunta previa sin su respuesta ni las filas. Los formularios y catálogos conservan su recorrido.

Si hay varias fuentes y se pide una aclaración sin elegir una, el motor entrega sólo sus códigos verificados.
No abre SQL ni asigna una conexión al turno. El recibo guarda los códigos sin identificar una conexión.
El modelo redacta la pregunta. En esa aclaración las cifras sólo pueden pertenecer a códigos ofrecidos
completos. Un código puramente numérico se cita entre comillas para distinguirlo de una cantidad.
Si agrega una cifra sin respaldo, se le pide reformular sin ejecutar una consulta.
Una vez elegida, el motor verifica la cuenta y la revisión de esa conexión. WhatsApp vuelve a comprobar
los permisos y la lista de códigos o la revisión, según el recibo, al encolar y antes del envío.
El cuerpo de esa respuesta queda fuera del historial para la IA. En la bandeja de operadores lo ve sólo quien tiene todos los permisos que la consulta exige a quien pregunta (hoy `externaldatabases.query`), leídos del puerto neutral de la lectura personal: podría haber preguntado lo mismo (AB-434, 2026-12-21). Para los demás sale «Texto no disponible».

Si el servidor presenta un certificado distinto del fijado, el ejecutor del asistente conserva
`ExternalDatabases.Connection.ServerCertificateMismatch` sólo si la persona sigue teniendo permiso para consultar.
Esto vale al renovar la prueba vencida y al abrir la conexión con la prueba vigente para buscar, describir o consultar.
En ese caso no se pide corregir el SQL.

Las demás fallas de renovación o apertura y las lecturas que no se pueden corregir se informan como indisponibilidad.
Sólo se pide corregir SQL si hay una indicación segura y aplicable a esa consulta. Una lectura completa sin filas
sigue siendo un resultado válido. Una lectura parcial permite refinar la consulta.

## Lecturas de un módulo

Un reporte u otra función de un módulo, también del código propio de una empresa ([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md)),
lee la base externa con **consultas que están en su código** (AB-442). El módulo pide por `IExternalDataReader`, sin nombrar a
Bases externas: el código de la conexión, la consulta con sus valores como parámetros y cuántas filas admite.

- **La conexión es la de esta pantalla.** Su credencial, su destino, su tiempo límite y la prueba de que la cuenta sólo lee. Pausarla corta
  también estas lecturas. El módulo no tiene cadena de conexión.
- **Entera o nada.** Si hay más filas que las admitidas, si demora más que el tiempo límite o si otro tiene tomada la tabla más de 2,5
  segundos, falla. Nunca se muestra una parte.
- **Sólo una lectura.** La consulta tiene que ser un único `SELECT` que no guarde nada, y corre en una transacción que no se confirma.
- **Un viaje por consulta.** Los límites, la transacción, la consulta y su cierre van en un solo envío: con el servidor detrás de un túnel,
  cada ida y vuelta cuesta más que la mayoría de las consultas.
- **Lo leído se puede guardar cinco minutos** con `IExternalDataCache`, para todos los que piden lo mismo: cambiar de solapa, filtro o
  página no vuelve a leer, y «Actualizar» sí. Va a Redis comprimido y cifrado con las claves del módulo. Un error no se guarda. Pausar la
  conexión, probarla o guardarla otra vez deja de usar lo guardado en el acto. Lo que comprimido pasa los 256 KiB no se guarda, y sin Redis
  cada pedido lee la otra base. El permiso de quien mira se controla siempre antes, en cada pedido.
- **Una conexión por pedido.** Las consultas del mismo pedido van una detrás de otra por la misma conexión: con el servidor detrás de un
  túnel, abrirla cuesta más que casi cualquier consulta. Se cierra al terminar el pedido, y antes si una consulta falla o si la conexión
  se guardó o se probó de nuevo. Entre un pedido y otro no queda nada abierto. El estado y la prueba se miran antes de cada consulta.
- **La prueba se renueva sola** al vencer y cuando la última falló porque el servidor no respondía. Una conexión que el servidor rechazó
  (contraseña, certificado o permisos) espera a quien administra: repetir una contraseña equivocada puede bloquear la cuenta de SQL Server.

| Lo que ve la persona | Cuándo |
|---|---|
| «La conexión con la base externa no está lista. Avisale a quien administra el sistema.» | El módulo está apagado, no hay una conexión con ese código, está pausada, sin probar o rechazada. |
| «La base externa no respondió. Probá de nuevo en unos minutos.» | El servidor no contesta, la consulta demoró o SQL Server dio un error. |
| «Hay más datos de los que se pueden leer de una vez. Avisale a quien administra el sistema.» | La consulta pasó su tope de filas. |

El registro dice el nombre de la consulta, cuántas filas leyó, cuánto demoró y el número de error de SQL Server. No lleva el texto de la
consulta, sus valores ni los datos. Cómo se escribe: [agregar un reporte](../guides/agregar-un-reporte.md#los-datos-están-en-otra-base).

## Red

**La red de la instalación.** La salida de red de la Api no se restringe: lo decidió el titular el 2026-12-21
([AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357)), con la base externa de un cliente ya conectada. El
servidor que tiene la clave del certificado todavía puede desviar la conexión hacia otra dirección (ADR 0041, punto 5),
pero la contraseña no llega a otro servidor y no se exponen datos de la app: ese riesgo se acepta. Restringirla exigiría
un entorno de Azure nuevo por instalación; si un cliente lo pide, queda el
[diseño](../specs/2026-12-13-salida-de-red-restringida-design.md).

- [ADR 0041 y límites del módulo](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
- [Receta para SQL Server, Cloudflare y Azure](../guides/conectar-base-externa-por-tunel.md).
- [Lienzo de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md).
