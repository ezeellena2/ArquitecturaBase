# Verificación sobre el código: plan genérico de módulos por instalación, diagnóstico de WhatsApp, bases externas por túnel y MCP

Fecha: **2026-12-07**  
Alcance verificado: [`docs/plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md`](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md), [`docs/guides/modulos-por-instalacion.md`](../guides/modulos-por-instalacion.md) y [`docs/guides/conectar-base-externa-por-tunel.md`](../guides/conectar-base-externa-por-tunel.md).

Este registro separa lo **comprobado línea por línea en el código o en documentación oficial** de lo que queda por elegir en los tableros visuales de Claude antes de codificar las Etapas 2, 3 y 4.

La [revalidación del 09/12/2026](#revalidación-del-09122026) da el estado vigente. Las primeras tres secciones conservan la revisión previa a la elección de los tableros y la aceptación de los ADR.

---

## 1. Hechos verificados en el código de ambos repositorios

### 1.1. Composición de módulos, controllers MVC, permisos y anillos de cifrado

- **`src/ArquitecturaBase.Api/Program.cs` (líneas 43–72):** los cinco módulos opcionales actuales (`WhatsApp`, `ArtificialIntelligence`, `Arca`, `Helpdesk`, `BusinessForms`) se registran en bloques independientes `Add<Módulo>Application().Add<Módulo>Infrastructure(...).Add<Módulo>Api()`. Ningún archivo del núcleo fuera de `Program.cs` los referencia (`tests/ArquitecturaBase.ArchitectureTests/ModuleBoundaryTests.cs`, líneas 16–32).
- **`src/ArquitecturaBase.Api/DependencyInjection.cs` (línea 59):** `services.AddControllers()` descubre todos los controllers públicos compilados en `ArquitecturaBase.Api.dll`. Omitir `Add<Módulo>Api()` en `Program.cs` sin filtrar los controllers del módulo en MVC deja sus rutas expuestas sin servicios ni políticas de `RateLimiter` (`500` y falla de OpenAPI). Por eso la Etapa 1 incluye `DisabledModuleControllerFeatureProvider` en `Api/Hosting/`.
- **`src/ArquitecturaBase.Application/DependencyInjection.cs` (líneas 60–97):** el núcleo ya registra con `TryAdd*` implementaciones apagadas/no disponibles para todos los puertos hacia módulos (`UnavailableWhatsAppLoginCodeSender`, `DisabledWhatsAppInvitationSender`, `DisabledPhoneNumberVerificationNotifier`, `IStructured*`, `IAssistant*`).
- **Permisos efectivos (`docs/architecture/backend.md`, línea 59; `ADR 0010`):** `IPermissionCatalog` compone `Permissions.All` con las `IPermissionCatalogSource` registradas en DI. Cuando un módulo no ejecuta `Add<Módulo>Application()`, sus permisos dejan de existir como permisos efectivos en `RoleSeeder`, `Roles` y `PermissionService` (`/api/auth/me`), incluso si una base ya tenía filas históricas en `RolePermissions`.
- **Anillos de cifrado al arranque (`ValidateOnStart`):**
  - `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/ArtificialIntelligenceInfrastructureRegistration.cs` (líneas 24–25) exige `ArtificialIntelligence:SecretProtection` con `ValidateOnStart()`.
  - `src/ArquitecturaBase.Infrastructure/Modules/Arca/ArcaInfrastructureRegistration.cs` (líneas 46–47) exige `Arca:SecretProtection` con `ValidateOnStart()`.
  - Consecuencia verificada: con `Modules:<Módulo>:Enabled = false` no se llama a `Add<Módulo>Infrastructure(...)` y la instalación arranca sin necesitar ese anillo; además, los dos módulos nuevos con anillo (`ExternalDatabases` y `Mcp`) deben traer `Enabled = false` por defecto en `src/ArquitecturaBase.Api/appsettings.json` para no romper despliegues existentes que aún no aprovisionaron sus anillos.
- **Esquema único de EF Core (`src/ArquitecturaBase.Infrastructure/Persistence/ApplicationDbContext.cs`, línea 65):** `ApplyConfigurationsFromAssembly` registra todas las `IEntityTypeConfiguration<T>` del ensamblado `Infrastructure`, preservando una única cadena de migraciones e imagen Docker entre instalaciones.

### 1.2. Costuras verificadas en `ArquitecturaBaseFront`

- **`src/app/AuthenticatedHome.tsx` (líneas 92–111):** ya comprueba `installedFeatures?.includes("assistant")` antes de montar `AiAssistantPage`, y `installedFeatures?.includes("forms")` antes de envolver con `FormsProposals`. Funciona sin cambios tanto sin `WhatsApp` como sin `BusinessForms` o sin `ArtificialIntelligence`.
- **`src/app/FormMenuShell.tsx` (línea 26) y `src/app/UserDataSectionShell.tsx` (línea 39):** ya verifican `installedFeatures?.includes("forms") === true`.
- **`src/app/FormOverviewShell.tsx` (líneas 14–22):** hoy consulta `formapprovals.decide` y `formdocuments.read` sin chequear `installedFeatures?.includes("forms")`; aunque `IPermissionCatalog` ya quita esos permisos cuando `BusinessForms` está apagado, la Etapa 1 suma el chequeo explícito de `"forms"` para mantener paridad con `FormMenuShell` y `UserDataSectionShell`.
- **`src/features/helpdesk/components/HelpdeskProblemReporter.tsx` (línea 19) y `src/features/usage/pages/UsagePage.tsx` (líneas 38–39):** ya comprueban `installedFeatures` (`"helpdesk"`, `"assistant"` y `"whatsapp"`).
- **`src/app/routes.tsx` (líneas 165–178):** `/configuracion/whatsapp`, `/configuracion/formularios` y `/configuracion/soporte` cuelgan de `ProtectedRoute permission="settings.manage"` (permiso del núcleo). Sin un guard `feature` en `ProtectedRoute`, escribir esa URL a mano con el módulo apagado montaría la pantalla y dispararía un `GET` que recibe `404`. La Etapa 1 agrega `feature?: string` a `ProtectedRoute` para responder con `NotFoundPage`.
- **Pantallas transversales con menciones a WhatsApp:** `src/features/profile/pages/ProfilePage.tsx` (`WhatsAppChatCard.tsx` y `LoginMethodsCard.tsx`), `src/features/users/components/UserFormDialog.tsx` y menciones de canal en `src/features/business-forms` requieren condicionarse a `installedFeatures.includes("whatsapp")` en la Etapa 1.

---

## 2. Hechos verificados en documentación externa oficial

- **GitHub Free con repositorios públicos (`docs.github.com`):** minutos gratuitos de GitHub Actions (incluidos runners Windows para los shards visuales de Playwright en `.github/workflows/deploy.yml`), Environments con `Required reviewers` (`.github/workflows/publish-azure.yml`) y rulesets en `main` siguen disponibles sin costo fijo mensual siempre que ningún nombre de cliente, IP, topología ni secreto entre al repositorio.
- **Cloudflare Tunnel TCP + Azure Container Apps Consumption (`developers.cloudflare.com/cloudflare-one`):** Container Apps Consumption no expone `/dev/net/tun` a contenedores sin privilegios; `cloudflared access tcp --hostname <host> --url 127.0.0.1:<port>` funciona íntegramente en espacio de usuario autenticándose con `CF-Access-Client-Id` / `CF-Access-Client-Secret` y abre un puerto TCP local real compatible con `Microsoft.Data.SqlClient` (a diferencia de Tailscale `userspace-networking`, que solo ofrece proxy SOCKS5/HTTP).
- **SQL Server solo lectura:** `ApplicationIntent=ReadOnly` en `Microsoft.Data.SqlClient` es únicamente una pista de enrutamiento para réplicas Always On y **no bloquea sentencias de escritura**; la garantía real exige un login SQL limitado a `db_datareader` y la verificación activa de ausencia de roles de escritura (`IS_SRVROLEMEMBER` / `IS_MEMBER`) al probar la conexión.
- **Meta Graph API `/debug_token` (`developers.facebook.com/docs/facebook-login/guides/access-tokens/debugging-and-error-handling`):** `GET /debug_token?input_token={token}&access_token={token}` devuelve `data.app_id` y `data.application`, permitiendo mostrar en la zona «Conexión» de `Configuración › WhatsApp` a qué aplicación de Meta pertenece el token activo sin exponer el secreto.

---

## 3. Decisiones y diseños pendientes antes de codificar cada etapa

1. **Aprobación de los ADR `0040`, `0041` y `0042`** redactados en la sección 3 del [plan maestro](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#3-etapa-0--decisiones-de-arquitectura-adr-propuestos-antes-de-codificar).
2. **Elección de los 3 tableros en el Artifact de Claude** ([fundamento visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md)):
   - **Lienzo 1:** zona «Conexión» en `Administración › Configuración › WhatsApp` (Etapa 2).
   - **Lienzo 2:** pantalla `Administración › Configuración › Bases externas` (Etapa 3).
   - **Lienzo 3:** pantalla `Administración › Configuración › Conexiones MCP` (Etapa 4, incluyendo si las herramientas descubiertas se administran en vista maestro/detalle o en ruta hija `/configuracion/mcp/:connectionId`).

## Revalidación del 09/12/2026

### Verificado en los chats y en Git

- **«Arquitectura base: repositorios y módulos por empresa».** Es el origen del prompt de revisión del 07/12. Planteaba GitHub Pro, repositorios privados, código por empresa y alternativas de persistencia. La entrega que siguió reformuló el alcance como módulos genéricos por instalación, con una sola imagen y una sola cadena de migraciones. El trabajo de NexoByte continuó en otro chat. [Plan maestro](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md) · [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md).
- **«Importante - este desarrollo va dsps de MW7».** Dejó los tres ADR aceptados, la especificación de cada pantalla y 16 PNG locales. Los documentos están en `main` local de ambos repositorios (`db4a5eb76` y `05435852`). El corte `1b51146f2` fijó MW7 como cierre de mensajería antes del arranque. El titular confirmó el 09/12 esperar también a EC-10. El archivo `.artifacts/antigravity/pedido-etapas-1-a-4.md` conserva el pedido de implementación.
- Las especificaciones técnicas viven en el plan y los ADR. Las visuales están en `ArquitecturaBaseFront/docs/design/`, con referencia al lienzo privado y a los PNG de `.artifacts/antigravity/etapa-*/tableros/`. Se inspeccionaron los tableros principales WC1, BE1 y MC1. El plan y los ADR definen el comportamiento. Las especificaciones visuales registran la variante elegida y sus estados.

| Etapa | Estado verificado | Fuente para implementar |
| --- | --- | --- |
| 1 · Módulos por instalación | `Program.cs` compone los cinco módulos siempre. `installedFeatures` y algunas entradas del menú ya existen. `ProtectedRoute` aún sólo mira sesión y permiso. Falta el interruptor de despliegue común y sus pruebas. | [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md) · [Guía](../guides/modulos-por-instalacion.md) |
| 2 · WhatsApp | Existe la página de Configuración. El diagnóstico **Conexión**, de sólo lectura, y `GET /api/whatsapp/settings/connection` con límite de frecuencia están pendientes. El botón «Volver a comprobar» lee el mismo endpoint. | [Diseño WC](../../../ArquitecturaBaseFront/docs/design/whatsapp-conexion.md) |
| 3 · Bases externas | El registro y la prueba de conexiones SQL Server de sólo lectura aún son diseño. El ADR pide comprobar permisos efectivos y fija el alcance de alta y prueba. Las integraciones de negocio tienen su propio plan. | [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md) · [Guía de túnel](../guides/conectar-base-externa-por-tunel.md) · [Diseño BE](../../../ArquitecturaBaseFront/docs/design/bases-externas.md) |
| 4 · MCP | El módulo y el arnés están pendientes. La variante elegida usa una ruta hija para administrar las herramientas, un tope en Configuración y herramientas de lectura para Inicio. La sincronización de catálogos sigue sus orígenes de API y conector. | [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md) · [Diseño MC](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md) · [Catálogos](../plans/2026-10-21-catalogos-con-origenes-externos.md) |

Las reglas funcionales de Bases externas y MCP se escriben con el código de sus etapas. Los tableros de Bases externas y MCP usan el `Fab` móvil y el patrón de acciones de la [base visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#botones-en-el-celular--2026-12-07). La Etapa 1 trabaja con las pantallas existentes.

El inventario actual confirma `GET /api/settings/presentation`, `GET /api/me` y `GET /api/permissions` para las pruebas del primer corte. El catálogo ya filtra los permisos históricos. Wolverine deshabilita el descubrimiento convencional y el registrador de Hangfire reconcilia los jobs recurrentes con los registrados en DI. En la Etapa 1 queda por comprobar que el módulo apagado conserva su trabajo durable y lo puede reanudar, como fija el [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md#consecuencias).

### Verificado en fuentes oficiales

- GitHub Pro habilita environments, secretos y ramas de despliegue en repos privados. Los revisores obligatorios de environments en Free, Pro y Team están disponibles para repos públicos. La documentación actual de facturación expresa el cómputo incluido de Pro como **USD 18 mensuales**, consumidos según el runner. Los 3.000 minutos del prompt eran la referencia para un runner Linux a USD 0,006/min, no una cuota de minutos indistinta. [Revisión de despliegues](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/review-deployments) · [Facturación de Actions](https://docs.github.com/en/billing/concepts/product-billing/github-actions#included-compute-usage-and-storage).
- Cloudflare documenta un puerto TCP local con `cloudflared access tcp` y recomienda Client-to-Tunnel para conexiones de larga duración. El ADR 0041 conserva el piloto del transporte elegido como verificación real. Microsoft documenta `fn_my_permissions` para listar los permisos efectivos en el contexto de la conexión. [Cloudflare](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/routing-to-tunnel/protocols/) · [SQL Server](https://learn.microsoft.com/en-us/sql/relational-databases/system-functions/sys-fn-my-permissions-transact-sql).

### Tickets y condiciones de arranque

- [AB-300](https://ezequielellena0003.atlassian.net/browse/AB-300) corresponde a MW7. `ea45da06` introdujo el cierre de código y `1a2036b0` corrigió el enrutamiento de logs de Hangfire entre hosts. La [revalidación MW4–MW7](2026-12-08-antigravity-verificacion-mw4-a-mw7.md#revalidación-local-del-09122026) registra el cierre local de los hallazgos. Queda el cierre operativo en Azure (publicación, medición y promoción). MW8 corresponde a multitenant.
- [AB-303](https://ezequielellena0003.atlassian.net/browse/AB-303) es el seguimiento de rendimiento. EC-10 es el corte que figura en el [plan EC](../plans/2026-12-08-escalabilidad-consultas-y-carga.md). Sus cambios están en `main` local de backend y frontend. Al revisar, seguía en curso la verificación conjunta. El primer corte de este desarrollo es el ADR 0040 cuando termine esa verificación.
- [AB-283](https://ezequielellena0003.atlassian.net/browse/AB-283), [AB-290](https://ezequielellena0003.atlassian.net/browse/AB-290) y [AB-291](https://ezequielellena0003.atlassian.net/browse/AB-291) corresponden a código propio por empresa. El [informe AB-290](2026-12-07-antigravity-codigo-por-empresa.md#5-verificación-de-claude-y-lo-que-eligió-el-titular-2026-12-07) registra una app con código privado por empresa. El chat posterior registra que ese alcance se reemplazó por configuración genérica. Las cuatro etapas pueden seguir con sus ADR. La decisión sobre código propio y la situación de los tickets anteriores requieren conciliar esas dos fuentes antes de retomarlos o cerrarlos.

### No verificado

- El conector de Jira no tiene acceso al sitio para esta consulta y TWG no pudo resolver el host de Atlassian. Las referencias de Jira de arriba están identificadas por los documentos existentes. Queda sin confirmar el estado en vivo y si hay tickets separados para las cuatro etapas.
- El consumo de CI, la presencia de `FRONTEND_READ_TOKEN`, los rulesets y las aprobaciones configuradas en los environments se trataron en el prompt anterior. Se pudo leer el YAML y constatar el checkout de frontend con fallback a `github.token` en CI y el uso de runners Windows para Playwright. La medición del 07/12 y la configuración de cuenta y de los environments no se revalidaron aquí. Privatizar los repositorios queda fuera del plan genérico aprobado.
- Quedan por comprobar en su etapa la respuesta real de Meta, los permisos de las credenciales y la conectividad de los túneles, incluidos los casos por instalación del prompt inicial. La pantalla de diagnóstico, el alta de conexiones y las lecturas MCP requieren su implementación antes de acreditar esos recorridos. El prellenado en vivo desde MCP no forma parte de las etapas elegidas.
