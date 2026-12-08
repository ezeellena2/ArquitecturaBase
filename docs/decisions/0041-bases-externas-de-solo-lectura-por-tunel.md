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
2. **«Probar conexión» exige que el usuario sólo lea, mirando los permisos efectivos y no sólo los roles.** Una consulta
   fija lee `fn_my_permissions(NULL, 'SERVER')` y `fn_my_permissions(NULL, 'DATABASE')` y rechaza la conexión
   (`ExternalDatabases.Connection.WritePrivilegeDetected`) si encuentra cualquiera de estos permisos: `INSERT`, `UPDATE`,
   `DELETE`, `ALTER`, `EXECUTE`, `CONTROL`, `TAKE OWNERSHIP`, `IMPERSONATE`, `CREATE …` o `ALTER ANY …`.
   - Mirar los roles (`db_owner`, `db_datawriter`…) no alcanza: un permiso dado directo al usuario, un rol propio o
     `EXECUTE` sobre un procedimiento también escriben.
   - Un permiso dado sobre un objeto suelto no aparece en esas dos listas. Lo cubre el `DENY ALTER, INSERT, UPDATE,
     DELETE, EXECUTE` a nivel de base que pide la [guía](../guides/conectar-base-externa-por-tunel.md), que le gana a
     cualquier permiso sobre un objeto.
   - Una conexión sin una prueba exitosa no queda disponible para leer.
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
5. **TLS con nombre de certificado.** Por el túnel el host es `127.0.0.1`, que nunca coincide con el certificado del SQL
   Server. Por eso la conexión guarda:
   - `TlsMode`: `Mandatory`, `Strict` o `TrustTunnelServerCertificate`, este último permitido sólo con `127.0.0.1`
     porque el tramo ya viaja cifrado por el túnel;
   - un `HostNameInCertificate` opcional, el nombre que se valida en lugar del host.
6. **Sin consumidor, sin puerto.** Esta etapa da de alta, guarda y prueba conexiones; no lee datos de negocio. El puerto
   neutro del núcleo hacia el módulo (`Application/Interfaces/Channels`) se crea con su primer consumidor (por ejemplo,
   [catálogos con orígenes externos](../plans/2026-10-21-catalogos-con-origenes-externos.md)), con su forma y sus
   consultas parametrizadas.

## Consecuencias

- **Nada del cliente en Git:** ni el código ni Git conocen su topología. Una base, tres sucursales o un VPS usan la
  misma pantalla.
- **Resiliencia:** cada conexión tiene tiempo límite de 3 a 30 s (10 por defecto), `Connect Timeout=5`, `Pooling=true` y
  `ConnectRetryCount=1`. Una oficina sin internet devuelve `ExternalDatabases.Connection.Unavailable` en segundos.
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
