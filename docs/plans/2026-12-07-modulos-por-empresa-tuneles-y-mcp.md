# Plan maestro: interruptores de módulos por instalación, diagnóstico de WhatsApp, bases externas por túnel y conexiones MCP

Fecha: **2026-12-07**  
Estado: **propuesta lista para revisión de diseño (lienzos en Claude) e implementación por etapas**.

## 1. Objetivo y alcance

Extender la plantilla como **producto 100 % genérico, neutral y configurable por instalación**, conservando los dos repositorios públicos actuales (`ArquitecturaBase` y `ArquitecturaBaseFront` en GitHub Free, sin nombres de clientes, sistemas de terceros, IPs, puertos ni secretos en Git) para resolver cuatro capacidades reutilizables en cualquier empresa:

1. **Etapa 1 — Interruptor uniforme de módulos por instalación (`Modules:<Módulo>:Enabled`):** poder encender o apagar en el despliegue de cada instalación **cualquiera** de los módulos opcionales (`WhatsApp`, `BusinessForms`, `ArtificialIntelligence`, `Arca`, `Helpdesk`, y los dos nuevos `ExternalDatabases` y `Mcp`) mediante variables de entorno, ocultando por completo sus rutas HTTP (`404 ProblemDetails` y fuera de OpenAPI), sus permisos efectivos, sus workers y sus menús o menciones transversales en el SPA.
2. **Etapa 2 — Diagnóstico de conexión en `Administración › Configuración › WhatsApp`:** sumar una zona de solo lectura al tope de `/configuracion/whatsapp` que muestre el estado real del número, `PhoneNumberId`, `WabaId`, `app_id` de Meta (`/debug_token`), webhook suscripto, plantillas aprobadas y presencia booleana de cada secreto (`Cargado` / `Falta`), manteniendo los secretos fuera de PostgreSQL.
3. **Etapa 3 — Módulo opcional `Modules/ExternalDatabases` y receta única de túnel TCP (`cloudflared`):** permitir que cualquier instalación registre, cifre con anillo externo (`ADR 0014`) y pruebe desde la web `1..N` conexiones SQL Server externas de solo lectura (`db_datareader` comprobado al probar), alcanzadas de forma uniforme a través de un túnel saliente `cloudflared` en el servidor Windows del cliente (físico en LAN o VPS en la nube) y un sidecar `cloudflared access tcp` en su Container App.
4. **Etapa 4 — Módulo opcional `Modules/Mcp` (`MCP-1`, consultas en Inicio):** permitir que el administrador de una instalación registre servidores `MCP Streamable HTTP` externos, descubra sus herramientas (`tools/list`), redacte descripciones confiables y habilite hasta cuatro herramientas escalares de lectura (`mcp.tool@1`) para responder preguntas en vivo desde el asistente en `Inicio` (`/`).

---

## 2. Mapa documental y reparto de trabajo (Claude + usuario + Antigravity)

Siguiendo [`docs/AGENTS.md`](../AGENTS.md), la [auditoría documental](../guides/auditar-documentacion.md), el [fundamento visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md) y [programar con Antigravity](../guides/programar-con-antigravity.md):

| Tipo de documento | Carpeta | Cuándo se escribe y quién lo hace |
|---|---|---|
| Plan maestro y especificaciones por etapa | `docs/plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md` | **Ahora** (este documento). Se retira a `docs/history/README.md` recién al cerrar las 4 etapas. |
| Guías operativas repetibles | `docs/guides/modulos-por-instalacion.md` y `docs/guides/conectar-base-externa-por-tunel.md` | **Ahora**, listas para operar instalaciones y túneles, y actualizadas si cambia algún flag en código. |
| Decisiones estructurales (ADR `0040`–`0042`) | `docs/decisions/0040-*.md`, `0041-*.md`, `0042-*.md` + `docs/decisions/README.md` | Redactados en la **sección 3** de este plan; se guardan como ADR aceptados antes del primer commit de código de su etapa. |
| Tableros visuales (3 lienzos) | Artifact privado de Claude (`Sistema visual — ArquitecturaBase`) → `ArquitecturaBaseFront/docs/design/*.md` + `.artifacts/antigravity/<etapa>/*.png` | **Claude** dibuja los 3 tableros con la biblioteca `ArquitecturaBase UI`, **el usuario elige** cada variante y Claude registra la especificación elegida en `docs/design/`. |
| Reglas funcionales de área e instrucciones locales | `docs/features/*.md`, `AGENTS.md` / `CLAUDE.md` por carpeta y mapas de instrucciones | **Junto con el código de cada etapa** (nunca antes de implementar, para no mezclar propuestas con reglas vigentes). |

### Orden de ejecución recomendado

1. **En paralelo desde hoy:**
   - **Claude** revisa los 3 ADR propuestos y dibuja en el Artifact los **3 lienzos** especificados en las secciones 5, 6 y 7 (`Lienzo 1: Configuración › WhatsApp · Zona Conexión`, `Lienzo 2: Configuración › Bases externas`, `Lienzo 3: Configuración › Conexiones MCP`).
   - **Antigravity** programa la **Etapa 1** recién con **MW7 terminado** (AB-300, el cierre; MW8 es el multitenant y no hace falta esperarlo) ([mensajería con Wolverine y Hangfire](2026-11-27-produccion-por-cliente.md#mensajería-con-wolverine-y-jobs-con-hangfire-mw-2026-12-07)): toca `Program.cs` y los registros de cada módulo, que MW está cambiando, y su «apagado no registra handlers ni jobs» depende de cómo cierre MW. No necesita lienzo: el interruptor `Modules:<Módulo>:Enabled` no introduce ninguna pantalla nueva, sólo apaga lo no instalado.
2. Una vez elegidos y registrados los tableros en `ArquitecturaBaseFront/docs/design/`:
   - **Antigravity** programa la **Etapa 2** (zona «Conexión» de WhatsApp), la **Etapa 3** (`Modules/ExternalDatabases` + `src/features/external-databases` + soporte de sidecar en `provision-azure.sh`) y la **Etapa 4** (`Modules/Mcp` + `src/features/mcp` + arnés mock de calificación).

---

## 3. Etapa 0 — Decisiones de arquitectura (ADR propuestos antes de codificar)

> **Aceptados el 2026-12-07** como [0040](../decisions/0040-modulos-habilitados-por-instalacion.md), [0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) y [0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md), con los ajustes de la revisión: la convención de rutas en lugar del `IControllerFeatureProvider`, los permisos efectivos de SQL (`fn_my_permissions`), un sidecar por túnel, `HostNameInCertificate`, el puerto hacia el módulo recién con su primer consumidor, el tope de herramientas en Configuración, la comparación del esquema antes de invocar y la exclusión de lecturas sensibles en los dos sentidos. Lo que sigue es el borrador; **mandan los ADR**.

El índice actual llega hasta el [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md). Antes de tocar código se formalizan tres ADR nuevos con el formato canónico de [`docs/decisions/README.md`](../decisions/README.md):

### ADR 0040 (propuesto) — Habilitación de módulos opcionales por instalación (`Modules:<Módulo>:Enabled`)

- **Estado:** Propuesta, 2026-12-07 (enmienda el [ADR 0007](../decisions/0007-whatsapp-como-modulo-opcional.md) y precisa `MO1-B` del [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md)).
- **Contexto:** La plantilla despliega la misma imagen Docker y el mismo bundle de migraciones en múltiples instalaciones independientes ([producción por cliente](2026-11-27-produccion-por-cliente.md), `PR3`). Hasta hoy, la única forma de que un módulo opcional no registrara sus controllers, permisos ni anillos obligatorios (`ValidateOnStart`) era borrar sus carpetas y generar una migración de retirada (`quitar-*.md`), lo que rompería la imagen única entre instalaciones que contratan subconjuntos distintos de módulos. A su vez, `MO1-B` (ADR 0033) descartó una capa de instalación para procesos internos de un módulo ya disponible, pero no resolvió qué módulos están contratados en el despliegue.
- **Decisión:** Cada módulo opcional de `Modules/<Módulo>` se compone en `Program.cs` solo cuando `Modules:<Módulo>:Enabled` es `true`. Coexisten dos niveles: **el despliegue de la instalación** fija qué módulos están contratados (`Modules:<Módulo>:Enabled`), y **puertas adentro de cada módulo habilitado** el administrador de la empresa prende, pausa o configura sus funciones según sus permisos (`MO1-B`).
- **Consecuencias:**
  - Los cinco módulos actuales (`WhatsApp`, `BusinessForms`, `ArtificialIntelligence`, `Arca`, `Helpdesk`) traen `Enabled = true` por defecto en `appsettings.json` para conservar compatibilidad total; los módulos opcionales nuevos que requieren anillo de cifrado propio (`ExternalDatabases`, `Mcp`) traen `Enabled = false` por defecto en `appsettings.json` para que actualizar la imagen en instalaciones existentes no exija secretos nuevos al arrancar.
  - Con `Enabled = false`, el módulo no registra servicios, opciones con `ValidateOnStart`, `IHostedService`, permisos (`IPermissionCatalogSource`), capacidades del SPA (`IClientCapabilitySource`) ni controllers MVC (`404 ProblemDetails`, fuera de OpenAPI).
  - El esquema de EF Core y la cadena de migraciones siguen siendo únicos para toda la imagen: apagar un módulo por configuración deja sus tablas vacías e inactivas, permitiendo encenderlo en el futuro sin bifurcar migraciones. La retirada física (`quitar-*.md`) se conserva únicamente para proyectos derivados que clonan la plantilla.
- **Alternativas descartadas:**
  - *Una imagen o rama por combinación de módulos:* multiplica builds, bundles y mantenimiento de CI/CD.
  - *Ocultar solo en el menú del front dejando registrados controllers y `ValidateOnStart` en el back:* obliga a aprovisionar anillos de cifrado de módulos no contratados y deja rutas activas en la API.

### ADR 0041 (propuesto) — Módulo opcional `ExternalDatabases` de solo lectura y túnel TCP local

- **Estado:** Propuesta, 2026-12-07 (complementa el [ADR 0014](../decisions/0014-credenciales-de-ia-fuera-de-la-base.md) y acota su relación con el [ADR 0019](../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md)).
- **Contexto:** Distintas instalaciones necesitan leer datos de uno o varios servidores SQL Server externos (por ejemplo, bases de sistemas de gestión alojadas en servidores Windows físicos en una oficina o en VPS Windows en la nube) sin abrir puertos entrantes en firewalls del cliente ni escribir código específico por empresa. El ADR 0019 descartó SQL libre escrito por usuarios para catálogos internos, pero hace falta una pieza genérica y segura de infraestructura que administre las conexiones externas de solo lectura y su transporte por túnel.
- **Decisión:** Crear el módulo opcional `Modules/ExternalDatabases` para administrar y probar `1..N` conexiones SQL Server de solo lectura por instalación, cifrando sus credenciales en PostgreSQL con un anillo externo propio (`ExternalDatabases:SecretProtection`, AES-256-GCM según ADR 0014), verificando en cada prueba que el usuario SQL carezca de permisos de escritura, y estandarizando el transporte remoto mediante un túnel saliente `cloudflared` en el servidor Windows de origen y un sidecar `cloudflared access tcp` en `127.0.0.1` dentro de la Container App.
- **Consecuencias:**
  - Ni el código ni Git conocen topologías de clientes: una instalación con una base, una con tres sucursales o una en un VPS usan la misma pantalla y el mismo módulo.
  - El usuario SQL debe ser exclusivamente de lectura (`db_datareader`); `Probar conexión` rechaza credenciales con `sysadmin`, `db_owner`, `db_datawriter` o `db_ddladmin` (`ApplicationIntent=ReadOnly` por sí solo no impide escrituras).
  - En producción, el host permitido se restringe a `127.0.0.1` en el rango de puertos locales del sidecar (o a hosts autorizados explícitamente en opciones del despliegue), bloqueando metadatos de nube (`169.254.169.254`) y los propios motores PostgreSQL/Redis de la aplicación.
  - Esta etapa **no** habilita SQL libre arbitrario: expone un puerto neutro en `Application/Interfaces/Channels/` para futuros orígenes externos parametrizados (como [catálogos con orígenes externos](2026-10-21-catalogos-con-origenes-externos.md) y lecturas acotadas del asistente).
- **Alternativas descartadas:**
  - *Tailscale en modo `userspace-networking` dentro de Container Apps Consumption:* sin `/dev/net/tun` solo expone proxy SOCKS5/HTTP, incompatible de forma nativa con `Microsoft.Data.SqlClient`.
  - *VPN site-to-site por cliente o puertos `1433` abiertos a internet:* alto costo fijo en Azure, fragilidad ante enlaces dinámicos y superficie de ataque inaceptable.
  - *Guardar cadenas de conexión en variables de entorno fijas sin módulo web:* impide dar de alta o probar múltiples conexiones por sucursal desde la administración y obliga a redesplegar para diagnosticar fallas.

### ADR 0042 (propuesto) — Módulo opcional `Mcp` con capacidades externas gobernadas para el asistente en Inicio

- **Estado:** Propuesta, 2026-12-07 (enmienda el [ADR 0017](../decisions/0017-inicio-asistente-y-operaciones-durables.md) y el [ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md)).
- **Contexto:** Los ADR 0017 y 0020 dejaron servidores MCP externos fuera del alcance inicial para evitar ejecución de herramientas no gobernadas, prompt injection desde descripciones remotas y exfiltración cruzada con datos internos. Hoy hace falta que una instalación pueda conectar servidores `MCP Streamable HTTP` externos para consultas de lectura en el asistente de `Inicio` (`/`) sin relajar las invariantes de seguridad del motor de IA.
- **Decisión:** Crear el módulo opcional `Modules/Mcp` que registra servidores `MCP Streamable HTTP` por HTTPS con credenciales cifradas mediante `Mcp:SecretProtection` (ADR 0014), descubre sus herramientas a pedido del administrador y publica hasta cuatro herramientas escalares de solo lectura por instalación como una familia de capacidad registrada en código (`mcp.tool@1`) a través de `IAssistantCapabilitySource`, disponible **únicamente en `Inicio` (`/`)**.
- **Consecuencias:**
  - Se preserva `I4`: cada herramienta habilitada sella `(connectionId, toolName, schemaSha256)`; si el servidor externo cambia el esquema de entrada, la invocación se bloquea hasta que un administrador la revise y re-apruebe.
  - El modelo LLM recibe **únicamente la descripción escrita por el administrador** y un esquema plano de parámetros escalares/enum acotados; jamás recibe texto libre de `tools/list` del servidor remoto.
  - La respuesta de `mcp.tool@1` se marca como dato externo no confiable: no puede disparar propuestas de escritura y excluye en el mismo turno capacidades que lean datos internos sensibles de la instalación. No se ofrece en WhatsApp (`OfferedInHome = true` exclusivo).
  - El transporte aplica anti-SSRF estricto: solo HTTPS, sin redirecciones (`AllowAutoRedirect = false`), resolución DNS con bloqueo de rangos privados, loopback y link-local/`169.254.169.254`, y topes duros de tiempo y tamaño de respuesta.
- **Alternativas descartadas:**
  - *Conectar el LLM directamente al servidor MCP remoto o exponer todas las herramientas descubiertas:* rompe `I4`, expone descripciones remotas a prompt injection y satura el presupuesto de herramientas del modelo.
  - *Habilitar herramientas MCP en WhatsApp o con efectos de escritura en la primera etapa:* amplía el riesgo a interlocutores externos y efectos mutables sin confirmación de pantalla.

---

## 4. Etapa 1 — Especificación técnica: interruptor uniforme `Modules:<Módulo>:Enabled`

**Requiere lienzo:** **No** (no crea pantallas ni controles nuevos; oculta limpiamente los módulos apagados). Se puede programar de inmediato.

### 4.1. Claves de configuración y valores por defecto

En `src/ArquitecturaBase.Api/appsettings.json`:

```json
"Modules": {
  "WhatsApp": { "Enabled": true },
  "BusinessForms": { "Enabled": true },
  "ArtificialIntelligence": { "Enabled": true },
  "Arca": { "Enabled": true },
  "Helpdesk": { "Enabled": true },
  "ExternalDatabases": { "Enabled": false },
  "Mcp": { "Enabled": false }
}
```

- En `Program.cs`, un método local o extensión `builder.Configuration.IsModuleEnabled("<Módulo>", defaultValue)` decide si se ejecuta el bloque `Add<Módulo>Application().Add<Módulo>Infrastructure(...).Add<Módulo>Api()`.
- Los canales de respaldo del núcleo en `Application/DependencyInjection.cs` (`Disabled*` / `Unavailable*` con `TryAdd*`) quedan activos automáticamente cuando un módulo no se compone:
  - Sin `WhatsApp`: `UnavailableWhatsAppLoginCodeSender`, `DisabledWhatsAppInvitationSender`, `DisabledPhoneNumberVerificationNotifier`; `LoginMethodsService` y `PhoneNumberLinker` reportan canal no disponible sin errores `500`.
  - Sin `BusinessForms`: los puertos `IStructured*` del núcleo conservan sus implementaciones vacías/deshabilitadas; `ArtificialIntelligence` y `WhatsApp` siguen funcionando sin formularios.
  - Sin `ArtificialIntelligence`: `GET /api/presentation` no incluye `"assistant"` en `installedFeatures` y `AuthenticatedHome` muestra `DashboardPage`.
  - Sin `Arca`: no se exige `Arca:SecretProtection`, no corren los workers ni el chequeo de Chromium, y `BusinessForms` opera sin el emisor `ArcaStructuredRecordIssuer` ni los catálogos de padrón.
  - Sin `Helpdesk`: no corren los envíos a Jira ni se ofrece «Reportar el problema» en avisos de error.

### 4.2. Filtro genérico de controllers MVC para módulos apagados

**Hallazgo verificado en `src/ArquitecturaBase.Api/DependencyInjection.cs` (línea 59):** `services.AddControllers()` escanea todo el ensamblado `ArquitecturaBase.Api.dll`. Si `Program.cs` omite `Add<Módulo>Api()`, MVC registra igualmente sus controllers pero sin sus servicios ni sus políticas de `RateLimiter`, provocando `500` y rompiendo la generación de OpenAPI.

**Solución ([ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md), punto 2):**
- Un `IApplicationModelConvention` del núcleo en `src/ArquitecturaBase.Api/Hosting/` (`DisabledModuleRouteConvention`), la misma forma que `ConditionalWhatsAppRouteConvention` y `ConditionalHelpdeskRouteConvention`, que siguen para «prendido sin configurar».
- Lee `Modules:<Módulo>:Enabled` con el mismo ayudante `IsModuleEnabled` que usa `Program.cs` (una sola fuente, sin registro aparte) y quita los controllers de `ArquitecturaBase.Api.Modules.<Módulo>` de todo módulo apagado.
- Resultado: toda petición a rutas de un módulo apagado responde `404 ProblemDetails` (vía `UseStatusCodePages`) y desaparece de `/openapi/v1.json`.

### 4.3. Costuras del SPA (`ArquitecturaBaseFront`)

1. **Tokens uniformes en `installedFeatures` (`GET /api/presentation`):**
   - Mantener los existentes: `"whatsapp"`, `"forms"`, `"form-library"`, `"assistant"`, `"helpdesk"`.
   - Agregar `ArcaClientCapabilitySource` (`"arca"`) en `Modules/Arca` (y en Etapas 3 y 4 `"external-databases"` y `"mcp"`).
2. **Guardia de ruta por módulo en `src/auth/ProtectedRoute.tsx` y `src/app/routes.tsx`:**
   - Añadir la prop opcional `feature?: string` a `ProtectedRoute`: si `presentation.data` ya cargó y `!presentation.data.installedFeatures.includes(feature)`, renderiza `NotFoundPage` (404 dentro del caparazón).
   - Aplicar `feature` en `routes.tsx` a las rutas de módulos que dependen de permisos del núcleo (`settings.manage`):
     - `/configuracion/whatsapp` (`feature="whatsapp"`);
     - `/configuracion/formularios` (`feature="forms"`);
     - `/configuracion/soporte` (`feature="helpdesk"`).
3. **Wrappers del caparazón y navegación:**
   - En `src/app/FormOverviewShell.tsx`: condicionar `enabled` y `documentsEnabled` a `presentation.data?.installedFeatures?.includes("forms") === true` (alineándolo con `FormMenuShell.tsx` y `UserDataSectionShell.tsx`).
   - En `src/layouts/navigation.ts`: agregar `feature: "arca"` a `navigation.arca`, `feature: "assistant"` a `navigation.ai` y `navigation.businessInformation`, `feature: "forms"` a `navigation.personData` y a los enlaces de `forms`, y `feature: "whatsapp"` a los enlaces de `whatsapp` (defensa en profundidad junto con `IPermissionCatalog`).
4. **Pantallas transversales cuando `WhatsApp` está apagado (`!installedFeatures.includes("whatsapp")`):**
   - `src/features/profile/pages/ProfilePage.tsx`: no renderizar `WhatsAppChatCard` y en `LoginMethodsCard` ocultar el método de código por WhatsApp si no está disponible.
   - `src/features/users/components/UserFormDialog.tsx` (y edición de usuario): no ofrecer envío de invitación o ingreso por WhatsApp cuando el módulo no está instalado.
   - `src/features/business-forms`: ocultar referencias visuales o selectores de envío por flujo de WhatsApp cuando `"whatsapp"` no está en `installedFeatures`, manteniendo intactos el diseño, la carga web, los PDFs, las aprobaciones y el asistente en `Inicio` (`/`).

### 4.4. Despliegue (`docs/deploy/provision-azure.sh`)

- Incorporar variables opcionales con defaults compatibles:
  - `MODULES_WHATSAPP_ENABLED` (default `true`)
  - `MODULES_BUSINESS_FORMS_ENABLED` (default `true`)
  - `MODULES_AI_ENABLED` (default `true`)
  - `MODULES_ARCA_ENABLED` (default `true`)
  - `MODULES_HELPDESK_ENABLED` (default `true`)
  - `MODULES_EXTERNAL_DATABASES_ENABLED` (default `false`)
  - `MODULES_MCP_ENABLED` (default `false`)
- Si un módulo con anillo (`AI`, `ARCA`, `EXTERNAL_DATABASES`, `MCP`) o credenciales (`WHATSAPP`, `HELPDESK`) está en `false`, el script inyecta `Modules__<Modulo>__Enabled=false` en la Container App y no exige ni aprovisiona sus secretos.

### 4.5. Pruebas de la Etapa 1

- **Backend (`IntegrationTests` + `ArchitectureTests`):**
  - `DisabledModuleIntegrationTests`: levanta `WebApplicationFactory` apagando de a uno cada módulo (`Modules:<Módulo>:Enabled = false`, sin su anillo `SecretProtection` en los que lo usan) y verifica arranque limpio, `404 ProblemDetails` en sus rutas, ausencia en OpenAPI, ausencia de permisos en `/api/auth/me` y `/api/roles/permissions`, ausencia de su token en `/api/presentation` y ausencia de sus `IHostedService`.
  - Caso combinado clave: `Modules:WhatsApp:Enabled = false` con `BusinessForms` + `ArtificialIntelligence` + `Arca` en `true`, verificando que formularios web y asistente en `Inicio` funcionan de punta a punta.
- **Frontend (`Vitest` + `Playwright`):**
  - Tests unitarios de `ProtectedRoute`, `navigation`, `AuthenticatedHome`, `FormOverviewShell`, `ProfilePage` y `UsagePage` variando `installedFeatures`.
  - Escena visual del caparazón y perfil sin `"whatsapp"` en `installedFeatures`.

---

## 5. Etapa 2 — Especificación técnica y Lienzo 1: zona «Conexión» en `Configuración › WhatsApp`

**Requiere lienzo:** **Sí — Lienzo 1** (ampliación de pantalla existente `/configuracion/whatsapp`, según `RF1` de `visual-baseline.md`).

### 5.1. Contrato de backend

- Los secretos (`AccessToken`, `AppSecret`, `WebhookVerifyToken`) **permanecen en secretos de entorno** (un System User de Meta por instalación con alcance exclusivo a su WABA). Nunca se leen desde la base ni se devuelven en respuestas HTTP.
- Nuevo endpoint de diagnóstico de solo lectura en `src/ArquitecturaBase.Api/Modules/WhatsApp/Controllers/`:
  - `GET /api/whatsapp/settings/connection` — requiere `[HasPermission(Permissions.SettingsManage)]`.
  - `POST /api/whatsapp/settings/connection/check` (o parámetro de refresco explícito con cuota de `RateLimiter` por operador) para volver a consultar a Meta a pedido.
- Respuesta `WhatsAppConnectionStatusResponse`:
  - `state`: `"connected"` | `"not_configured"` | `"degraded"`
  - `displayPhoneNumber`: texto formateado o `null`
  - `verifiedBusinessName`: nombre verificado del número en Meta o `null`
  - `phoneNumberId`: identificador configurado o `null`
  - `wabaId`: identificador de cuenta comercial o `null`
  - `graphApiVersion`: versión activa (ej. `"v25.0"`)
  - `metaAppId` y `metaAppName`: obtenidos vía `GET /{version}/debug_token?input_token={token}&access_token={token}` (`data.app_id`, `data.application`), o `null` si falta token
  - `webhookCallbackUrl`: URL reportada por `webhook_configuration` del número/WABA en Meta, o `null`
  - `secrets`: presencia booleana (`hasAccessToken`, `hasAppSecret`, `hasWebhookVerifyToken` — jamás valores ni sufijos)
  - `templates`: lista con estado en Meta (`approved`, `pending`, `rejected`, `missing`, `unknown`) para las plantillas configuradas (`LoginCode`, `Invitation`)
  - `checkedAtUtc`: instante UTC de la comprobación (`TimeProvider`)
  - `issueCode`: código estable traducible si Meta rechazó el token, venció el permiso o falló la red.

### 5.2. Especificación del Lienzo 1 para Claude (`Configuración › WhatsApp · Zona Conexión`)

- **Ubicación:** primera zona (`Surface`) arriba de las zonas actuales de `WhatsAppSettingsPage` (`/configuracion/whatsapp`), dentro de `Administración › Configuración › WhatsApp`.
- **Tarea de la zona:** permitir al administrador verificar en un vistazo si el número de WhatsApp de la instalación está bien conectado con Meta y volver a comprobarlo sin tocar secretos ni redeployar.
- **Piezas de `ArquitecturaBase UI` a usar:**
  - `Surface` con encabezado «Conexión», insignia de estado única en el encabezado (`Conectado` / `Sin configurar` / `Con problemas`, sin repetir el estado abajo) y botón secundario `Volver a comprobar` (con aro y gerundio `Comprobando…` mientras consulta).
  - `DataList` con un dato por fila, sin leyendas explicativas:
    - Número conectado
    - Nombre verificado en Meta
    - Identificador del número (`PhoneNumberId`, como texto, sin formato numérico)
    - Cuenta de WhatsApp Business (`WABA ID`, como texto)
    - Aplicación de Meta (`Nombre · App ID`, en el mismo valor según regla «nada debajo de otro dato»)
    - Webhook activo en Meta (URL)
    - Credenciales en el servidor (estado de presencia de token de acceso, secreto de firma y token de webhook: `Cargado` / `Falta`)
    - Plantillas obligatorias (ingreso e invitación con su estado en Meta)
    - Última comprobación (fecha y hora numérica en la zona de la instalación: `07/12/2026 14:30`).
- **Estados que debe mostrar el tablero en Claude:**
  1. Conectado y completo.
  2. Instalación con el módulo prendido pero sin credenciales cargadas (`Sin configurar`).
  3. Error devuelto por Meta (token vencido / plantilla faltante / fallo de red con reintento y aviso en `Toaster` abajo a la derecha solo al pulsar `Volver a comprobar`).
  4. Carga inicial con esqueletos que respetan el alto sin desplazar las zonas inferiores, y espera de `429`.
  5. Vista sin permiso `settings.manage` (`ForbiddenPage`).

---

## 6. Etapa 3 — Especificación técnica y Lienzo 2: `Modules/ExternalDatabases` y túnel `cloudflared`

**Requiere lienzo:** **Sí — Lienzo 2** (pantalla nueva `Administración › Configuración › Bases externas`, ruta `/configuracion/bases-externas`).

### 6.1. Arquitectura del túnel genérico (`cloudflared`)

Documentada paso a paso para cualquier servidor externo en [`docs/guides/conectar-base-externa-por-tunel.md`](../guides/conectar-base-externa-por-tunel.md):

1. **En el servidor Windows donde vive SQL Server** (sea un servidor físico detrás de una LAN de oficina o un VPS Windows Server en un proveedor cloud):
   - Un login SQL exclusivo de lectura (`db_datareader` sobre la base necesaria; sin `sysadmin`, `db_owner`, `db_datawriter` ni `db_ddladmin`).
   - Servicio de Windows `cloudflared` con conexión **100 % saliente por HTTPS/QUIC (puerto 443)** que publica `tcp://localhost:1433` bajo un hostname interno protegido por una aplicación Cloudflare Access con **Service Token** (`CF-Access-Client-Id` / `CF-Access-Client-Secret`). No se abre ningún puerto entrante en el router ni en el firewall de Windows.
2. **En la Container App de la instalación en Azure:**
   - Sidecar liviano `cloudflare/cloudflared` ejecutando `cloudflared access tcp --hostname <subdominio-tunel> --url 127.0.0.1:<puerto-local> --id <token-id> --secret <token-secret>`.
   - Si la empresa tiene **varios servidores SQL Server** (por ejemplo, uno por sucursal), corre un sidecar por túnel, cada uno en su puerto local (`127.0.0.1:14331`, `127.0.0.1:14332`, …) dentro de la misma Container App, y cada uno se da de alta como una fila en `Configuración › Bases externas`.

### 6.2. Arquitectura del módulo `Modules/ExternalDatabases`

- **Carpetas:**
  - `src/ArquitecturaBase.Domain/Modules/ExternalDatabases/` (`ExternalDatabaseConnection`, `ExternalDatabaseTlsMode`, `ExternalDatabaseErrors`, `ExternalDatabasesPermissions`)
  - `src/ArquitecturaBase.Application/Modules/ExternalDatabases/` (servicios, validadores FluentValidation, modelos, `ExternalDatabasesPermissionCatalogSource`, `ExternalDatabasesClientCapabilitySource`, `Resources/Permissions{.en}.resx`)
  - `src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/` (anillo `ExternalDatabasesKeyRing` AES-256-GCM según ADR 0014, configuración EF `ExternalDatabaseConnectionConfiguration`, repositorio, lector, probador y conector `SqlClientExternalDatabaseConnector` con `Microsoft.Data.SqlClient`)
  - `src/ArquitecturaBase.Api/Modules/ExternalDatabases/` (`ExternalDatabasesController`, contratos `*HttpRequest`, `ExternalDatabasesApiRegistration`)
  - `ArquitecturaBaseFront/src/features/external-databases/` (página, diálogo, API TanStack Query, textos `es`/`en`).
- **Permisos (`IPermissionCatalogSource`):**
  - `externaldatabases.read` («Ver bases externas»)
  - `externaldatabases.manage` («Administrar bases externas», incluye `externaldatabases.read`).
- **Modelo de datos (`ExternalDatabaseConnections`):**
  - `Id` (Guid v7), `Code` (identificador estable único en minúsculas, ej. `erp-central`, `sucursal-norte`), `Name` (nombre visible), `Host`, `Port`, `DatabaseName`, `SqlUserName`, `EncryptedPassword` + metadatos de clave del anillo (`KeyId`, nonce, tag), `TlsMode` (`Strict`, `Mandatory`, `TrustTunnelServerCertificate` permitido únicamente cuando `Host` es `127.0.0.1` porque el tramo de red ya viaja cifrado de punta a punta por `cloudflared` y muchos SQL Server internos usan certificado autofirmado), `CommandTimeoutSeconds` (`3` a `30`, default `10`), `IsEnabled` (`bool`), `LastTestedAtUtc`, `LastTestStatus` (`Untested`, `Succeeded`, `Failed`), `LastTestLatencyMs`, `LastTestErrorCode`, `Revision` (concurrencia optimista → `409 Conflict`), `IAuditable`.
- **Reglas de seguridad al guardar y al probar (`POST /api/external-databases/{id}/test`):**
  1. **Política de destino:** fuera de `Development`, `Host` solo admite `127.0.0.1` en el rango de puertos locales autorizados para túneles (`ExternalDatabases:AllowedLocalTunnelPortRange`, default `14330–14399`) o hosts incluidos explícitamente en `ExternalDatabases:AllowedHosts` de la configuración del host. Nunca admite `169.254.169.254`, ni el host/puerto de `ConnectionStrings:appdb` ni `ConnectionStrings:cache`.
  2. **Comprobación activa de solo lectura:** al probar la conexión se abre con `ApplicationIntent=ReadOnly;Connect Timeout=5` y se ejecuta una consulta fija de diagnóstico que verifica `SELECT IS_SRVROLEMEMBER('sysadmin'), IS_SRVROLEMEMBER('serveradmin'), IS_MEMBER('db_owner'), IS_MEMBER('db_datawriter'), IS_MEMBER('db_ddladmin'), IS_MEMBER('db_securityadmin')`. Si cualquiera devuelve `1`, la prueba falla con `ExternalDatabases.Connection.WritePrivilegeDetected` y la conexión no queda habilitada para consultas hasta que se asigne un usuario exclusivamente lector.
  3. **Resiliencia ante enlaces inestables:** timeouts cortos (`CommandTimeoutSeconds`), `Pooling=true` con `ConnectRetryCount=1` y limpieza de pool ante errores de transporte para que una caída del enlace de internet de la oficina del cliente devuelva `ExternalDatabases.Connection.Unavailable` en pocos segundos sin colgar threads ni afectar al resto de la aplicación.
- **Rutas HTTP (todas inventariadas en `ExplicitRouteInventoryTests`):**
  - `GET /api/external-databases` (`externaldatabases.read`, paginado/ordenado estándar o tabla con filtros en URL)
  - `GET /api/external-databases/{id}` (`externaldatabases.read`)
  - `POST /api/external-databases` (`externaldatabases.manage`)
  - `PUT /api/external-databases/{id}` (`externaldatabases.manage`, con `revision` → `409`)
  - `POST /api/external-databases/{id}/test` (`externaldatabases.manage`, con política de `RateLimiter`)
  - `DELETE /api/external-databases/{id}` (`externaldatabases.manage`).

### 6.3. Especificación del Lienzo 2 para Claude (`Administración › Configuración › Bases externas`)

- **Ruta y menú:** `/configuracion/bases-externas`, dentro de `Administración › Configuración`, visible con `permission: "externaldatabases.read"` y `feature: "external-databases"`.
- **Plantilla base del Artifact:** partir de `Plantilla · Listado` con las piezas de `ArquitecturaBase UI`.
- **Estructura de la pantalla:**
  - Encabezado `Page` «Bases externas» con acción primaria `Agregar base externa` (visible solo con `externaldatabases.manage`).
  - Barra de búsqueda y filtro de estado (`Picker`: Todas / Activas / Pausadas / Con error en última prueba, sin cantidades, reflejados en la URL junto con orden y paginado).
  - Tabla con **un solo dato por columna**, ordenable desde encabezado y desde «Ordenar por»:
    1. `Nombre`
    2. `Código` (texto monoespaciado/identificador)
    3. `Destino` (`Host:Puerto`, ej. `127.0.0.1:14330`, como texto)
    4. `Base` (`DatabaseName`)
    5. `Estado` (`Activa` / `Pausada`)
    6. `Última prueba` (`Exitosa · 42 ms`, `Con error`, `Sin probar`)
    7. `Probada` (fecha y hora numérica `07/12/2026 14:30` o guión)
    8. `Acciones` (`⋮` con `Probar conexión`, `Editar`, `Pausar`/`Activar`, y al final separada `Eliminar` con `ConfirmDialog`).
- **Diálogo de alta / edición (breve y contextual):**
  - Campos: `Nombre`, `Código`, `Host`, `Puerto`, `Base de datos`, `Usuario SQL`, `Contraseña` (vacía al editar conserva la actual; nunca se precarga), `Modo TLS` (`Picker`, nunca radios), `Tiempo límite (s)`, casilla `Activa`.
  - Validación junto a cada campo, conflicto `409` conservando el borrador, resultados y errores de prueba en el `Toaster` único abajo a la derecha.
- **Estados completos en el tablero:** con datos, carga (esqueleto), vacío inicial («Todavía no hay bases externas»), vacío por búsqueda/filtros, error de carga con reintento, vista de solo lectura (`externaldatabases.read` sin `manage`), sin permiso (`ForbiddenPage`) y diálogo de confirmación de borrado.

---

## 7. Etapa 4 — Especificación técnica y Lienzo 3: `Modules/Mcp` (`MCP-1`, consultas en Inicio)

**Requiere lienzo:** **Sí — Lienzo 3** (pantalla nueva `Administración › Configuración › Conexiones MCP`, ruta `/configuracion/mcp`).

### 7.1. Arquitectura del módulo `Modules/Mcp` y frontera con `ArtificialIntelligence`

- **Frontera limpia entre módulos (`ModuleBoundaryTests`):** `Modules/Mcp` **no** referencia a `Modules/ArtificialIntelligence` ni viceversa. Se integra exclusivamente implementando el puerto del núcleo `IAssistantCapabilitySource` (`src/ArquitecturaBase.Application/Interfaces/Channels/IAssistantCapabilitySource.cs`), exactamente igual que `BusinessForms` y `Helpdesk`.
- **Carpetas:**
  - `src/ArquitecturaBase.Domain/Modules/Mcp/` (`McpConnection`, `McpConnectionTool`, `McpAuthMode`, `McpErrors`, `McpPermissions`)
  - `src/ArquitecturaBase.Application/Modules/Mcp/` (servicios de conexión, descubrimiento y gobierno de herramientas, `McpAssistantCapabilitySource`, validadores, `McpPermissionCatalogSource`, `McpClientCapabilitySource`, `Resources/Permissions{.en}.resx`)
  - `src/ArquitecturaBase.Infrastructure/Modules/Mcp/` (anillo `McpKeyRing` AES-256-GCM con `Mcp:SecretProtection`, cliente `StreamableHttpMcpClient` con `SocketsHttpHandler` endurecido y pin de DNS anti-SSRF, repositorios, lectores y configuraciones EF)
  - `src/ArquitecturaBase.Api/Modules/Mcp/` (`McpConnectionsController`, contratos `*HttpRequest`, `McpApiRegistration`)
  - `ArquitecturaBaseFront/src/features/mcp/` (página de conexiones y herramientas gobernadas, diálogos, API TanStack Query, textos `es`/`en`).
- **Permisos (`IPermissionCatalogSource`):**
  - `mcp.read` («Ver conexiones MCP»)
  - `mcp.manage` («Administrar conexiones MCP», incluye `mcp.read`).

### 7.2. Reglas de seguridad e invariantes del motor de IA (`I4`, anti-SSRF y aislamiento)

1. **Transporte anti-SSRF estricto:**
   - Solo URLs `https://` válidas (en tests de integración locales se inyecta handler de prueba sin abrir HTTP en producción).
   - `AllowAutoRedirect = false`.
   - `ConnectCallback` en `SocketsHttpHandler` que resuelve el DNS una sola vez por conexión y rechaza loopback (`127.0.0.0/8`, `::1`), redes privadas (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`), link-local / IMDS (`169.254.0.0/16`, `fe80::/10`) y rangos únicos locales (`fc00::/7`).
   - Topes duros: timeout por invocación (`5–15 s`, configurable dentro de ese tope) y máximo de bytes leídos del stream/JSON (`256 KB`).
2. **Descubrimiento y sellado `I4` (`Probar y descubrir herramientas`):**
   - Ejecuta `initialize` + `tools/list` contra el servidor MCP.
   - Guarda el catálogo descubierto en `McpConnectionTools` con `IsEnabled = false` por defecto, calculando `SchemaSha256` sobre la forma canónica de parámetros escalares admitidos (`string`, `number`/`integer`, `boolean` y `enum` acotado; herramientas con objetos anidados arbitrarios o sin esquema válido se marcan como no compatibles con `MCP-1`).
   - Si en un re-descubrimiento posterior cambia el esquema de una herramienta habilitada (`SchemaSha256` distinto), la herramienta pasa automáticamente a estado `Requiere revisión` y no se ofrece ni ejecuta hasta que un administrador verifique el cambio y la vuelva a aprobar.
3. **Presupuesto y blindaje contra prompt injection:**
   - Máximo **4 herramientas MCP habilitadas en total por instalación** (constante de política validada en dominio/aplicación) para no degradar la selección de herramientas del asistente.
   - Para habilitar una herramienta, el administrador debe completar obligatoriamente:
     - **Descripción para el asistente** (`AdminDescription`, 10 a 300 caracteres, escrita por el administrador: **el LLM jamás recibe la `description` cruda del servidor MCP externo**);
     - **Permiso requerido** (`RequiredPermissionCode`, elegido del `IPermissionCatalog` activo, por defecto `ai.assistant.use` o un permiso más específico del catálogo para restringir qué operadores pueden consultarla).
4. **Ejecución en el asistente (`mcp.tool@1`):**
   - `OfferedInHome = true` exclusivo (nunca se expone en el canal de WhatsApp).
   - La salida JSON/texto truncada y saneada se entrega al modelo marcada como **dato externo no confiable**:
     - no puede autorizar ni prellenar propuestas de creación/edición/eliminación;
     - en un turno que invoca `mcp.tool@1` se bloquea la combinación con capacidades de lectura interna sensible en el mismo turno para impedir exfiltración cruzada por argumentos de herramienta.
   - El arnés `harnesses/assistant-qualification` suma un servidor MCP mock local y un set de casos de calificación (`mcp-read-cases.json`) que prueba selección, rechazo de esquemas alterados e intentos de prompt injection en resultados externos.

### 7.3. Especificación del Lienzo 3 para Claude (`Administración › Configuración › Conexiones MCP`)

- **Ruta y menú:** `/configuracion/mcp`, dentro de `Administración › Configuración`, visible con `permission: "mcp.read"` y `feature: "mcp"`.
- **Estructura de la pantalla (una tarea clara, piezas de `ArquitecturaBase UI`):**
  - Encabezado `Page` «Conexiones MCP» con contador o indicador discreto de herramientas activas sobre el máximo de la instalación (`X / 4` en dato, sin leyenda explicativa) y acción primaria `Agregar conexión` (con `mcp.manage`).
  - Listado de conexiones en tabla (o selección de conexión con su tabla de herramientas descubiertas en vista maestro/detalle o página hija `/configuracion/mcp/:connectionId` — **punto para que Claude proponga la variante más limpia según el estándar visual, evitando modales para elegir o acumular tablas largas**):
    - **Datos de cada conexión:** `Nombre`, `Dirección HTTPS`, `Autenticación` (`Sin clave` / `Bearer` / `Encabezado`), `Estado` (`Activa` / `Pausada`), `Herramientas activas`, `Última comprobación`, `Acciones` (`⋮`: `Descubrir herramientas`, `Editar conexión`, `Pausar`/`Activar`, `Eliminar`).
    - **Tabla de herramientas de una conexión:** `Herramienta` (`toolName`), `Compatibilidad` (`Compatible` / `Esquema no escalar` / `Esquema cambió`), `Permiso requerido`, `Descripción para el asistente`, `Estado` (`Habilitada` / `Apagada` / `Requiere revisión`), `Acciones` (`Configurar y habilitar` / `Deshabilitar`).
  - **Diálogo de conexión:** `Nombre`, `URL HTTPS`, `Autenticación` (`Picker`: Sin autenticación / Token Bearer / Encabezado personalizado), `Nombre del encabezado` (si aplica), `Secreto / Token` (write-only), casilla `Activa`.
  - **Diálogo de habilitación de herramienta:** muestra el nombre técnico y los parámetros escalares detectados en `DataList` (solo lectura), `Picker` de `Permiso requerido` (del catálogo de permisos), campo obligatorio `Descripción para el asistente` y confirmación de aprobación del esquema actual.
- **Estados completos en el tablero:** carga, vacío sin conexiones, conexión recién creada aún sin descubrir herramientas, herramientas descubiertas con el tope `4/4` alcanzado (motivo de apagado en tooltip sobre el control según regla «el motivo de lo apagado»), herramienta con esquema cambiado (`Requiere revisión`), error de conexión al servidor MCP con reintento, vista solo lectura (`mcp.read`), `ForbiddenPage` y `409`.

---

## 8. Árbol de trabajo objetivo (ambos repositorios)

Ningún archivo lleva nombres de empresas ni de sistemas de clientes:

```text
ArquitecturaBase/
├── docs/
│   ├── decisions/
│   │   ├── 0040-modulos-habilitados-por-instalacion.md          (nuevo al aprobar Etapa 0)
│   │   ├── 0041-bases-externas-de-solo-lectura-por-tunel.md     (nuevo al aprobar Etapa 0)
│   │   └── 0042-conexiones-mcp-gobernadas-para-el-asistente.md  (nuevo al aprobar Etapa 0)
│   ├── features/
│   │   ├── bases-externas.md                                    (se crea con el código de Etapa 3)
│   │   └── mcp.md                                               (se crea con el código de Etapa 4)
│   ├── guides/
│   │   ├── conectar-base-externa-por-tunel.md                   (creada)
│   │   └── modulos-por-instalacion.md                           (creada)
│   └── plans/
│       └── 2026-12-07-modulos-por-empresa-tuneles-y-mcp.md      (este plan)
├── src/
│   ├── ArquitecturaBase.Domain/Modules/
│   │   ├── WhatsApp/  BusinessForms/  ArtificialIntelligence/  Arca/  Helpdesk/
│   │   ├── ExternalDatabases/                                   (Etapa 3)
│   │   └── Mcp/                                                 (Etapa 4)
│   ├── ArquitecturaBase.Application/Modules/
│   │   ├── WhatsApp/  BusinessForms/  ArtificialIntelligence/  Arca/  Helpdesk/
│   │   ├── ExternalDatabases/                                   (Etapa 3)
│   │   └── Mcp/                                                 (Etapa 4)
│   ├── ArquitecturaBase.Infrastructure/Modules/
│   │   ├── WhatsApp/  BusinessForms/  ArtificialIntelligence/  Arca/  Helpdesk/
│   │   ├── ExternalDatabases/                                   (Etapa 3)
│   │   └── Mcp/                                                 (Etapa 4)
│   └── ArquitecturaBase.Api/
│       ├── Hosting/
│       │   ├── ModuleSwitches.cs (IsModuleEnabled)               (Etapa 1)
│       │   └── DisabledModuleRouteConvention.cs                 (Etapa 1)
│       ├── Program.cs                                           (Etapa 1: composición por Modules:<M>:Enabled)
│       └── Modules/
│           ├── WhatsApp/                                        (+ diagnóstico Conexión en Etapa 2)
│           ├── BusinessForms/  ArtificialIntelligence/  Arca/  Helpdesk/
│           ├── ExternalDatabases/                               (Etapa 3)
│           └── Mcp/                                             (Etapa 4)
└── tests/
    ├── ArquitecturaBase.Domain.UnitTests/Modules/{ExternalDatabases,Mcp}/
    ├── ArquitecturaBase.Application.UnitTests/Modules/{ExternalDatabases,Mcp}/
    ├── ArquitecturaBase.ArchitectureTests/Modules/{ExternalDatabases,Mcp}/
    └── ArquitecturaBase.Api.IntegrationTests/
        ├── Hosting/DisabledModuleIntegrationTests.cs            (Etapa 1)
        └── Modules/{WhatsApp,ExternalDatabases,Mcp}/

ArquitecturaBaseFront/
├── docs/design/
│   ├── whatsapp-conexion.md                                     (Claude al elegir Lienzo 1)
│   ├── bases-externas.md                                        (Claude al elegir Lienzo 2)
│   └── conexiones-mcp.md                                        (Claude al elegir Lienzo 3)
└── src/
    ├── app/
    │   ├── routes.tsx                                           (Etapas 1, 3 y 4)
    │   └── FormOverviewShell.tsx                                (Etapa 1)
    ├── auth/ProtectedRoute.tsx                                  (Etapa 1: prop opcional feature)
    ├── layouts/navigation.ts                                    (Etapas 1, 3 y 4)
    └── features/
        ├── whatsapp/                                            (Etapa 2: zona Conexión)
        ├── external-databases/                                  (Etapa 3)
        └── mcp/                                                 (Etapa 4)
```

---

## 9. Estado de ejecución

| Etapa | Alcance | Bloqueante previo | Estado |
|---|---|---|---|
| **Etapa 0** | Aprobar ADR `0040`, `0041` y `0042` | Revisión del titular / Claude | Aceptados el 2026-12-07 |
| **Etapa 1** | Interruptor `Modules:<Módulo>:Enabled` en los 5 módulos existentes + tests | ADR `0040` aceptado (sin lienzo) y **MW7 terminado** (AB-300) | Espera a MW7 |
| **Etapa 2** | Zona «Conexión» en `Configuración › WhatsApp` | Lienzo 1 elegido (WC, 2026-12-07): [`whatsapp-conexion.md`](../../../ArquitecturaBaseFront/docs/design/whatsapp-conexion.md) | Sigue a la Etapa 1 |
| **Etapa 3** | Módulo `ExternalDatabases` + pantalla `Bases externas` + sidecar en `provision-azure.sh` | ADR `0041` aceptado; Lienzo 2 elegido (BE, 2026-12-07): [`bases-externas.md`](../../../ArquitecturaBaseFront/docs/design/bases-externas.md) | Sigue a la Etapa 1 |
| **Etapa 4** | Módulo `Mcp` (`MCP-1` en `Inicio`) + pantalla `Conexiones MCP` + arnés mock | ADR `0042` aceptado; Lienzo 3 elegido (MC, ruta hija, 2026-12-07): [`conexiones-mcp.md`](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md) | Sigue a la Etapa 1 |

**Tableros elegidos (2026-12-07).** Las especificaciones de las secciones 5.2, 6.3 y 7.3 quedan reemplazadas por los documentos de `ArquitecturaBaseFront/docs/design/` de la tabla; donde difieren, manda el diseño. Las diferencias que cambian el contrato:

- **Etapa 2:** un solo `GET /api/whatsapp/settings/connection` con `RateLimiter` (sin `POST …/check`) y sin «Última comprobación» en pantalla.
- **Etapa 3:** acciones de fila con íconos y la demora de la prueba sólo en el aviso.
- **Etapa 4:**
  - ruta hija `/configuracion/mcp/:connectionId`;
  - el tope de herramientas como valor de Configuración;
  - la compatibilidad «Modifica datos» desde las `annotations`;
  - la descripción del servidor prellena la del asistente;
  - sin casilla de aprobación del esquema.
- **Celular, en toda la app:** acciones de `Page` a todo el ancho y el + redondo (`Fab`) para agregar ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#botones-en-el-celular--2026-12-07)).

Imágenes para quien programa: `.artifacts/antigravity/etapa-{2,3,4}-*/tableros/` (fuera de Git).
