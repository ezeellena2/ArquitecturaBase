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

## Consultar desde el asistente

Una instalación publica las fuentes mediante `ExternalDatabases:Assistant:Datasets` en la configuración de la API.
Sin fuentes no se ofrece la consulta. Configurá una entrada por entidad, sin registrar las preguntas.
Por ejemplo, para ofrecer una vista de artículos, reemplazá el identificador por el de la conexión guardada.

```json
{
  "ExternalDatabases": {
    "Assistant": {
      "EnableEmployeeReports": false,
      "Datasets": [{
        "ConnectionId": "01940000-0000-7000-8000-000000000001",
        "Name": "Articulos",
        "Schema": "dbo",
        "Table": "Productos",
        "Key": "Codigo",
        "Fields": ["Codigo", "Nombre", "Rubro", "Activo", "Stock"],
        "Description": "Artículos de venta. Activo igual a 1 significa disponible. Stock se expresa en unidades."
      }]
    }
  }
}
```

Usá un campo único y estable para ordenar. La clave debe estar en la lista de campos. Los identificadores
admiten letras, números y guion bajo. Hay hasta 12 entidades con 32 campos cada una. Los nombres de campo y la
descripción se envían al proveedor de IA. No pongas credenciales ni datos personales en la descripción.
Cada usuario con `externaldatabases.manage` puede consultar todas las filas de estas fuentes. Si hace falta
restringir filas, usá una vista que ya las filtre. Para quitar el acceso, pausá la conexión o retirá la fuente.

El modelo pide un conteo o una lista ordenada de hasta 20 filas y 10 campos. Sin proyección se usan
los primeros cinco. Admite hasta seis condiciones simultáneas de igualdad, mayor, menor o texto contenido.
El adaptador admite enteros, decimales, bit, fecha y texto acotado a 512 bytes. El servidor verifica los
metadatos en cada lectura. Una lista parcial se identifica como tal y el conteo se hace sobre el conjunto filtrado.
Las filas devueltas se comparten con el proveedor de IA y pueden quedar visibles en la conversación.

Inicio muestra la fuente y la hora. Para mensajería, habilitá `EnableEmployeeReports` sólo si corresponde.
La persona debe estar vinculada a una cuenta con el permiso, con agente guardado y modo Asistente.
El informe automático admite hasta 400 caracteres y respeta el límite del agente. El modo manual, las pruebas
de casos y los archivos adjuntos quedan afuera. El [ADR 0051](../decisions/0051-consultas-estructuradas-del-asistente.md)
describe las diferencias con las propuestas de catálogos y de atención de clientes externos.

La prueba no ve lo otorgado a `public` sobre objetos del sistema de SQL Server: un permiso así, que SQL Server no
da por defecto, queda bajo la responsabilidad de quien administra el servidor.

**La red de la instalación.** Una instalación conecta su primera base externa real sólo con la salida de red de su Api
restringida: sin redes privadas ni direcciones link-local. El servidor que tiene la clave del certificado fijo todavía
puede desviar la conexión hacia otra dirección, y la red es la que lo contiene (ADR 0041, punto 5). Restringirla exige
un entorno de Azure nuevo para la instalación, por eso se hace junto con la prueba del primer túnel real
([diseño](../specs/2026-12-13-salida-de-red-restringida-design.md),
[AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357)).

- [ADR 0041 y límites del módulo](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
- [Receta para SQL Server, Cloudflare y Azure](../guides/conectar-base-externa-por-tunel.md).
- [Lienzo de Bases externas](../../../ArquitecturaBaseFront/docs/design/bases-externas.md).
