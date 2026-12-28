# Quitar Conexiones MCP

Esta receta es para un proyecto derivado que prescinde del módulo `Mcp`. Para una pausa reversible de una instalación usá [Módulos por instalación](modulos-por-instalacion.md). El módulo, su relación con Inicio y sus permisos están en [Conexiones MCP](../features/mcp.md) y el [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).

La migración elimina `McpConnectionTools` y `McpConnections`, con las conexiones, sus credenciales cifradas y las aprobaciones de herramientas. Respaldá la base y conservá por separado el anillo de protección si necesitás recuperar un respaldo. Los servidores MCP remotos siguen en sus respectivos proveedores. La retirada deja de ofrecer `mcp.tool` al asistente de Inicio.

El retiro deja inactivas las asignaciones de permisos de MCP guardadas en los roles. Si volvés a incorporar el módulo, revisá esos roles antes de habilitarlo porque las asignaciones históricas pueden recuperar efecto.

## Backend

1. En el derivado, ubicá con `git ls-files` las carpetas `Modules/Mcp` de `src`, `tests`, `TestFeatures` y `harnesses/assistant-qualification`. Retirá esas carpetas.
2. En `src/ArquitecturaBase.Api/Program.cs`, retirá los tres `using` del módulo y el bloque `IsModuleEnabled("Mcp")` que lo registra. Retirá la entrada `Modules.Mcp` de `appsettings.json`, el caso del módulo de `DisabledModuleIntegrationTests.cs`, las claves `Mcp.*` de `Errors.resx` y `Errors.en.resx` y el `Compile` enlazado a `McpMockServer.cs` en `ArquitecturaBase.Api.IntegrationTests.csproj`. En `.editorconfig`, retirá las tres secciones de `CA1502` que nombran `Modules/Mcp`: `McpServerController.cs` (Api), `McpAssistantCapabilitySource.cs` (Application) y `McpAddressPolicy.cs` (Infrastructure).
3. En el arnés de calificación del asistente, retirá `fixtures/mcp-read-cases.json` y la opción `mcp-read` de `run.ps1`, y actualizá su documentación. Conservá los casos de Inicio y las demás herramientas del asistente.
4. Revisá `docs/deploy/provision-azure.sh` y los overrides del derivado. Retirá el tratamiento de `MODULES_MCP_ENABLED`, las variables `Modules__Mcp__Enabled` y `Mcp__*`, y los secretos `mcp-installation-id` y `mcp-key-*` de esa instalación derivada.

## Front

1. Retirá `src/features/mcp`, la rama `/configuracion/mcp` con su ruta hija en `src/app/routes.tsx` y la entrada `navigation.mcp` de `src/layouts/navigation.ts`. Ajustá la prueba de orden de navegación y retirá la traducción de esa entrada y el espacio `mcp` de ambos idiomas.
2. Retirá `mcp-http` y `mcp.ts` de `src/test/fixtures`, la entrada `mcp` de `src/test/httpCohort.ts`, las escenas, capturas y fixtures visuales propios y su rama de `src/test/visual/fixtures.ts`. Conservá la rama de Bases externas cuando ese módulo siga instalado.

## Migración y comprobación

Conservá las migraciones históricas. Generá `RemoveMcp` con la [receta de migración](migracion.md). `Up` debe eliminar `McpConnectionTools` antes de `McpConnections` por su relación. `Down` recrea ambas tablas. El respaldo permite recuperar los datos.

Compilá backend y front, verificá que EF no detecte cambios pendientes y probá el derivado en una base descartable. `/api/mcp/connections` debe responder `404`, quedar fuera de OpenAPI y desaparecer de la navegación. El catálogo omite `mcp.*` y `installedFeatures` omite `mcp`. Comprobá que Usuarios y el asistente de Inicio con sus capacidades propias sigan disponibles. Aplicá el bundle antes de la imagen nueva según el [orden de despliegue](despliegue.md#el-orden-bundle-después-imagen).
