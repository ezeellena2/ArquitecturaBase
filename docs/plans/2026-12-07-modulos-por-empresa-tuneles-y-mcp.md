# Plan maestro: interruptores de módulos por instalación, diagnóstico de WhatsApp, bases externas por túnel y conexiones MCP

Fecha: **2026-12-07**  
Estado al **2026-12-10**. **ADR aceptados y diseños elegidos. MW7 y EC-10 tienen cierre local verificado. Las Etapas 1 y 2 están implementadas y verificadas en `main` local. Las Etapas 3 y 4 están implementadas localmente y quedan para revisión del titular.**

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

### Orden de ejecución

1. Empezar la **Etapa 1** después de **MW7 y EC-10**, una vez integrados y verificados en `main` local. La composición de `Program.cs` y los registros de cada módulo se apoyan en el cierre de Wolverine y Hangfire ([MW7, AB-300](2026-11-27-produccion-por-cliente.md#cortes)). MW7 ya tiene revalidación local y su publicación y medición en Azure siguen en el plan de producción. El estado de [EC-10](2026-12-08-escalabilidad-consultas-y-carga.md) se sigue en el plan de escalabilidad. La Etapa 1 usa las pantallas existentes.
2. Revisar la Etapa 1 antes de seguir con la **Etapa 2** (Conexión de WhatsApp), la **Etapa 3** (Bases externas) y la **Etapa 4** (Conexiones MCP). Hacer un corte por etapa y comparar cada pantalla con el diseño elegido de la sección 9 antes de cerrar.

La [verificación de los dos chats y del prompt original](../reviews/2026-12-07-antigravity-verificacion-plan-empresas-tuneles-mcp.md#revalidación-del-09122026) deja el estado de los tickets y el alcance de la discusión previa sobre repositorios privados y código por empresa.

---

## 3. Etapa 0 — Decisiones de arquitectura (ADR propuestos antes de codificar)

> **Aceptados el 2026-12-07** como [0040](../decisions/0040-modulos-habilitados-por-instalacion.md), [0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) y [0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md), con los ajustes de la revisión: la convención de rutas en lugar del `IControllerFeatureProvider`, los permisos efectivos de SQL (`fn_my_permissions`), un sidecar por túnel, `HostNameInCertificate`, el puerto hacia el módulo recién con su primer consumidor, el tope de herramientas en Configuración, la comparación del esquema antes de invocar y la exclusión de lecturas sensibles en los dos sentidos. Lo que sigue es el borrador; **mandan los ADR**.

Los tres ADR aceptados están en el [índice de decisiones](../decisions/README.md). Las subsecciones siguientes conservan los borradores de la revisión original.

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

La Etapa 1 reutiliza las pantallas y controles existentes y oculta lo que pertenece a un módulo apagado.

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

- `Program.cs` captura las banderas en `ModuleSwitches` al arrancar. `IsModuleEnabled("<Módulo>")` decide si se ejecuta el bloque de registro de las tres capas.
- Los canales de respaldo del núcleo en `Application/DependencyInjection.cs` (`Disabled*` / `Unavailable*` con `TryAdd*`) quedan activos automáticamente cuando un módulo no se compone:
  - Sin `WhatsApp`: `UnavailableWhatsAppLoginCodeSender`, `DisabledWhatsAppInvitationSender`, `DisabledPhoneNumberVerificationNotifier`; `LoginMethodsService` y `PhoneNumberLinker` reportan canal no disponible sin errores `500`.
  - Sin `BusinessForms`: los puertos `IStructured*` del núcleo conservan sus implementaciones vacías/deshabilitadas; `ArtificialIntelligence` y `WhatsApp` siguen funcionando sin formularios.
  - Sin `ArtificialIntelligence`: `GET /api/settings/presentation` no incluye `"assistant"` en `installedFeatures` y `AuthenticatedHome` muestra `DashboardPage`.
  - Sin `Arca`: no se exige `Arca:SecretProtection`, no corren los workers ni el chequeo de Chromium, y `BusinessForms` opera sin el emisor `ArcaStructuredRecordIssuer` ni los catálogos de padrón.
  - Sin `Helpdesk`: no corren los envíos a Jira ni se ofrece «Reportar el problema» en avisos de error.

### 4.2. Filtro genérico de controllers MVC para módulos apagados

**Hallazgo verificado en `src/ArquitecturaBase.Api/DependencyInjection.cs` (línea 59):** `services.AddControllers()` escanea todo el ensamblado `ArquitecturaBase.Api.dll`. Si `Program.cs` omite `Add<Módulo>Api()`, MVC registra igualmente sus controllers pero sin sus servicios ni sus políticas de `RateLimiter`, provocando `500` y rompiendo la generación de OpenAPI.

**Solución ([ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md), punto 2):**
- Un `IApplicationModelConvention` del núcleo en `src/ArquitecturaBase.Api/Hosting/` (`DisabledModuleRouteConvention`), la misma forma que `ConditionalWhatsAppRouteConvention` y `ConditionalHelpdeskRouteConvention`, que siguen para «prendido sin configurar».
- Lee `Modules:<Módulo>:Enabled` con el mismo ayudante `IsModuleEnabled` que usa `Program.cs` (una sola fuente, sin registro aparte) y quita los controllers de `ArquitecturaBase.Api.Modules.<Módulo>` de todo módulo apagado.
- Resultado: toda petición a rutas de un módulo apagado responde `404 ProblemDetails` (vía `UseStatusCodePages`) y desaparece de `/openapi/v1.json`.

### 4.3. Costuras del SPA (`ArquitecturaBaseFront`)

1. **Tokens uniformes en `installedFeatures` (`GET /api/settings/presentation`):**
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
  - `DisabledModuleIntegrationTests` usa `ApiFactory` y apaga de a uno cada módulo (`Modules:<Módulo>:Enabled = false`, sin su anillo `SecretProtection` en los que lo usan). Comprueba el arranque, `404 ProblemDetails` en sus rutas, su ausencia en OpenAPI, los permisos efectivos en `/api/me`, el catálogo en `/api/permissions`, el token en `/api/settings/presentation` y la ausencia de sus `IHostedService`.
  - Caso combinado clave: `Modules:WhatsApp:Enabled = false` con `BusinessForms` + `ArtificialIntelligence` + `Arca` en `true`, verificando que formularios web y asistente en `Inicio` funcionan de punta a punta.
- **Frontend (`Vitest` + `Playwright`):**
  - Tests unitarios de `ProtectedRoute`, `navigation`, `AuthenticatedHome`, `FormOverviewShell`, `ProfilePage` y `UsagePage` variando `installedFeatures`.
  - Escena visual del caparazón y perfil sin `"whatsapp"` en `installedFeatures`.

---

## 5. Etapa 2 — Especificación técnica y Lienzo 1: zona «Conexión» en `Configuración › WhatsApp`

**Requiere lienzo:** **Sí — Lienzo 1** (ampliación de pantalla existente `/configuracion/whatsapp`, según `RF1` de `visual-baseline.md`).

### 5.1. Contrato de backend

- Los secretos (`AccessToken`, `AppSecret`, `WebhookVerifyToken`) **permanecen en secretos de entorno** (un System User de Meta por instalación con alcance exclusivo a su WABA). Nunca se leen desde la base ni se devuelven en respuestas HTTP.
- `GET /api/whatsapp/settings/connection` lee la conexión y vuelve a comprobarla a pedido. Usa el permiso `settings.manage`, dos lecturas por operador cada 30 segundos y el ProblemDetails común con `Retry-After` cuando se agota la cuota.
- Respuesta `WhatsAppConnectionStatusResponse`:
  - `state`: `"connected"` | `"not_configured"` | `"degraded"`
  - `displayPhoneNumber`: texto formateado o `null`
  - `verifiedBusinessName`: nombre verificado del número en Meta o `null`
  - `phoneNumberId`: identificador configurado o `null`
  - `wabaId`: identificador de cuenta comercial o `null`
  - `graphApiVersion`: versión activa (ej. `"v25.0"`)
  - `metaAppId` y `metaAppName` salen de `data.app_id` y `data.application` de `GET /{version}/debug_token`. El token operativo es el que se inspecciona. Meta autentica esa consulta con la credencial de la propia app, armada con su ID público y el `AppSecret` que ya tiene la instalación. El ID se toma de la única app suscripta de la WABA o de `WhatsApp:MetaAppId` si hace falta identificarla. [Referencia de Meta](https://developers.facebook.com/docs/graph-api/reference/debug_token).
  - `webhookCallbackUrl`: URL reportada por `webhook_configuration` del número/WABA en Meta, o `null`
  - `secrets`: presencia booleana (`hasAccessToken`, `hasAppSecret`, `hasWebhookVerifyToken` — jamás valores ni sufijos)
  - `templates`: lista con estado en Meta (`approved`, `pending`, `rejected`, `missing`, `unknown`) para las plantillas configuradas (`LoginCode`, `Invitation`)
  - `checkedAtUtc` es el instante UTC de la comprobación y `tokenExpiresAtUtc` es el vencimiento informado por Meta, cuando está disponible.
  - `issueCode` conserva el motivo principal del cuerpo publicado. El parámetro opcional `includeIssues=true` agrega `issues`, con un código por fila (`businessAccount`, `accessToken`, `metaApp`, `number`, `webhook`), o `null` en esa fila si la comprobación no aportó un motivo. Las plantillas conservan sus propios estados. Una falla transitoria de Meta responde con ProblemDetails 503 para que la pantalla pueda mantener los datos de la comprobación anterior.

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
    - Token de acceso, secreto de la app y token del webhook, cada uno en su renglón con `Cargado` o `Falta`.
    - Plantilla de ingreso y plantilla de invitación, cada una en su renglón con nombre y estado en Meta.
- **Estados que debe mostrar el tablero en Claude:**
  1. Conectado y completo.
  2. Instalación con el módulo prendido pero sin credenciales cargadas (`Sin configurar`).
  3. Error devuelto por Meta (token vencido / plantilla faltante / fallo de red con reintento y aviso en `Toaster` abajo a la derecha solo al pulsar `Volver a comprobar`).
  4. Carga inicial con esqueletos que respetan el alto sin desplazar las zonas inferiores, y espera de `429`.
  5. Vista sin permiso `settings.manage` (`ForbiddenPage`).

---

## 6. Etapa 3 — Especificación técnica y Lienzo 2: `Modules/ExternalDatabases` y túnel `cloudflared`

**Requiere lienzo:** **Sí — Lienzo 2** (pantalla nueva `Administración › Configuración › Bases externas`, ruta `/configuracion/bases-externas`).

La implementación está documentada en [Bases externas](../features/bases-externas.md). La receta del túnel
describe las credenciales, el anillo de claves y las opciones de Azure de esta etapa.

### 6.1. Arquitectura del túnel genérico (`cloudflared`)

Documentada paso a paso para cualquier servidor externo en [`docs/guides/conectar-base-externa-por-tunel.md`](../guides/conectar-base-externa-por-tunel.md):

1. **En el servidor Windows donde vive SQL Server** (sea un servidor físico detrás de una LAN de oficina o un VPS Windows Server en un proveedor cloud):
   - Un login SQL exclusivo de lectura (`db_datareader` sobre la base necesaria; sin `sysadmin`, `db_owner`, `db_datawriter` ni `db_ddladmin`).
   - Servicio de Windows `cloudflared` con conexión **saliente por QUIC o HTTP/2 (puerto 7844)** que publica `tcp://localhost:1433` bajo un hostname interno protegido por una aplicación Cloudflare Access con **Service Token**. Los puertos entrantes del router y del firewall de Windows quedan cerrados.
2. **En la Container App de la instalación en Azure:**
   - Sidecar `cloudflare/cloudflared` que ejecuta `access tcp --hostname <subdominio-tunel> --url 127.0.0.1:<puerto-local>` con los secretos de Access en variables de entorno. El cliente sale por HTTPS (puerto 443).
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
  2. **Comprobación activa de solo lectura:** la conexión abre con `Connect Timeout=5`, sin `ApplicationIntent=ReadOnly`. La consulta fija lee permisos efectivos con `fn_my_permissions` en el servidor, en cada base que el login abre y en los servidores vinculados, y acepta sólo permisos de lectura según el [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
  3. **Resiliencia ante enlaces inestables:** timeouts cortos (`CommandTimeoutSeconds`), `Pooling=true` sin reconexión (`ConnectRetryCount=0`) y limpieza de pool ante errores de transporte para que una caída del enlace de internet de la oficina del cliente devuelva `ExternalDatabases.Connection.Unavailable` en pocos segundos sin colgar threads ni afectar al resto de la aplicación.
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
    6. `Última prueba` (`Exitosa`, motivo del error o `Sin probar`)
    7. `Probada` (fecha y hora numérica `07/12/2026 14:30` o guión)
    8. `Acciones` (íconos de `Probar conexión`, `Editar`, `Pausar` o `Activar` y `Eliminar` con `ConfirmDialog`).
- **Diálogo de alta / edición (breve y contextual):**
  - Campos: `Nombre`, `Código`, `Host`, `Puerto`, `Base de datos`, `Usuario SQL`, `Contraseña` (vacía al editar conserva la actual), `Modo TLS` (`Picker`), `Tiempo límite (s)`, `Nombre del certificado` cuando se valida certificado y casilla `Activa`.
  - Validación junto a cada campo, conflicto `409` conservando el borrador y resultado de la prueba con duración en el `Toaster` único abajo a la derecha.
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
   - El tope de herramientas habilitadas por instalación se lee de Configuración. Vale 4 por defecto y admite de 1 a 4.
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
  - Encabezado `Page` «Conexiones MCP» con el contador «{n} de {tope} herramientas activas» y la acción primaria `Agregar conexión` (con `mcp.manage`).
  - Listado de conexiones en tabla y página hija `/configuracion/mcp/:connectionId`.
    - **Datos de cada conexión:** `Nombre`, `Dirección`, `Autenticación`, `Estado`, `Herramientas activas` y `Comprobada`. Las acciones de fila usan íconos. El menú `⋮` vive en el encabezado del detalle.
    - **Tabla de herramientas de una conexión:** `Herramienta`, `Compatibilidad` (`Compatible`, `Esquema no escalar`, `Esquema cambió` o `Modifica datos`), `Permiso requerido`, `Descripción para el asistente`, `Estado` y `Acciones`.
  - **Diálogo de conexión:** `Nombre`, `URL HTTPS`, `Autenticación` (`Picker`: Sin autenticación / Token Bearer / Encabezado personalizado), `Nombre del encabezado` (si aplica), `Secreto / Token` (write-only), casilla `Activa`.
  - **Diálogo de habilitación de herramienta:** muestra el nombre técnico y los parámetros escalares en `DataList`, el `Picker` de permisos del catálogo y la descripción para el asistente prellenada con la del servidor. Habilitar aprueba el esquema mostrado. El diálogo de revisión compara los parámetros que cambiaron.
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
| **Etapa 1** | Interruptor `Modules:<Módulo>:Enabled` en los 5 módulos existentes y sus pruebas | ADR `0040`, MW7 (AB-300) y EC-10 integrados y verificados en `main` local | Implementada y verificada localmente el 2026-12-09. Queda para revisión del titular. |
| **Etapa 2** | Zona «Conexión» en `Configuración › WhatsApp` | Lienzo 1 elegido (WC, 2026-12-07): [`whatsapp-conexion.md`](../../../ArquitecturaBaseFront/docs/design/whatsapp-conexion.md) | Implementada y verificada localmente el 2026-12-09. Queda para revisión del titular. |
| **Etapa 3** | Módulo `ExternalDatabases` + pantalla `Bases externas` + sidecar en `provision-azure.sh` | ADR `0041` aceptado; Lienzo 2 elegido (BE, 2026-12-07): [`bases-externas.md`](../../../ArquitecturaBaseFront/docs/design/bases-externas.md) | Implementada localmente. Queda para revisión del titular. |
| **Etapa 4** | Módulo `Mcp` (`MCP-1` en `Inicio`) + pantalla `Conexiones MCP` + arnés mock | ADR `0042` aceptado; Lienzo 3 elegido (MC, ruta hija, 2026-12-07): [`conexiones-mcp.md`](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md) | Implementada en `main` local el 2026-12-10. Queda para revisión del titular. |

**Reactivación con cola pendiente.** El hook `IMissingHandler` de Wolverine vuelve a programar el mismo mensaje durable si vence con su módulo apagado. La integración hace vencer un aviso de WhatsApp y un mensaje del núcleo con WhatsApp apagado. Comprueba que corre el mensaje del núcleo y, al volver a prender el módulo, que se ejecuta el handler de WhatsApp.

**Verificación local de la Etapa 1.** El build del backend quedó sin advertencias y pasaron 8.837 unitarios, 276 pruebas de arquitectura y 131 integraciones. Con WhatsApp apagado pasaron el acceso por correo, la publicación y carga web de un formulario y la lectura de su respuesta en planilla, detalle y aprobación. El asistente en Inicio completó una consulta con el proveedor de prueba y ARCA respondió a la lectura de su conexión. En el frontend pasaron 6.814 tests y 16 escenas de perfil y navegación, incluidas las de WhatsApp apagado en escritorio y celular. La revisión visual ampliada pasó 149 de 155 escenas. Los seis fallos de Soporte también se reprodujeron en el frontend anterior a esta etapa (`4ba74ed8`) y corresponden a dos capturas de Jira sin respuesta y cuatro recorridos móviles de «Sigue pasando». El aprovisionamiento se verificó con una simulación local.

**Verificación local de la Etapa 2.** Pasaron 84 integraciones del área y los 10 casos del diagnóstico final con respuestas controladas de Meta. También pasaron los 8.837 unitarios y las 276 pruebas de arquitectura. En el frontend pasaron 74 pruebas focales, 65 reglas de arquitectura y las 30 escenas de Configuración › WhatsApp. La comprobación de altura mantiene la banda, los once renglones y el inicio de la zona siguiente en español e inglés, a 320, 390 y 1.440 px. La prueba del contrato lee las diez respuestas HTTP exportadas, incluida la conexión con el número fuera de la cuenta configurada.

**Verificación local de la Etapa 3.** Compilación sin advertencias y modelo EF al día. Pasaron 8.858 unitarios y
27 integraciones, incluidas las pruebas de HTTP, SQL Server 2022, destinos internos, OpenAPI e inventario de rutas
con el módulo apagado. Las cuatro reglas que fallaron en la primera corrida de arquitectura quedaron verificadas
al repetir sus 29 casos. Las cinco muestras del contrato HTTP vienen del arnés real de la Api con PostgreSQL y
Redis.

La compilación de producción, TypeScript, lint y las 169 pruebas focales del front pasaron. La corrida visual
general registró 1.529 casos correctos de 1.558. Veintiocho diferencias coincidieron con la Etapa 2 y un caso
intermitente de Formularios pasó al repetirlo aislado. Las 14 escenas BE1–BE5 pasaron en esa corrida.
La prueba del límite 429 de formularios faltantes también falla en la base anterior a esta etapa.

La plantilla de Azure se probó en seco con varios sidecars, secretos por referencia y conservación de otros
contenedores. También arrancaron dos procesos de cloudflared con puertos de loopback distintos en una misma
red aislada. [Receta operativa](../guides/conectar-base-externa-por-tunel.md).

**Redirección del login (AB-320, 13/12).** Un servidor TDS falso probó que SqlClient 6.1.8 sigue el enrutamiento de
cualquier servidor en el que confía y abre otra conexión fuera de la política de destinos
(`ExternalDatabaseLoginRedirectTests`); sin sólo lectura también puede seguir un socio de conmutación por error que el
servidor anuncie. Con `Mandatory` o `Strict` sólo puede hacerlo un servidor con certificado válido; por el túnel, sólo
el que presenta el certificado fijo. El titular decidió el 13/12 fijarlo antes del primer túnel real y eligió el
tablero BE6-A, subir el `.cer` ([AB-353](https://ezequielellena0003.atlassian.net/browse/AB-353)). El modo
`PinnedServerCertificate` reemplazó a `TrustTunnelServerCertificate`, que aceptaba cualquiera. La conexión ya no pide
sólo lectura ni recuperación de sesión. Lo que quedaba (restringir la salida de red de la Api, que es lo que contiene el
enrutamiento, y probar un túnel real) pasó a la [sección 10](#10-salida-de-red-restringida-antes-de-la-primera-base-externa).

La restauración normal de NuGet señala dos avisos en dependencias compartidas preexistentes. El build de la
verificación usó los paquetes restaurados en una ejecución local con `-p:NuGetAudit=false`.
[ASP.NET Core Identity](https://github.com/advisories/GHSA-47j5-f64q-w7xc),
[Microsoft.Bcl.Cryptography](https://github.com/advisories/GHSA-jhxf-6qff-p2jg).

La pasada visual general obtuvo 1.514 escenas aprobadas y 30 fallidas. Se reprodujeron 28 fallos en la copia de Etapa 1, repartidos entre Apariencia, Asistente, chat de Formularios, Soporte, Datos de personas, sesión y Flows. Los dos casos de vista previa del borrador pasaron al repetirlos con ambas versiones. Las 30 escenas de Configuración › WhatsApp pasaron también en la corrida general.

**Verificación local de la Etapa 4.** API y proyectos de prueba compilaron sin advertencias. El modelo de EF coincide
con la migración `McpConnections`. Pasaron 8.885 unitarios, 277 reglas de arquitectura, 23 casos de MCP, 10 de rutas y módulos apagados
y 67 contratos de proveedores simulados. El arnés MCP pasó sus cinco casos sin conexiones externas. El front consume
cinco respuestas capturadas de la API con PostgreSQL y Redis, verificadas junto con los permisos y estados del lienzo.
El build de producción y las 65 reglas de arquitectura del front pasaron.

Las 16 escenas de MCP pasaron en español e inglés. En la pasada visual general pasaron 1.542 de 1.574 casos.
Se mantienen 28 diferencias registradas en etapas anteriores. Los otros cuatro casos pasaron al repetirlos
aislados con las mismas referencias. Queda pendiente la validación con un servidor MCP real.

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

---

## 10. Salida de red restringida antes de la primera base externa

Del 2026-12-13 ([AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357)). Es lo que quedó del paso 8 de la
[revisión integral](../reviews/2026-12-12-claude-revision-integral.md) después del certificado fijo: restringir la
salida de red de la Api y probar un túnel real. Diseño:
[salida de red restringida](../specs/2026-12-13-salida-de-red-restringida-design.md).

**Decisión del titular (2026-12-13):** se hace antes de que una instalación de cliente conecte su primera base externa
real, junto con la prueba del túnel real, y no ahora.
- **Por qué no ahora:** no hay bases externas conectadas, y el código ya impide que la contraseña llegue a otro servidor.
  Además, restringir la red obliga a crear un entorno nuevo por instalación, con otra dirección.
- **Para no olvidarlo:** un recordatorio semanal en el calendario del titular lo mantiene a la vista hasta cerrarlo.

**Decisiones abiertas**, que se toman al empezar:
- **D1:** dominio propio del cliente en la misma mudanza, para que la dirección no vuelva a cambiar (recomendado).
- **D2:** IP de salida fija con NAT Gateway, sólo si un cliente quiere abrir su firewall a esa IP.
- **D3:** candado en la app: la Api no deja guardar ni probar una conexión externa si la instalación no declara la salida
  restringida. Convierte el recordatorio en una regla, y lleva tablero primero.

| Tarea | Qué | Estado |
|---|---|---|
| T1 | `provision-azure.sh`: red, subred, NSG y entorno con red; copia de los secretos de la Api anterior; prueba con `az` simulado | Pendiente |
| T2 | Dev primero: mudanza y las comprobaciones de la sección 5 del diseño | Pendiente |
| T3 | Prueba del túnel real: SQL Server real, DNS, TLS, certificado fijo y credencial de lectura | Pendiente |
| T4 | La instalación del cliente que va a conectar su base, en una ventana acordada (con D1, si se decide) | Pendiente |
| T5 | Al día: despliegue, receta del túnel, regla de Bases externas y enmienda de cierre del ADR 0041 | Pendiente |
| T6 | Borrar el recordatorio semanal del calendario | Pendiente |

## 11. Conexiones MCP personales y empresariales en Inicio y WhatsApp

**Ampliación solicitada el 17/12/2026 · Plan de implementación pendiente.** Las etapas 1 a 4 conservan su estado.
La [regla actual](../features/mcp.md) y el [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md)
siguen vigentes hasta aprobar y entregar cada cambio. Al ejecutar, seguir `executing-plans` por corte y registrar aquí la evidencia.

**Objetivo.** Pegar la URL de un servidor MCP remoto, autorizarlo como en Codex y conversar desde cualquiera de los
dos canales. Sumar otro servidor compatible, cambiar permisos y descubrir herramientas nuevas desde la app, sin desplegar
código por proveedor, herramienta o pregunta.

**Arquitectura.** El módulo MCP actúa como cliente y maneja protocolo, credenciales y catálogo. El motor común de IA
elige entre las herramientas que el servidor de la aplicación ya autorizó para la persona y el canal. Cada canal
comprueba a quién entrega la respuesta. Reutilizar .NET 10, PostgreSQL, los puertos de Application y las pantallas React.
[Publicar herramientas propias para clientes externos](2026-10-21-casos-del-asistente.md#herramientas-visuales-y-publicación-mcp)
es el recorrido inverso. Las [bases externas](../features/bases-externas.md) mantienen su propio alcance.
Este desarrollo no necesita el piloto SQL ni reexporta herramientas.

### 11.1. Qué va a poder hacer la persona

1. En **Conexiones MCP**, Administración pega una dirección HTTPS y elige **Cada persona usa su cuenta** o
   **Usar una cuenta de la empresa**. El nombre se puede completar con el del servidor. Puede ofrecer ambas modalidades
   para la misma dirección con autorizaciones y políticas independientes.
2. **Conectar** comprueba el servidor. Si pide OAuth, muestra el sitio al que va a entrar y abre su autorización.
   Si es público, continúa. Cuando hace falta una clave manual, **Opciones avanzadas** ofrece Bearer, encabezado
   personalizado o los datos de registro que el proveedor exige. Mostrar el motivo preciso si no se puede continuar.
3. Administración revisa el catálogo, permite consultas por permiso y canal, y prueba la conexión. Puede aprobar varias
   lecturas juntas. Ve por separado conectividad, cuenta vinculada, última comprobación y cantidad de herramientas utilizables.
4. En **Mi cuenta › Mis conexiones**, cada persona elige **Vincular**, autoriza en el proveedor y ve qué cuenta usa,
   cuándo debe reconectar y cómo desconectarla. Puede pegar una URL nueva si tiene permiso de alta. Para un destino
   todavía no autorizado, solicita aprobación sin enviar credenciales ni datos al sitio. El alta empresarial requiere
   administración y una cuenta destinada a uso compartido.
5. En Inicio pregunta «¿Qué tengo pendiente para hoy?». En su WhatsApp vinculado puede hacer la misma pregunta sin
   volver a iniciar sesión. Si falta el vínculo, recibe una indicación para abrir Mis conexiones en la app autenticada.
   Ninguna clave, código de autorización o enlace con sesión viaja en el chat.
6. «Buscá los pendientes y mostrame el detalle del más antiguo» ejercita dos lecturas sobre la misma cuenta.
   «Asigname ese pendiente» prepara una acción distinta, con resumen y confirmación antes de cambiar algo.

**Primera entrega útil.** Al terminar los cortes 0 a 3, dos personas pueden autorizar el mismo servidor por separado
y consultar desde Inicio. En el corte 4 repiten desde WhatsApp. Los cortes 5 y 6 amplían las consultas y las acciones.
Se puede publicar cada entrega de lectura sin encender las escrituras.

### 11.2. De quién son los datos

| Caso | Cuenta que usa el proveedor | Regla propuesta |
|---|---|---|
| Personal | La que vinculó el usuario autenticado | El administrador autoriza el destino y las herramientas. Solo el titular conecta y usa su cuenta. |
| Empresarial | Una identidad común autorizada para la instalación | Cada usuario necesita permiso local y canal habilitado. Limitar a datos que puedan ver todos los autorizados. Registrar también quién pidió la operación. |
| Ambas en el mismo servicio | La elegida por la persona | Para «mis» usar la personal. Para «de la empresa» usar la compartida. Si hay ambigüedad, aclarar antes de consultar. Mostrar el origen de la respuesta. |
| Falta acceso, expiró o se revocó | Ninguna sustitución automática | Pedir vinculación o reconexión. Nunca resolver «mis datos» con la cuenta compartida o con la de quien administra. |

- Un permiso local no reduce las filas que devuelve una cuenta compartida. Si el proveedor debe filtrar por persona,
  exigir vínculo personal. No pasar un nombre o teléfono inventado por el modelo como comprobante de identidad.
- Aislar por instalación, conexión, modalidad, titular y revisión del vínculo. Aplicar la intersección de catálogo remoto
  vigente para esa cuenta, aprobación local, permiso efectivo, operación y canal. Repetir antes de invocar, continuar
  una conversación y entregar. La IA nunca elige el titular ni recibe claves.
- Conservar referencias verificables a la fuente y al vínculo para respuestas, historial, resúmenes y operaciones
  pendientes. Si cambia la cuenta o se quita el acceso, bloquear reutilización y lectura protegida. Una respuesta ya
  entregada en el teléfono no puede retirarse con esa garantía. Explicarlo al habilitar WhatsApp.

### 11.3. Cortes de implementación

Rutas relativas a `src/ArquitecturaBase.<Capa>/Modules/Mcp/` para Domain, Application, Infrastructure y Api.
IA y WA indican `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/` y
`src/ArquitecturaBase.Application/Modules/WhatsApp/Services/`. Front indica
`../ArquitecturaBaseFront/src/features/mcp/`. IT indica `tests/ArquitecturaBase.Api.IntegrationTests/Modules/`.
Cada corte empieza reproduciendo el caso indicado en rojo y termina con su prueba en verde, revisión de diff,
actualización de este estado y commit chico en español.

#### Corte 0 · Fijar compatibilidad, permisos y pantallas

- [ ] Revisar la versión integrada de IA y WhatsApp al empezar. Cubrir en `IT/Mcp/McpEndpointsTests.cs`
  las tres autenticaciones actuales y el fallo genérico ante un 401 con metadatos. Preparar un doble HTTP con dos
  cuentas, catálogo diferente por cuenta, recurso con subruta, renovación y revocación. Usar otro servidor simulado
  con herramientas y esquemas distintos para detectar dependencias de nombres.
- [ ] Preparar ADR separados para OAuth y titularidad, WhatsApp y escrituras como pide el 0042. Enmendar además su
  límite de herramientas y la regla de una tanda con el aislamiento del corte 5. Contrastar los ADR 0014, 0017, 0018,
  0020, 0030 y 0034. Aprobar cada cambio de regla antes de habilitarlo. Mantener lo demás vigente.
- [ ] Dibujar la ampliación de [Conexiones MCP](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md),
  Mis conexiones, elección de cuenta y confirmaciones según la [base visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md).
  Incluir celular, cancelación, proveedor incompatible, permisos insuficientes, conexión sin herramientas, revocación y 409.
- [ ] Fijar contratos de alta, diagnóstico, autorización, retorno, desvinculación y revisión en
  `Api/Controllers/McpConnectionsController.cs`, nuevos `McpAuthorizationsController.cs` y `MyMcpConnectionsController.cs`
  en la misma carpeta, con DTO de `Api/Contracts/`. Documentar rutas, permisos y errores localizados. Exportar
  OpenAPI y ejemplos sin secretos. Probar inventario y módulo apagado.

#### Corte 1 · Separar servidor, autorización y uso

- [ ] Probar que A no pueda consultar, listar, reemplazar ni desconectar el vínculo de B manipulando un identificador.
  Probar que administrar el catálogo no otorgue permiso de ejecución. Cubrir baja de usuario y dos altas concurrentes.
- [ ] En `Domain/McpConnection.cs`, nueva `Domain/McpAuthorization.cs` y `Domain/McpConnectionTool.cs` separar destino
  y política, autorización de cuenta y aprobación de herramienta. Una autorización vigente por conexión y titular,
  o una empresarial sin titular personal. Exigir unicidad también para la fila empresarial sin usuario. Obtener al titular
  de la sesión. Una misma URL admite conexiones distintas. Separar revisión de acceso de la rotación normal de tokens.
- [ ] Adaptar `Infrastructure/Persistence/Configurations/`, repositorios, `Persistence/Readers/McpReader.cs` y
  `Security/McpKeyRing.cs`. Vincular el cifrado al contexto de uso. Migrar las conexiones actuales como empresariales
  de Inicio con los mismos permisos, secretos, herramientas y estado. Probar copia, descifrado y reversión con datos
  sintéticos antes de retirar campos anteriores. Seguir la [receta de migración](../guides/migracion.md).
- [ ] En `Domain/McpPermissions.cs` y `Application/Services/McpConnectionService.cs` conservar lectura y administración,
  separar vincular cuenta propia, proponer destinos y ejecutar por herramienta y canal. Seguir
  [permiso nuevo](../guides/permiso-nuevo.md). Actualizar con revisión y 409. Cambiar de destino o de modalidad
  invalida autorizaciones y aprobaciones anteriores. Pausar deja de ofrecer y ejecutar al instante.

#### Corte 2 · Conectar por URL y mantener la sesión

- [ ] En `IT/Mcp/McpTransportPolicyTests.cs` ensayar servidor público, 401 con y sin metadatos, 403 por alcance,
  sitios con subruta, respuesta HTML, versión incompatible, SSE, timeout y redirección privada. Distinguir fallas
  de red, autenticación, catálogo y compatibilidad sin mostrar respuestas remotas crudas.
- [ ] Ampliar `Infrastructure/Transport/StreamableHttpMcpClient.cs` y `McpAddressPolicy.cs` de la misma carpeta.
  Conservar negociación de las revisiones 2025 existentes, cubrir 2025-06-18 y probar el transporte 2026-07-28
  con metadatos por solicitud y detección de revisiones anteriores. Negociar con operaciones de descubrimiento
  sin efectos. Nunca repetir una acción para averiguar la versión. Acotar DNS, conexión, tiempo, bytes y páginas.
- [ ] Implementar el descubrimiento OAuth en `Infrastructure/Transport/McpOAuthClient.cs` detrás de un puerto
  de Application. Leer el desafío del recurso y los metadatos estándar, contemplar la ruta del recurso y del emisor,
  validar emisor, recurso y destinos. Aplicar HTTPS y protección de red a **cada** URL, resolución y salto,
  incluidos metadatos, registro, token y revocación. Bloquear destinos privados y reenvío de credenciales entre sitios.
- [ ] Usar registro previo si está configurado, documento de identidad del cliente si el servidor lo admite y registro
  dinámico cuando esté anunciado y permitido. Si exige un alta manual, mostrar la dirección de retorno exacta y
  qué dato falta. No prometer conexión automática a un servidor que exige registro previo.
- [ ] En el nuevo `Application/Services/McpAuthorizationService.cs` iniciar autorización con código y PKCE S256.
  Atar el estado aleatorio de un uso y vencimiento corto a sesión, instalación, conexión, modalidad, usuario, emisor,
  recurso y retorno exacto. Validar todo al volver, pedir los alcances mínimos y canjear en backend. Probar cancelación,
  sesión cambiada, retorno adulterado, código repetido y confusión entre dos emisores. Ocultar parámetros en trazas,
  limpiar la URL de retorno y no exponer tokens en DTO, navegador, modelo o logs.
- [ ] Renovar a demanda, coordinando por vínculo entre réplicas con rotación atómica. Si se pierde una renovación
  de resultado incierto, pedir reconexión sin reutilizar el secreto anterior. Al desvincular, bloquear localmente
  aunque falle la revocación remota, informar el resultado y descartar secretos. Sin sondeos periódicos.
- [ ] En `Front/components/McpConnectionDialog.tsx`, `Front/pages/McpConnectionPage.tsx` y la nueva
  `Front/pages/MyMcpConnectionsPage.tsx`, completar el recorrido del punto 11.1. Probar dos ventanas, volver desde
  el proveedor, vínculo vencido, falta de permiso y desconexión. El diagnóstico de un 401 debe ofrecer **Conectar**
  cuando el servidor publique OAuth.

#### Corte 3 · Descubrir el catálogo y consultar desde Inicio

- [x] **Parámetros compuestos (17/12/2026).** El cliente acepta objetos declarados, listas tipadas, límites numéricos y de cantidad y negocia también `2025-06-18`. Revisa los campos internos antes de invocar. El [alcance actual](../features/mcp.md) sigue siendo de lectura en Inicio con las tres autenticaciones existentes. OAuth, identidad por usuario y WhatsApp continúan pendientes.

- [ ] En `Domain/McpToolSchema.cs`, `Application/Services/McpDiscoveryPolicy.cs` y `McpToolReviewService.cs` probar
  un catálogo de 28 herramientas con dos nombres iguales en servidores distintos, una exclusiva de B, paginación,
  altas, bajas y cambios. Descubrir con la credencial del titular. Para una conexión personal sin catálogo inicial,
  el primer vínculo permite revisar solo metadatos de herramientas para la aprobación local, sin compartir resultados
  ni credenciales. Explicar esta visibilidad al vincular. Un permiso adicional de B nunca amplía lo que A puede usar.
- [ ] Conservar revisión de descripción y sello del esquema. Incluir tipo de efecto y canales.
  Marcar lo incompatible con motivo y mantener el resto disponible. Altas y cambios relevantes
  quedan sin ejecutar hasta aprobación. Revisar al vincular, a pedido y al usar. Sin descargar el catálogo en reposo.
- [ ] En `Front/components/McpTools.tsx` y `McpToolDialog.tsx` permitir buscar, filtrar y aprobar lecturas por lote con
  permiso y canales explícitos. Las indicaciones de escritura o efecto dudoso requieren el corte 6. Una etiqueta remota
  por sí sola no demuestra que una herramienta sea segura. Preferir cuentas con alcance de solo lectura.
- [ ] Separar la cantidad habilitada del presupuesto por turno. Migrar el tope actual de cuatro a la cantidad ofrecida
  simultáneamente, respetando las 16 definiciones totales y los límites del proveedor. En
  `IA/AiAssistantCapabilityCatalogPolicy.cs` y `Application/Channels/McpAssistantCapabilitySource.cs` filtrar permisos
  primero. Permitir al modelo buscar en el catálogo aprobado por nombre y descripción y cargar otra selección
  acotada antes de leer. Sellar el conjunto autorizado por revisión y las selecciones concretas antes de usarlas.
  Los alias identifican conexión, modalidad y herramienta sin exponer el secreto. No truncar siempre a las primeras cuatro.
- [ ] Probar desde Inicio que la herramienta 28 es alcanzable por su propósito, que una oculta es inaccesible incluso
  por nombre y que quitar permiso entre oferta y ejecución bloquea la llamada. En `IA/AiAssistantExecutionService.cs`
  verificar el sello contra la sesión real. Tratar resultados como datos externos, limitar contenido y mostrar el origen.
  Verificar que la misma pregunta con A y B devuelva resultados distintos y que la empresa no sustituya a ninguno.

#### Corte 4 · Consultar desde WhatsApp con la identidad vinculada

- [ ] Probar dos servidores MCP activos y una cuenta personal y empresarial en la misma instalación. En
  `WA/WhatsAppAssistantCapabilityPolicy.cs` y `WA/WhatsAppAssistantAccessPolicy.cs` resolver las capacidades
  instaladas por identificador y versión con permisos por oferta. Extender el contrato común en
  `src/ArquitecturaBase.Application/Models/Assistant/AssistantCapabilityModels.cs` con la selección opaca que permita
  revalidar una lectura al entregar. Reutilizar `IAssistantCapabilitySource`. Rechazar claves duplicadas.
  Preservar turnos anteriores sin elegir la primera fuente por orden de registro ni depender del piloto SQL.
- [ ] Adaptar el catálogo y la ejecución de IA al contexto `whatsapp-assistant` con modo automático, actor igual al
  titular vinculado, permiso efectivo, canal habilitado y sin adjuntos. Permitir tanto conexión personal como empresarial
  al usuario autorizado. Mantener fuera grupos, contactos sin vínculo, pruebas de operador, sugerencias, atención
  manual y datos de terceros. Comprobar las reglas del agente y la ventana de envío. No identificar por texto o
  teléfono solo. No abrir consultas a clientes anónimos por habilitar WhatsApp.
- [ ] En `WA/WhatsAppAssistantDispatchService.cs`, `WA/WhatsAppAssistantReplyPolicy.cs` y `WA/WhatsAppChatDispatchService.cs`
  verificar usuario activo, contacto, `LinkRevision`, modo, permiso, fuente y revisión al pedir, ejecutar, encolar
  y justo antes de enviar por Meta. Descartar al cambiar el vínculo, tomar el chat una persona o llegar un pedido
  que reemplace al anterior. Una falla al enviar no vuelve a llamar al MCP.
- [ ] Antes de habilitar el canal, proteger pregunta, respuesta y confirmación en la bandeja compartida. En
  `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppChatReader.cs` y las proyecciones
  de lista, búsqueda, eventos y avisos, mostrar solo una indicación neutra a quien carece de acceso. Proteger el ingreso
  desde la recepción en chats habilitados hasta clasificarlo. Mantener cifrado, retención y aislamiento al derivar.
  No incluir contenido privado en explicaciones del operador, vistas previas, notificaciones ni contexto de otro usuario.
- [ ] En `IT/WhatsApp/` probar dos empleados con la misma pregunta, un contacto sin vínculo, cambio de titular con
  mensaje en cola, operador, permiso retirado, módulo apagado y dos MCP simultáneos. Verificar que la falta de
  autorización produce una aclaración segura sin resultados y que los flujos de formularios y soporte siguen funcionando.

#### Corte 5 · Buscar, abrir detalle y paginar de forma controlada

- [ ] En `IA/AiAssistantExecutionService.cs` y `IA/AiAssistantContextPolicy.cs` reproducir búsqueda y detalle rechazados
  por la regla actual. Leer la nueva versión del sello antes de empezar a escribirla en un despliegue posterior.
  Un turno antiguo conserva sus restricciones. El primer acceso fija conexión, cuenta, canal y revisión para esa cadena.
- [ ] Habilitar continuación solo entre lecturas aprobadas para esa fuente. Definir en Configuración qué resultados
  estructurados pueden alimentar qué argumentos tipados, por ejemplo identificador de detalle o cursor. El servidor
  valida procedencia y límites. Texto libre remoto no habilita llamadas, destinos, permisos ni acciones. Si falta
  una continuación verificable, pedir precisión. Bloquear en la misma tanda y en las siguientes el cruce de cuentas,
  servidores, archivos, datos internos sensibles y escrituras. Mantener el aislamiento también en repreguntas.
- [ ] Limitar pasos, páginas, bytes, tiempo y costo por turno. Detectar argumentos repetidos y cursor circular.
  Reservar margen para redactar la respuesta. Probar dos proveedores con políticas de paralelismo distintas,
  instrucciones maliciosas en una respuesta, timeout, resultado parcial y cambio de esquema. Informar qué se pudo
  comprobar sin presentar un parcial como total.

#### Corte 6 · Ejecutar acciones con confirmación en los dos canales

- [ ] En ADR y `Application/Services/McpToolReviewService.cs` separar leer, preparar y ejecutar cambios. Escrituras
  desactivadas por defecto, con permiso, cuenta y canal aprobados por herramienta. Probar que una herramienta remota
  que cambia datos nunca se ejecuta por descubrirla, probar conexión, leer una respuesta o reabrir el chat.
- [ ] Crear `Application/Services/McpActionService.cs` y una operación durable en el módulo. A partir de un pedido
  explícito, presentar herramienta, cuenta, destino, valores, efecto y alcance. La preparación local no llama a la
  herramienta de escritura. Si el proveedor exige una preparación remota, admitirla solo con contrato revisado y
  sin efecto de negocio. La evidencia externa no rellena una escritura automáticamente. Ante «ese pendiente»,
  pedir que la persona elija el elemento de forma inequívoca antes de preparar.
- [ ] En Inicio usar la confirmación autenticada. En WhatsApp, botón de un uso ligado a la operación y al chat
  vinculado. Para operaciones sensibles o destructivas, solicitar confirmación en la app autenticada. Mostrar
  cancelar, vencimiento y resultado. Un «sí» suelto, un mensaje reenviado o una instrucción del modelo no confirma.
- [ ] Sellar actor, vínculo, canal, operación, argumentos normalizados, herramienta y revisiones. Al confirmar,
  revalidar todo y reclamar la operación una sola vez. Si cambia un valor, volver a mostrar el resumen.
  Registrar resultado sin contenido sensible. Usar idempotencia del proveedor si existe. Ante pérdida de respuesta
  tras el envío, marcar resultado incierto y conciliar antes de repetir. Sin garantía del proveedor, impedir reenvío
  automático. Separar ejecución de entrega del recibo.
- [ ] En `IT/Mcp/McpActionTests.cs` probar crear, asignar, cancelar, doble clic entre dos hosts, webhook repetido,
  revocación, confirmación de otra cuenta, caída después del envío y reinicio. Exigir cero cambios antes de confirmar
  y una sola invocación en la prueba de duplicados. Para un proveedor sin garantías, explicar qué queda por verificar.

### 11.4. Verificación y puesta en marcha

| Orden | Prueba de salida | Evidencia para habilitar |
|---|---|---|
| 1. Laboratorio | Dos servidores simulados independientes, público, clave y OAuth. Dos personas y una cuenta empresarial. | Mismo binario y distinta configuración. Sin secretos en logs, telemetría, errores, ejemplos ni entradas del modelo. |
| 2. Inicio | Servidor real de prueba con subruta, registro dinámico, PKCE, renovación y catálogo amplio. Repetir con otro proveedor. | Alta desde cero, consulta de ambos titulares y empresarial, desconexión, permisos y renovación verificados. |
| 3. WhatsApp | Números de prueba vinculados y uno sin vincular. Enviar, cambiar de cuenta, revocar, editar permisos y abrir la bandeja como operador. | Respuesta en el teléfono correcto, sin exposición cruzada ni reenvío de datos pendientes. Registrar por separado simulación y piloto con Meta. |
| 4. Continuaciones y cambios | Búsqueda, detalle y paginación. Sobre datos descartables, acción confirmada, cancelada y de estado incierto. | Medir acierto, llamadas, duración, costo, bloqueos y duplicados por modelo y canal. Sin escrituras en producción para calificar. |

- [ ] Backend por corte. Ejecutar `dotnet build ArquitecturaBase.slnx` sin advertencias y las pruebas rápidas del área.
  Ejemplo de integración al cerrar la tarea desde la raíz del back.

  ```powershell
  dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Modules.Mcp.McpEndpointsTests"
  ```

- [ ] Al cerrar cada tarea, unitarios y arquitectura enteros e integraciones afectadas según
  [validar un cambio](../guides/validar-un-cambio.md). Ampliar `harnesses/assistant-qualification/fixtures/mcp-read-cases.json`
  y ejecutar `./harnesses/assistant-qualification/run.ps1 -CaseSet mcp-read -Mock`. Incluir instalación sin MCP,
  sin IA, sin WhatsApp y sin Bases externas. Verificar paridad de idiomas, rutas y contratos. Si se levantó Aspire, `aspire stop`.
- [ ] Desde el front ejecutar `npx tsc -b`, `npm run lint`, `npm run test -- src/features/mcp` y las pruebas de las áreas
  tocadas. Revisar `npx playwright test src/test/visual/mcp.spec.ts` y escenas afectadas de cuenta, Inicio y WhatsApp
  usando el carril del repositorio. Hacer el recorrido de autorización en navegador y en celular. Suite completa diaria.
- [ ] Desplegar por instalación. Mantener separadas la habilitación de nuevas cuentas, WhatsApp, continuaciones y
  escrituras. Ante fallas pausar herramienta, canal o conexión, invalidar pendientes y conservar la configuración previa
  de lectura en Inicio. No restaurar secretos revocados al retroceder. Registrar fecha, versiones, pruebas, revisión
  y pendientes en cada corte. Al cerrar actualizar las fuentes de [MCP](../features/mcp.md),
  [IA](../features/inteligencia-artificial.md) y [WhatsApp](../features/whatsapp.md), las guías de operación y el manual,
  y seguir la [auditoría documental](../guides/auditar-documentacion.md).

**Alcance de compatibilidad.** Servidores remotos HTTPS con Streamable HTTP y herramientas compatibles. Quedan fuera
ejecutables locales por stdio, transporte SSE antiguo independiente, autenticaciones propietarias sin contrato conocido
y ejecución automática de cualquier herramienta descubierta. Al comenzar cada corte, contrastar las versiones de
[autorización MCP](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization),
[transporte](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports),
[herramientas](https://modelcontextprotocol.io/specification/2026-07-28/server/tools) y
[seguridad](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices).
