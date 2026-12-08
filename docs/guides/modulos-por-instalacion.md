# Módulos por instalación (`Modules:<Módulo>:Enabled`)

Estado: **especificación operativa del [plan maestro](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md)** (rige a partir de su Etapa 1).

Cómo encender o apagar cualquiera de los módulos opcionales de la plantilla **por instalación desplegada**, usando la misma imagen Docker y el mismo bundle de migraciones en todos los entornos ([producción por cliente](../plans/2026-11-27-produccion-por-cliente.md), `PR3`).

## 1. Dos niveles que no se pisan

1. **Qué está contratado en la instalación (despliegue):** lo fija el operador de infraestructura con `Modules:<Módulo>:Enabled = true | false` en las variables de entorno de esa Container App (o en `user-secrets` en local).
2. **Qué está activo puertas adentro (administración web):** dentro de cada módulo que la instalación tiene en `true`, el administrador de la empresa configura, pausa o habilita sus opciones según sus permisos (`Roles`). Nunca puede encender desde la web un módulo que el despliegue dejó en `false`.

## 2. Catálogo de módulos opcionales

| Módulo (`Modules/<Módulo>`) | Clave de configuración | Variable de entorno (Azure / Docker) | Default en `appsettings.json` | Token en `installedFeatures` | Requiere anillo `SecretProtection` al prenderse |
|---|---|---|---|---|---|
| WhatsApp | `Modules:WhatsApp:Enabled` | `Modules__WhatsApp__Enabled` | `true` | `whatsapp` | No (usa secretos de Meta cuando se configura el número) |
| Formularios (`BusinessForms`) | `Modules:BusinessForms:Enabled` | `Modules__BusinessForms__Enabled` | `true` | `forms` (y `form-library`) | No |
| Inteligencia artificial (`ArtificialIntelligence`) | `Modules:ArtificialIntelligence:Enabled` | `Modules__ArtificialIntelligence__Enabled` | `true` | `assistant` | Sí (`ArtificialIntelligence:SecretProtection`, [ADR 0014](../decisions/0014-credenciales-de-ia-fuera-de-la-base.md)) |
| ARCA (`Arca`) | `Modules:Arca:Enabled` | `Modules__Arca__Enabled` | `true` | `arca` | Sí (`Arca:SecretProtection`, [ADR 0023](../decisions/0023-arca-como-modulo-opcional.md)) |
| Soporte (`Helpdesk`) | `Modules:Helpdesk:Enabled` | `Modules__Helpdesk__Enabled` | `true` | `helpdesk` | No (usa credenciales de Jira del despliegue, [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md)) |
| Bases externas (`ExternalDatabases`, Etapa 3) | `Modules:ExternalDatabases:Enabled` | `Modules__ExternalDatabases__Enabled` | `false` | `external-databases` | Sí (`ExternalDatabases:SecretProtection`) |
| Conexiones MCP (`Mcp`, Etapa 4) | `Modules:Mcp:Enabled` | `Modules__Mcp__Enabled` | `false` | `mcp` | Sí (`Mcp:SecretProtection`) |

> **Por qué los módulos nuevos arrancan en `false` en `appsettings.json`:** así un despliegue automático de imagen sobre instalaciones ya existentes no exige secretos ni anillos nuevos al arrancar (`ValidateOnStart`). Solo las instalaciones que contratan `ExternalDatabases` o `Mcp` los pasan a `true` junto con su anillo.

## 3. Qué pasa cuando un módulo está en `false`

- **Composición y arranque (`Program.cs`):** no se ejecutan `Add<Módulo>Application()`, `Add<Módulo>Infrastructure()` ni `Add<Módulo>Api()`. No corren sus `ValidateOnStart`, sus `HealthChecks` ni sus `IHostedService` / workers.
- **Rutas HTTP y OpenAPI:** una convención del núcleo (`DisabledModuleRouteConvention`, [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md)) quita los controllers de `ArquitecturaBase.Api.Modules.<Módulo>.*`. Cualquier llamado a sus rutas devuelve `404 ProblemDetails` y no figuran en `/openapi/v1.json`.
- **Permisos efectivos ([ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md)):** al no registrarse su `IPermissionCatalogSource`, sus permisos desaparecen de `Administración › Roles` y de `/api/auth/me` (aunque un rol antiguo conserve filas en `RolePermissions`, no son permisos efectivos).
- **Canales del núcleo:** quedan activos los adaptadores neutros `Disabled*` / `Unavailable*` de `Application/Channels/`. Los demás módulos siguen funcionando sin errores (por ejemplo, `BusinessForms` y el asistente en `Inicio` funcionan completos con `Modules:WhatsApp:Enabled = false`).
- **Interfaz web (`ArquitecturaBaseFront`):** `/api/presentation` omite el token de `installedFeatures`; el menú lateral, las pestañas de `Configuración`, las menciones transversales (como ingreso/chat de WhatsApp en `Perfil` y `Usuarios`, o zonas de `Consumo`) se ocultan, y entrar a mano por URL a una pantalla del módulo muestra `404` (`NotFoundPage`).
- **Base de datos y migraciones:** la cadena de migraciones de PostgreSQL es **única** para todas las instalaciones. Apagar un módulo con `Enabled = false` **no borra sus tablas**: quedan vacías e inactivas, de modo que prender el módulo más adelante solo requiere pasar la variable a `true` (y cargar su anillo si corresponde).
  - Si en cambio estás clonando la plantilla para un **proyecto derivado propio** que nunca va a incluir ese código, usá las guías de retirada física: [quitar WhatsApp](quitar-whatsapp.md), [quitar IA](quitar-ia.md), [quitar ARCA](quitar-arca.md) o [quitar Soporte](quitar-soporte.md).

## 4. Cómo probar combinaciones en local

Usá `dotnet user-secrets` sobre `src/ArquitecturaBase.Api` para no ensuciar archivos versionados:

```powershell
# Ejemplo 1: probar una instalación sin WhatsApp y con Formularios, IA y Conexiones MCP
dotnet user-secrets set "Modules:WhatsApp:Enabled" "false" --project src/ArquitecturaBase.Api
dotnet user-secrets set "Modules:Mcp:Enabled" "true" --project src/ArquitecturaBase.Api

# Volver a los valores por defecto de la plantilla
dotnet user-secrets remove "Modules:WhatsApp:Enabled" --project src/ArquitecturaBase.Api
dotnet user-secrets remove "Modules:Mcp:Enabled" --project src/ArquitecturaBase.Api
```

Si activás en local `ExternalDatabases` o `Mcp`, cargá también su anillo de prueba en `user-secrets` (con el mismo formato de claves de 256 bits en Base64 que `ArtificialIntelligence:SecretProtection` y `Arca:SecretProtection`).

## 5. Cómo configurarlo por instalación en Azure

### Al aprovisionar una instalación (`docs/deploy/provision-azure.sh`)

Definí las banderas de los módulos contratados antes de correr el script (solo hace falta declarar las que cambian respecto del default):

```bash
# Ejemplo: instalación con Formularios, IA, ARCA, Bases externas y MCP, pero SIN WhatsApp
export MODULES_WHATSAPP_ENABLED=false
export MODULES_EXTERNAL_DATABASES_ENABLED=true
export MODULES_MCP_ENABLED=true
```

El script configura las variables `Modules__<Modulo>__Enabled` en la Container App y genera/guarda en Container App Secrets únicamente los anillos `SecretProtection` de los módulos habilitados.

### Al prender o apagar un módulo en una Container App existente

```bash
# Apagar WhatsApp en una instalación existente
az containerapp update \
  --name "<container-app>" \
  --resource-group "<resource-group>" \
  --set-env-vars "Modules__WhatsApp__Enabled=false"
```

> **Antes de apagar `WhatsApp` en una instalación que ya tenía usuarios:** verificá como indica [quitar WhatsApp](quitar-whatsapp.md#antes-de-empezar) que ninguna cuenta activa tenga únicamente teléfono y carezca de correo electrónico o Google vinculado, porque sin el módulo no se envían códigos de ingreso por WhatsApp.
