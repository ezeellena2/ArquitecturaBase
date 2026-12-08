# Conectar una base SQL Server externa por túnel (`cloudflared`)

Estado: **receta operativa del módulo `ExternalDatabases`** ([plan maestro, Etapa 3](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#6-etapa-3--especificación-técnica-y-lienzo-2-modulesexternaldatabases-y-túnel-cloudflared)).

Cómo conectar una instalación en Azure (o tu máquina local de desarrollo) contra **uno o varios servidores SQL Server externos** —ya sea un servidor físico Windows en la red local de una oficina detrás de NAT/IP dinámica o un VPS Windows Server en cualquier proveedor— **sin abrir puertos entrantes en firewalls** y garantizando acceso exclusivo de solo lectura.

> **Regla de repositorios públicos:** jamás guardes nombres de clientes, dominios de túneles reales, IPs privadas o públicas, usuarios SQL, tokens de Cloudflare ni cadenas de conexión en archivos del repositorio. Todo valor real vive en Cloudflare Zero Trust, en los secretos de la Container App de esa instalación y cifrado con `ExternalDatabases:SecretProtection` en su base PostgreSQL.

---

## 1. Cómo viaja la conexión

```text
[Container App de la instalación]                        [Servidor Windows externo (LAN o VPS)]
 ┌──────────────────────────────┐                         ┌───────────────────────────────────┐
 │ Api (.NET)                   │                         │ Servicio Windows: cloudflared     │
 │  SqlClient ──► 127.0.0.1:14330 ──► Sidecar cloudflared ═══ TLS saliente (443) ◄═══         │
 │  (solo lectura)              │     (Service Token)     │   └──► 127.0.0.1:1433 (SQL Server)│
 └──────────────────────────────┘                         └───────────────────────────────────┘
```

- El servidor Windows del cliente **no abre el puerto `1433` ni ningún otro puerto entrante**: `cloudflared` abre conexiones salientes `443` hacia el borde de Cloudflare y las reconecta solo si cambia la IP o se corta internet.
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

**Importante:** no uses `sa` ni cuentas con `sysadmin`, `db_owner`, `db_datawriter` o `db_ddladmin`. Al pulsar **Probar conexión** en `Administración › Configuración › Bases externas`, el backend consulta los roles efectivos en SQL Server y **rechaza la conexión** (`ExternalDatabases.Connection.WritePrivilegeDetected`) si detecta cualquier privilegio de escritura.

Verificá también que SQL Server escuche TCP/IP localmente en `127.0.0.1:1433` desde *SQL Server Configuration Manager › SQL Server Network Configuration › Protocols › TCP/IP* (no hace falta habilitar acceso externo en el Firewall de Windows).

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
  --hostname sql-nodo1.<dominio-operativo> `
  --url 127.0.0.1:14330 `
  --id "<CF_ACCESS_CLIENT_ID>" `
  --secret "<CF_ACCESS_CLIENT_SECRET>"
```

Mientras ese comando esté abierto, levantá la aplicación con `aspire run` (con `Modules:ExternalDatabases:Enabled = true` en `user-secrets`), entrá a `Administración › Configuración › Bases externas`, registrá `Host = 127.0.0.1` y `Puerto = 14330` con el usuario `<usuario_lectura>` y pulsá **Probar conexión**.

---

## 6. Paso 5 — Configurar el sidecar en la Container App de la instalación

1. Guardá `cf-access-client-id` y `cf-access-client-secret` como **Secrets** de la Container App de esa instalación.
2. En la definición de contenedores de esa Container App (automatizado por `docs/deploy/provision-azure.sh` cuando `MODULES_EXTERNAL_DATABASES_ENABLED=true` y se declara `EXTERNAL_DB_TUNNELS`), corre el contenedor sidecar `cloudflare/cloudflared` compartiendo el namespace de red local (`127.0.0.1`) con el contenedor `api`:
   - Recursos mínimos: `0.25 vCPU`, `0.5 Gi` RAM.
   - Comando para un túnel:
     ```text
     access tcp --hostname <hostname> --url 127.0.0.1:14330 --id <secretref:cf-access-client-id> --secret <secretref:cf-access-client-secret>
     ```
   - Si la instalación conecta `N` servidores SQL Server (uno por sucursal), corre **un sidecar por túnel**, cada uno con su `cloudflared access tcp` en un puerto correlativo (`127.0.0.1:14330`, `127.0.0.1:14331`, … dentro del rango permitido `14330–14399`); un contenedor corre un solo proceso ([ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md)).
3. En la web de esa instalación, entrá a `Administración › Configuración › Bases externas`, cargá cada conexión apuntando a `127.0.0.1` y su puerto local, elegí el modo TLS correspondiente (`TrustTunnelServerCertificate` si el SQL Server interno tiene certificado autofirmado detrás del túnel ya cifrado, o `Mandatory`/`Strict` con «Nombre del certificado» (`HostNameInCertificate`) si tiene un certificado válido, porque el host `127.0.0.1` nunca coincide con él) y verificá con **Probar conexión**.

---

## 7. Qué pasa si se corta internet en la oficina del servidor externo

- El resto de la aplicación en Azure (ingreso, administración, formularios locales, soporte, ARCA, WhatsApp) **sigue funcionando normal**: ningún arranque ni health check general de la Container App depende de la base externa.
- Las consultas en vivo hacia esa conexión cortan al cumplirse `CommandTimeoutSeconds` (`5–10 s`) con el error controlado `ExternalDatabases.Connection.Unavailable` sin bloquear hilos ni afectar otras conexiones activas.
- Cuando vuelve internet en la oficina, el servicio `cloudflared` del Windows Server reconecta solo en segundos sin intervención manual.
