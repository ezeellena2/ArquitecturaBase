# Verificación sobre el código: plan genérico de módulos por instalación, diagnóstico de WhatsApp, bases externas por túnel y MCP

Fecha: **2026-12-07**  
Alcance verificado: [`docs/plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md`](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md), [`docs/guides/modulos-por-instalacion.md`](../guides/modulos-por-instalacion.md) y [`docs/guides/conectar-base-externa-por-tunel.md`](../guides/conectar-base-externa-por-tunel.md).

Este registro separa lo **comprobado línea por línea en el código o en documentación oficial** de lo que queda por elegir en los tableros visuales de Claude antes de codificar las Etapas 2, 3 y 4.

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
