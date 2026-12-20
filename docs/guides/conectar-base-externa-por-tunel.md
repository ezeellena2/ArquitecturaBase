# Conectar una base SQL Server externa por túnel (`cloudflared`)

Estado: **receta operativa del módulo `ExternalDatabases`** ([plan maestro, Etapa 3](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#6-etapa-3--especificación-técnica-y-lienzo-2-modulesexternaldatabases-y-túnel-cloudflared)).

Cómo conectar una instalación en Azure (o tu máquina local de desarrollo) contra **uno o varios servidores SQL Server externos** —ya sea un servidor físico Windows en la red local de una oficina detrás de NAT/IP dinámica o un VPS Windows Server en cualquier proveedor— **sin abrir puertos entrantes en firewalls** y garantizando acceso exclusivo de solo lectura.

> **Antes del primer túnel real de una instalación:** restringí la salida de red de su Api
> ([diseño](../specs/2026-12-13-salida-de-red-restringida-design.md),
> [AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357)). Es lo que contiene la redirección del login que
> describe el paso 1. Hasta entonces, el túnel sirve para probar con servidores propios.

> **Regla de repositorios públicos:** jamás guardes nombres de clientes, dominios de túneles reales, IPs privadas o públicas, usuarios SQL, tokens de Cloudflare ni cadenas de conexión en archivos del repositorio. Todo valor real vive en Cloudflare Zero Trust, en los secretos de la Container App de esa instalación y cifrado con `ExternalDatabases:SecretProtection` en su base PostgreSQL.

---

## 1. Cómo viaja la conexión

```text
[Container App de la instalación]                        [Servidor Windows externo (LAN o VPS)]
 ┌──────────────────────────────┐                         ┌───────────────────────────────────┐
 │ Api (.NET)                   │                         │ Servicio Windows: cloudflared     │
 │  SqlClient ──► 127.0.0.1:14330 ──► Sidecar cloudflared ═════ por Cloudflare ═════         │
 │  (solo lectura)              │     (Service Token)     │   └──► 127.0.0.1:1433 (SQL Server)│
 └──────────────────────────────┘                         └───────────────────────────────────┘
```

- El servidor Windows del cliente mantiene cerrados los puertos entrantes. El conector `cloudflared` llega al
  borde de Cloudflare con tráfico saliente `7844` por UDP (QUIC) o TCP (HTTP/2). El cliente de Access en la
  Container App usa HTTPS saliente por `443`. [Configuración del túnel en Cloudflare](https://developers.cloudflare.com/tunnel/configuration/).
- En Azure Container Apps (plan Consumption, sin dispositivo `/dev/net/tun`), un sidecar liviano ejecuta `cloudflared access tcp` en espacio de usuario, se autentica con un **Service Token** de esa instalación y expone un socket TCP local (`127.0.0.1:14330`) que `Microsoft.Data.SqlClient` consume de forma nativa.
- Si una empresa tiene **varios SQL Server** (por ejemplo, casa central y sucursales), cada servidor corre su propio túnel (`sql-01.<dominio>`, `sql-02.<dominio>`, …) y la instalación corre un sidecar por servidor, cada uno en su puerto local (`127.0.0.1:14330`, `127.0.0.1:14331`, …).

---

## 2. Paso 1 — Crear un login SQL exclusivamente de lectura

Ejecutá en el SQL Server de origen (reemplazando `<base_destino>`, `<usuario_lectura>` y `<clave_fuerte>`):

```sql
USE [master];
GO
CREATE LOGIN [<usuario_lectura>]
    WITH PASSWORD = N'<clave_fuerte>',
         CHECK_POLICY = ON,
         CHECK_EXPIRATION = OFF;
GO

USE [<base_destino>];
GO
CREATE USER [<usuario_lectura>] FOR LOGIN [<usuario_lectura>];
ALTER ROLE [db_datareader] ADD MEMBER [<usuario_lectura>];
DENY ALTER, INSERT, UPDATE, DELETE, EXECUTE TO [<usuario_lectura>];
GO
```

**Importante:** usá una cuenta dedicada con el perfil de la receta. Al pulsar **Probar conexión** en
**Administración › Configuración › Bases externas**, el backend consulta los permisos efectivos del servidor,
de cada base que el usuario puede abrir y de sus objetos, roles y servicios (de `tempdb`, los de la base, los roles y
lo otorgado a `public`). Si detecta un permiso que no sea
de lectura, registra `ExternalDatabases.Connection.WritePrivilegeDetected`. Por eso el usuario tampoco puede
escribir en otra base del servidor ni ser miembro de los roles de SQL Agent en `msdb`. Para revisarlas tiene
que poder verlas: si el servidor le quitó `VIEW ANY DATABASE` a `public`, dáselo al usuario con
`GRANT VIEW ANY DATABASE TO [<usuario_lectura>];`. Sin eso, la prueba registra
`ExternalDatabases.Connection.ReadOnlyNotVerified`.

No hagas a la cuenta dueña de objetos ni de esquemas en `tempdb`: la prueba no recorre su catálogo y no lo vería.

Si el servidor tiene servidores vinculados, la prueba no puede ver los permisos del otro lado. Para que pase:

```sql
USE [master];
GO
-- Sin mapeo para todos los logins; repetilo por cada servidor vinculado.
EXEC sp_droplinkedsrvlogin @rmtsrvname = N'<servidor_vinculado>', @locallogin = NULL;
-- Deja ver los mapeos, para comprobar que este usuario no tiene ninguno.
GRANT VIEW ANY DEFINITION TO [<usuario_lectura>];
GO
```

Quitar el mapeo general deja sin acceso al servidor vinculado a los logins que lo usaban por él: mapeá
explícitamente los que lo necesiten. Sin `VIEW ANY DEFINITION`, o con un mapeo para este usuario, la prueba
registra `ExternalDatabases.Connection.ReadOnlyNotVerified`.

Verificá también que SQL Server escuche TCP/IP localmente en `127.0.0.1:1433` desde *SQL Server Configuration Manager › SQL Server Network Configuration › Protocols › TCP/IP* (no hace falta habilitar acceso externo en el Firewall de Windows).
Apuntá el túnel al puerto de la instancia que sirve la base. La conexión no pide sólo lectura, así que un
listener de Availability Groups no la enruta a una réplica. Aun así, si un servidor responde al login con
enrutamiento o con un socio de conmutación por error, SqlClient abre otra conexión desde la Api hacia el
destino que indique: la red de la instalación es la que lo contiene.

---

## 3. Paso 2 — Crear el túnel y el Service Token en Cloudflare Zero Trust

Usá un túnel y un Service Token **distintos por instalación** (así revocar o rotar una instalación nunca afecta a otra):

1. **Crear el túnel:** en *Cloudflare Zero Trust › Networks › Tunnels*, creá un túnel `Cloudflared` para ese servidor y copiá su token de conector.
2. **Publicar la ruta TCP privada:** en la pestaña *Public Hostname* del túnel:
   - Subdominio dedicado (por ejemplo, `sql-nodo1.<dominio-operativo>`);
   - *Type*: `TCP`;
   - *URL*: `localhost:1433`.
3. **Bloquear el hostname con un Service Token:**
   - En *Access › Service Auth › Service Tokens*, creá un token para esa instalación y guardá `CF-Access-Client-Id` y `CF-Access-Client-Secret` (solo se muestra una vez).
   - En *Access › Applications › Add an application › Self-hosted*, protegé `sql-nodo1.<dominio-operativo>` con una única política de acción **Service Auth** (`Non Identity`) que permita **únicamente** ese Service Token. Sin ese token, nadie en internet puede atravesar el borde de Cloudflare hacia el puerto TCP.

---

## 3b. Paso 2b — Darle al SQL Server un certificado fijo

La conexión acepta sólo el certificado que subas en la pantalla («Fijar el certificado del servidor»,
[ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md)). El que SQL Server genera solo al arrancar
cambia en cada reinicio: con él, la prueba daría «Certificado distinto» después de cada reinicio. En una consola
PowerShell como Administrador en el servidor de SQL Server:

```powershell
# Un certificado autofirmado de diez años, para autenticar al servidor y con la clave en el equipo
$cert = New-SelfSignedCertificate -Subject "CN=<nombre_del_servidor>" -DnsName "<nombre_del_servidor>" `
  -CertStoreLocation Cert:\LocalMachine\My -Provider "Microsoft RSA SChannel Cryptographic Provider" `
  -KeyAlgorithm RSA -KeyLength 2048 -KeySpec KeyExchange -KeyExportPolicy NonExportable `
  -NotAfter (Get-Date).AddYears(10) -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.1")

# La parte pública, sin la clave privada: es el archivo que se sube en la pantalla
Export-Certificate -Cert $cert -FilePath "C:\Temp\<nombre_del_servidor>.cer"
$cert.Thumbprint   # la huella digital que muestra la pantalla después de subirlo
```

1. Dale a la cuenta del servicio de SQL Server permiso de lectura sobre la clave: en `certlm.msc`, *Personal ›
   Certificados*, clic derecho en el certificado › *Todas las tareas › Administrar claves privadas…*, y agregá
   `NT Service\MSSQLSERVER` (o `NT Service\MSSQL$<instancia>` en una instancia con nombre) con *Lectura*.
2. En *SQL Server Configuration Manager › Configuración de red de SQL Server › Protocolos de <instancia> ›
   Propiedades › Certificado*, elegí el certificado nuevo. *Forzar cifrado* puede quedar en *No*: la Api siempre lo pide.
3. Reiniciá el servicio de SQL Server y comprobá en su registro de errores que cargó el certificado («The certificate
   [Cert Hash(sha1) "…"] was successfully loaded for encryption»), con la misma huella.
4. En la pantalla, cargá la conexión con «Fijar el certificado del servidor» y subí el `.cer`. Llevá el archivo por un
   medio de confianza: es lo único que decide a qué servidor viaja la contraseña.

Cuando lo renueves o lo cambies, subí el nuevo con **Editar**: hasta entonces la prueba da «Certificado distinto», y
cambiarlo pide la contraseña del usuario de lectura.

---

## 4. Paso 3 — Instalar `cloudflared` como servicio en el Windows Server

En una consola PowerShell como Administrador dentro del servidor Windows donde corre SQL Server (Windows Server 2019/2022 o superior):

```powershell
# Instalar cloudflared (con winget o descargando el MSI oficial x64 desde Cloudflare)
winget install --id Cloudflare.cloudflared --exact --silent

# Registrar e iniciar el servicio de Windows con reconexión automática
cloudflared.exe service install <TOKEN_DEL_CONECTOR_DEL_TUNEL>

# Configurar recuperación automática del servicio ante cualquier caída
sc.exe failure cloudflared reset= 86400 actions= restart/5000/restart/5000/restart/5000
Get-Service cloudflared
```

Comprobá en el panel de Cloudflare que el túnel figure `HEALTHY`. No abras ningún puerto entrante en el router ni en Windows Defender Firewall.

---

## 5. Paso 4 — Probar desde tu máquina local antes de subir a Azure

En tu PC de desarrollo podés levantar la punta cliente del túnel hacia `127.0.0.1:14330` sin tocar la Container App:

```powershell
cloudflared access tcp `
  --hostname sql-nodo1.example.net `
  --url 127.0.0.1:14330
```

Antes de ejecutar el comando, cargá las credenciales de Access en las variables de entorno
`TUNNEL_SERVICE_TOKEN_ID` y `TUNNEL_SERVICE_TOKEN_SECRET`. Mientras siga abierto, levantá la aplicación con `aspire run`.
Configurá `Modules:ExternalDatabases:Enabled=true` y el anillo `ExternalDatabases:SecretProtection` en los
`user-secrets` de la Api. El anillo usa `InstallationId`, `ActiveKeyId` y `Keys:<ActiveKeyId>` (32 bytes aleatorios
codificados en Base64). Entrá a **Administración › Configuración › Bases externas**, registrá `127.0.0.1:14330` y pulsá
**Probar conexión** con las credenciales del usuario de lectura.

---

## 6. Paso 5 — Configurar el sidecar en la Container App de la instalación

1. Guardá `cf-access-client-id` y `cf-access-client-secret` como **Secrets** de la Container App de esa instalación.
2. En la definición de contenedores de esa Container App (automatizado por `docs/deploy/provision-azure.sh` cuando `MODULES_EXTERNAL_DATABASES_ENABLED=true` y se declara `EXTERNAL_DB_TUNNELS`), corre el contenedor sidecar `cloudflare/cloudflared` compartiendo el namespace de red local (`127.0.0.1`) con el contenedor `api`:
   - Recursos mínimos: `0.25 vCPU`, `0.5 Gi` RAM.
   - Comando para un túnel:
     ```text
     access tcp --hostname sql-nodo1.example.net --url 127.0.0.1:14330
     ```
   - Si la instalación conecta `N` servidores SQL Server (uno por sucursal), corre **un sidecar por túnel**, cada uno con su `cloudflared access tcp` en un puerto correlativo (`127.0.0.1:14330`, `127.0.0.1:14331`, … dentro del rango permitido `14330–14399`); un contenedor corre un solo proceso ([ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md)).
   - Declaralos como `EXTERNAL_DB_TUNNELS=sql-nodo1.example.net:14330,sql-nodo2.example.net:14331`.
     El provisionador genera el anillo propio de la instalación, carga referencias a los secretos como variables
     de entorno de los sidecars y conserva los demás contenedores. Usa Python 3 para armar la actualización.
     En una segunda ejecución conserva la clave activa del anillo. Mantené las claves anteriores mientras haya
     contraseñas guardadas con ellas.
     Si omitís la variable, conserva los túneles declarados anteriormente. Una lista vacía o apagar el módulo
     retira sus sidecars.
   - La imagen usa `2026.5.1` por la regresión de autenticación con token de servicio en versiones posteriores.
     [Seguimiento en Cloudflare](https://github.com/cloudflare/cloudflared/issues/1673).
   - Sumá los recursos de la API y de todos los sidecars al dimensionar cada réplica. El límite depende del
     perfil de trabajo de Container Apps. [Recursos de contenedores en Azure](https://learn.microsoft.com/en-us/azure/container-apps/containers).
3. En la web de esa instalación, entrá a **Administración › Configuración › Bases externas**, cargá cada conexión
   con `127.0.0.1` y su puerto local. Elegí «Fijar el certificado del servidor» y subí el `.cer` del
   [paso 2b](#3b-paso-2b--darle-al-sql-server-un-certificado-fijo). `Mandatory` o `Strict`, con el nombre del
   certificado, sólo sirven si el servidor tiene uno de una autoridad en la que confía la Api. Pulsá **Probar conexión**.

---

## 7. Cómo verificar el recorrido de una consulta

Hacé la comprobación desde el entorno del proceso que abre SQL. En la misma réplica, los contenedores de la
Container App comparten el acceso local. Otra Container App tiene su propio `127.0.0.1`, incluso en el mismo
entorno de Azure. Si un servicio independiente abre SQL, necesita una ruta habilitada desde su propia réplica.
La provisión de la API solo configura la plantilla de esa aplicación. No publiques el puerto TCP para compartirlo.

| Control | Qué confirma | Qué falta comprobar |
|---|---|---|
| Revisión con tráfico y réplica lista | El contenedor de la API y el del túnel iniciaron. | Que el proceso escuche donde apunta el consumidor. |
| Argumentos `access tcp`, escucha local y referencias de los dos secretos | El cliente usa la ruta y el puerto previstos. Revisá el inicio del proceso sin copiar destinos ni credenciales al informe. | La autorización de Access, el conector de la oficina y la llegada a SQL. |
| **Probar conexión** desde Bases externas | Con la salida de red restringida, valida desde la API el destino de esa revisión, el certificado, el ingreso y los permisos efectivos de lectura. | La conectividad de otro consumidor, su identidad y la exactitud de una consulta de negocio. |
| Consulta del consumidor final | Una lectura permitida devuelve el mismo dato que el ERP con igual filtro, unidad y período. | Probar revocación y caída en laboratorio, sin interrumpir el servicio real. |

Para un servidor MCP que consulta SQL, verificá también el resultado de la herramienta. El descubrimiento puede
seguir funcionando con SQL caído y una llamada puede devolver HTTP 200 con `isError: true`. No interpretes
ninguno de esos casos como una consulta satisfactoria ni como un saldo de cero.

## 8. Qué pasa si se corta internet en la oficina del servidor externo

- El resto de la aplicación en Azure (ingreso, administración, formularios locales, soporte, ARCA, WhatsApp) **sigue funcionando normal**: ningún arranque ni health check general de la Container App depende de la base externa.
- Las consultas en vivo hacia esa conexión cortan al cumplirse `CommandTimeoutSeconds` (`5–10 s`) con el error controlado `ExternalDatabases.Connection.Unavailable` sin bloquear hilos ni afectar otras conexiones activas.
- Cuando vuelve internet en la oficina, el servicio `cloudflared` del Windows Server reconecta solo en segundos sin intervención manual.
