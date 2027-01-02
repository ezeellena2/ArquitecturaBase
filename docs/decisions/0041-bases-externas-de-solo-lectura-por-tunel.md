# ADR 0041: bases externas de sólo lectura, por túnel

## Estado

**Aceptada**, 2026-12-07, por el titular, con los ajustes de la revisión de ese día. Rige desde la Etapa 3 del
[plan de módulos por instalación](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#6-etapa-3--especificación-técnica-y-lienzo-2-modulesexternaldatabases-y-túnel-cloudflared).
Su pantalla es el tablero BE ([registrado en el front](../../../ArquitecturaBaseFront/docs/design/bases-externas.md)).

Sigue el [ADR 0014](0014-credenciales-de-ia-fuera-de-la-base.md) para el cifrado y el [0018](0018-robustez-proporcional-al-efecto.md)
para la robustez. No cambia el [0019](0019-sql-de-configuracion-acotado-a-catalogos.md): no hay SQL escrito por usuarios.

## Contexto

Distintas instalaciones necesitan leer uno o varios SQL Server de la empresa: un servidor Windows en la red de una
oficina o un VPS. Hay tres condiciones:
- no se abren puertos entrantes en el firewall del cliente;
- no se escribe código por empresa;
- el usuario SQL no puede escribir.

Que la cadena diga `ApplicationIntent=ReadOnly` no impide escribir: sólo sirve para enrutar a una réplica.

## Decisión

1. **Módulo opcional `ExternalDatabases`** (`Modules/ExternalDatabases` en cada capa, interruptor del
   [0040](0040-modulos-habilitados-por-instalacion.md), apagado por defecto).
   - Administra y prueba `1..N` conexiones SQL Server por instalación.
   - Permisos: `externaldatabases.read` y `externaldatabases.manage`, que incluye al primero.
   - La contraseña se cifra en PostgreSQL con su anillo externo, `ExternalDatabases:SecretProtection` (AES-256-GCM, ADR
     0014), y nunca sale en una respuesta ni en un log.
2. **«Probar conexión» exige que el usuario sólo lea, mirando los permisos efectivos y no sólo los roles.** Un lote fijo,
   que sólo lee metadatos de permisos, recorre:
   - el servidor: `fn_my_permissions(NULL, 'SERVER')`, los permisos sobre otros logins y roles de servidor, lo otorgado
     al login y a sus roles, y los roles fijos de servidor;
   - cada base que el login puede abrir, no sólo la de la conexión: los permisos de la base, de sus objetos, esquemas,
     usuarios, roles, roles de aplicación y servicios de Service Broker, lo otorgado al usuario y a sus roles (también
     sobre objetos del sistema, como los roles de SQL Agent en `msdb`) y los roles fijos de base. De `tempdb`, el nivel
     de base y lo otorgado a `public` (ver los límites conocidos);
   - los servidores vinculados con acceso a datos o RPC: uno que el login puede usar lo lleva a otro servidor que la
     prueba no ve.

   Sólo se aceptan permisos de lectura: `CONNECT`, `CONNECT SQL`, `CONNECT ANY DATABASE`, `SELECT`,
   `SELECT ALL USER SECURABLES`, `REFERENCES`, `SHOWPLAN`, `UNMASK` y los `VIEW …`. Cualquier otro, también los que
   agreguen versiones nuevas de SQL Server, rechaza la conexión con `ExternalDatabases.Connection.WritePrivilegeDetected`.
   Un servidor vinculado utilizable o una base que no se pudo revisar la dejan en
   `ExternalDatabases.Connection.ReadOnlyNotVerified`.
   - Mirar los roles (`db_owner`, `db_datawriter`…) no alcanza: un permiso dado directo al usuario, un rol propio,
     `ALTER` sobre un rol (que permite sumarse a él) o `EXECUTE` sobre un procedimiento también escriben.
   - El esquema con su nombre que tienen cada rol y `guest` no cuenta: está vacío y lo que tenga adentro se revisa como
     objeto. Sin esa excepción, en `master` y `msdb` todo login sería dueño del esquema `guest`.
   - Sin `VIEW ANY DEFINITION` el login no ve los mapeos de los servidores vinculados, así que cualquiera cuenta como
     utilizable. La [guía](../guides/conectar-base-externa-por-tunel.md) dice cómo dejarlo sin mapeo.
   - Sin `VIEW ANY DATABASE` el login sólo ve `master`, `tempdb`, la base de la conexión y las suyas, así que la prueba
     queda sin verificar. `public` lo tiene por defecto; si el servidor se lo quitó, la guía pide dárselo al usuario.
   - Límites conocidos: no ve lo otorgado a `public` sobre objetos del sistema (por ejemplo `EXECUTE` sobre
     `sp_OACreate`), porque SQL Server le da cientos por defecto y no hay cómo separar los agregados. Y una base que el
     login puede abrir pero no responde (en uso exclusivo de otra sesión, o una secundaria de un grupo de disponibilidad
     que no admite lecturas) deja la prueba sin verificar mientras siga así.
   - `tempdb` no recorre su catálogo (AB-371, 2026-12-20): lista las tablas temporales de todas las sesiones, y leerlo
     esperaba a cualquiera creada dentro de una transacción (al arrancar el servidor, una tarea interna de Service
     Broker) hasta el plazo de la prueba, que daba `Unavailable`. Se recrea en cada arranque, cualquier login crea
     objetos ahí sin permisos y su `TRUSTWORTHY` no se puede prender, así que un `EXECUTE AS` de adentro no llega a otra
     base. Pero tiene prendido el encadenamiento de propiedad entre bases, como `master` y `msdb`: el código de `dbo`
     que alguien ponga ahí (un módulo o un disparador) escribe en `msdb` y en las bases de `sa` con `DB_CHAINING` o con
     la opción de servidor `cross db ownership chaining`. Por eso de `tempdb` se revisan el nivel de base (sus
     permisos, lo otorgado al usuario y a sus roles y los roles fijos) y lo otorgado a `public` sobre lo que no es
     temporal, que por defecto es nada. No ve lo que la cuenta posee en `tempdb`, ni lo que haya sobre objetos
     temporales (`#…`, `##…`), que cualquier login crea. Un cambio de permisos sin confirmar en `tempdb` todavía la hace
     esperar hasta el plazo. `model` se recorre sólo si el login tiene usuario ahí, porque `guest` está apagado: lo
     otorgado en `model` se revisa en `tempdb` cuando la copia al arrancar.
   - Una prueba exitosa vence a las 24 horas (`ExternalDatabaseConnection.ReadOnlyVerificationLifetime`): un permiso
     otorgado después aparece en la prueba siguiente. Quien lea datos usa sólo una conexión activa con una prueba
     exitosa vigente (`IsReadableAt`) y, si venció, la vuelve a probar.
3. **El destino está acotado.**
   - Fuera de Development, el host es `127.0.0.1` dentro del rango de puertos de los túneles
     (`ExternalDatabases:AllowedLocalTunnelPortRange`, por defecto `14330-14399`), o un host que el despliegue autorice
     en `ExternalDatabases:AllowedHosts`.
   - Nunca puede apuntar a `169.254.169.254` ni al host y puerto de `appdb` o de `cache`.
4. **El transporte es un túnel saliente.**
   - En el servidor de la empresa corre el servicio `cloudflared`, que publica `localhost:1433` detrás de Cloudflare
     Access con un Service Token por instalación.
   - En la Container App corre **un sidecar `cloudflared access tcp` por túnel**, cada uno en su puerto local. Un
     contenedor corre un solo proceso.
   - `provision-azure.sh` los arma desde `EXTERNAL_DB_TUNNELS`.
5. **TLS con nombre de certificado o con el certificado fijo.** Por el túnel el host es `127.0.0.1`, que nunca coincide
   con el certificado del SQL Server. Por eso la conexión guarda:
   - `TlsMode`: `Mandatory`, `Strict` o `PinnedServerCertificate`, este último permitido sólo con `127.0.0.1`;
   - un `HostNameInCertificate` opcional, el nombre que se valida en lugar del host, en los dos modos que validan;
   - con `PinnedServerCertificate`, el certificado que presenta el SQL Server, sin la clave privada: el PEM, la huella
     SHA-1 que muestra Windows, para quién se emitió y su vencimiento (AB-353). El administrador lo exporta del servidor
     y lo sube en el diálogo; la [guía](../guides/conectar-base-externa-por-tunel.md) dice cómo darle al SQL Server uno
     fijo, porque el autofirmado que genera solo cambia en cada reinicio.

   En el modo fijo el conector pasa ese certificado a `SqlConnectionStringBuilder.ServerCertificate` (una ruta: escribe
   una copia temporal por prueba), con `Encrypt=Mandatory`, `TrustServerCertificate=false` y sin `HostNameInCertificate`.
   SqlClient 6.1.8 lo compara en el handshake de TLS, antes del login, y si no coincide no manda el login: la prueba da
   `ExternalDatabases.Connection.ServerCertificateMismatch` («Certificado distinto»). `TrustServerCertificate=true`
   saltearía también el certificado fijo: SqlClient lo mira sólo mientras valida. En Linux, SqlClient acepta antes un
   certificado con una cadena válida para el nombre del destino, pero ninguna autoridad certifica `127.0.0.1`. Otro
   certificado es otro destino: cambiarlo pide la contraseña, como cambiar el host o el usuario.

   SqlClient 6.1.8 sigue el `ENVCHANGE` de enrutamiento de cualquier servidor en el que confía (el de Always On o el
   *redirect* de Azure SQL) y, si el login falla, el socio de conmutación por error que ese servidor haya anunciado. En
   los dos casos abre otra conexión sin pasar por la política del punto 3. El enrutamiento no tiene ninguna opción que lo
   rechace; el socio lo rechazan `ApplicationIntent=ReadOnly`, que a cambio hace enrutar a los listeners de Always On, y
   `MultiSubnetFailover`, que parte el tiempo de conexión en intentos desde 0,4 s y no sirve por un túnel. Por eso la
   conexión no pide sólo lectura y abre una sola sesión (`ConnectRetryCount=0`). Con `Mandatory` o `Strict`, sólo un
   servidor con un certificado válido para el nombre configurado puede desviar el login; con `PinnedServerCertificate`,
   sólo el que tiene la clave del certificado fijo. Lo contiene la salida de red de la Api, que restringe el
   despliegue.
6. **Sin consumidor, sin puerto.** Esta etapa da de alta, guarda y prueba conexiones; no lee datos de negocio. El puerto
   neutro del núcleo hacia el módulo (`Application/Interfaces/Channels`) se crea con su primer consumidor (por ejemplo,
   [catálogos con orígenes externos](../plans/2026-10-21-catalogos-con-origenes-externos.md)), con su forma y sus
   consultas parametrizadas.

## Consecuencias

- **Nada del cliente en Git:** ni el código ni Git conocen su topología. Una base, tres sucursales o un VPS usan la
  misma pantalla.
- **Resiliencia:** cada conexión tiene tiempo límite de 3 a 30 s (10 por defecto), `Connect Timeout=5`, `Pooling=true` y
  ninguna reconexión (`ConnectRetryCount=0`). Una oficina sin internet devuelve `ExternalDatabases.Connection.Unavailable`
  en segundos.
  Ningún arranque ni health check general depende de una base externa.
- **Concurrencia:** guardar lleva revisión y responde 409 al conflicto, como la configuración interna (ADR 0018).
- **«Probar conexión»** tiene su política de `RateLimiter` y deja el resultado en la fila (estado, código de error,
  fecha y demora).
- **Costo:** cada sidecar suma un contenedor chico a la Container App. Una empresa con muchas sucursales paga uno por
  túnel.

## Alternativas descartadas

- **Tailscale en `userspace-networking`:** en Container Apps Consumption no hay `/dev/net/tun` y sólo ofrece un proxy
  SOCKS5 o HTTP, que `Microsoft.Data.SqlClient` no usa.
- **VPN site-to-site o el `1433` abierto a internet:** costo fijo alto en Azure y una superficie de ataque inaceptable.
- **Cadenas de conexión fijas en variables de entorno:** no se pueden dar de alta ni probar desde la administración, y
  cada cambio pide redesplegar.
- **Varios `cloudflared` en un solo sidecar:** obliga a una imagen propia con un lanzador de procesos y, si se cae uno,
  no se ve cuál.
- **Mirar sólo los roles fijos de SQL Server:** deja pasar permisos directos, roles propios y procedimientos que
  escriben.
- **Una lista de permisos que escriben:** se queda corta con cada permiso nuevo de SQL Server y dejaba pasar `SEND`,
  `RECEIVE` y `AUTHENTICATE`. Se acepta una lista cerrada de permisos que leen.
- **Bloquear el enrutamiento dentro de la Api:** SqlClient no expone el login ni el socket. Haría falta un proxy TDS que
  termine TLS y lea la respuesta del login, desproporcionado para una prueba de conexión sin consumidor.

## Enmiendas

**Enmienda (2026-12-13, revisión integral del 12/12, M9 y M10, AB-320).** La prueba miraba sólo la base de la conexión y
una lista de permisos que escriben, no veía `ALTER` sobre roles ni roles de aplicación, servidores vinculados ni Service
Broker, y un resultado exitoso no vencía. Ahora recorre el servidor, cada base y los servidores vinculados con la lista
cerrada del punto 2, y el éxito vence a las 24 horas. La redirección se probó con un servidor TDS falso
(`ExternalDatabaseLoginRedirectTests`): SqlClient 6.1.8 sigue el enrutamiento aunque la conexión no pida sólo lectura.
Sin sólo lectura, además, según el código de SqlClient un servidor puede mandar el login a un socio de conmutación por
error si lo anuncia y después hace fallar el login (la prueba no lo reprodujo). Eso no le da a un servidor malicioso nada
que no tenga con el enrutamiento, y lo contiene la misma red. `ApplicationIntent=ReadOnly` se quitó igual: es lo que hace enrutar a los listeners de Always On,
mucho más comunes que el mirroring que anuncia socios. La revisión independiente de ese cambio encontró que, sin
`VIEW ANY DATABASE`, las bases ajenas quedaban fuera del recorrido: ahora la prueba queda sin verificar.

**Enmienda (2026-12-13, AB-353): el certificado fijo.** El titular decidió fijar el certificado antes de conectar el
primer túnel real, con el tablero BE6-A ([registrado en el front](../../../ArquitecturaBaseFront/docs/design/bases-externas.md#certificado-del-servidor-be6-a-elegida-el-2026-12-13)).
`TrustTunnelServerCertificate`, que aceptaba cualquier certificado detrás del túnel, pasa a `PinnedServerCertificate`
(punto 5). Un ensayo con el servidor TDS falso y SqlClient 6.1.8, con la red nativa de Windows y con la administrada de
Linux, fijó la combinación: con el certificado que presenta el servidor el login entra; con otro, no sale, con el error
−2146893019 en Linux y −2146762480 en Windows, que el conector traduce los dos; con `TrustServerCertificate=true` lo
ignora; un archivo que no existe tampoco deja pasar. Lo prueban `ExternalDatabaseLoginRedirectTests` (otro certificado no
recibe el login ni lo enruta) y `ExternalDatabaseSqlServerTests`, contra un SQL Server 2022 con un certificado fijo en
`mssql.conf`. La migración `PinExternalDatabaseServerCertificate` vuelve a validar el certificado (`Mandatory`), sin
probar, las conexiones que lo aceptaban todo: ninguna tenía un certificado para fijar. Volver a la versión anterior deja
las fijas en `Mandatory`; si una imagen anterior lee una fila fija sin esa vuelta atrás, falla en lugar de confiar en
cualquier certificado. Sigue el límite del enrutamiento: el servidor con la clave fija todavía puede desviar el login, y
lo contiene la red.

**Enmienda (2026-12-13, AB-357): cuándo se restringe la red.** La salida de red que contiene el enrutamiento (punto 5)
todavía no está aplicada. Dev y las instalaciones de clientes corren en entornos de Container Apps sin red propia, y un
entorno sólo la acepta al crearlo: restringirla es mudar la instalación a un entorno nuevo, con otra dirección. El
titular decidió hacerlo antes de que una instalación conecte su primera base externa real, junto con la prueba del túnel
real. El diseño está en [salida de red restringida](../specs/2026-12-13-salida-de-red-restringida-design.md) y las
tareas, en la [sección 10 del plan](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#10-salida-de-red-restringida-antes-de-la-primera-base-externa).

**Enmienda del 17/12/2026, AB-352.** El primer consumidor del punto 6 es el motor de IA. La capacidad de [consultas personales](../features/bases-externas.md#consultas-personales) usa el conector verificado y el túnel existente. La aplicación limita el SQL generado mediante ScriptDom y la cuenta de solo lectura. La migración de red AB-357 sigue pendiente por separado para la instalación con túnel existente. El riesgo de red del punto 5 subsiste.

**Enmienda (2026-12-23, AB-442): la lectura fija de un módulo.** Es el segundo consumidor del punto 6, y el primero con sus consultas
parametrizadas. `IExternalDataReader`, en `Application/Interfaces/Channels`, recibe el código de la conexión y una consulta que está en
el código del módulo; Bases externas pone la credencial, la prueba vigente y el tiempo límite, y devuelve todas las filas o un error. El
puerto existe porque un módulo no puede nombrar a otro, y los errores son del núcleo. La consulta pasó la revisión del código, así que no
se le exige lo que al SQL de la IA: sólo que sea un único `SELECT` que no guarde. La garantía sigue siendo la cuenta que sólo lee. Las
[reglas](../features/bases-externas.md#lecturas-de-un-módulo) y sus motivos están en la ficha. Se descartó que cada módulo tenga su cadena
de conexión: repetiría la credencial y dejaría afuera la prueba de sólo lectura.

**Enmienda (2027-01-02): las lecturas de un módulo comparten la conexión del pedido.** Cada consulta abría la suya, con el túnel, el
certificado y el ingreso de nuevo: en una instalación real, una consulta de 6 filas demoraba 2,2 segundos y una pantalla hacía seis.
Ahora el pedido abre una, con el mismo control del destino y del certificado, y la cierra al terminar, al fallar una consulta o si cambió
la revisión de la conexión. Se descartó conservarla entre pedidos: sobreviviría a una contraseña cambiada, y dejaría algo abierto con la
app en reposo. El diagnóstico y las consultas del asistente siguen abriendo la suya.

**Enmienda (2027-01-02, segunda): un viaje por consulta y cinco minutos guardados.** Cambiar de solapa en un reporte esperaba otra vez de 7 a
9 segundos: nada de lo leído servía para la solapa siguiente, y cada consulta hacía tres idas y vueltas por el túnel. Ahora los límites, la
transacción que no se confirma y la consulta van en un solo envío, y un módulo puede guardar lo leído cinco minutos con `IExternalDataCache`.
Se guarda en Redis ([ADR 0009](0009-redis-como-unico-cache-de-datos.md)), comprimido y cifrado con las claves del módulo, porque puede nombrar
personas. La clave lleva la conexión con su revisión, así pausarla corta también lo guardado. Se descartó copiar las tablas a la base de la
aplicación: habría que mantenerlas al día en segundo plano y quedarían datos de la empresa en dos lugares.

**Enmienda (2026-12-21, AB-357): la red no se restringe.** El titular decidió no mudar las instalaciones a entornos de
Container Apps con red propia, con la base externa de un cliente ya conectada. El enrutamiento del punto 5 queda acotado
por el certificado (`Mandatory`, `Strict` o el fijo) y por la conexión sin sólo lectura ni recuperación de sesión: la
contraseña no llega a otro servidor, y quien controla el SQL Server de la empresa sólo conserva la posibilidad de desviar
la Api hacia otra dirección. Ese riesgo se acepta. El [diseño](../specs/2026-12-13-salida-de-red-restringida-design.md)
queda como referencia por si una instalación lo exige.
