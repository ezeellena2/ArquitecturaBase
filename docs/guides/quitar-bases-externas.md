# Quitar Bases externas

Esta receta es para un proyecto derivado que prescinde del módulo `ExternalDatabases`. Para una pausa reversible de una instalación usá [Módulos por instalación](modulos-por-instalacion.md). La estructura y el túnel están en [Bases externas](../features/bases-externas.md) y el [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).

La migración elimina `ExternalDatabaseConnections` de PostgreSQL, incluida la configuración de conexión y sus credenciales cifradas. Respaldá la base y conservá el anillo de protección por separado si necesitás recuperar un respaldo. Los datos de los servidores SQL externos quedan en sus propios servidores.

El retiro deja inactivas las asignaciones de permisos de Bases externas guardadas en los roles. Si volvés a incorporar el módulo, revisá esos roles antes de habilitarlo porque las asignaciones históricas pueden recuperar efecto.

## Backend

1. En el derivado, ubicá con `git ls-files` las carpetas `Modules/ExternalDatabases` bajo `src`, `tests`, `TestFeatures` y `harnesses/assistant-qualification`. Retirá esas carpetas.
2. En `src/ArquitecturaBase.Api/Program.cs`, retirá los tres `using` del módulo y el bloque `IsModuleEnabled("ExternalDatabases")` que lo registra. Retirá la entrada `Modules.ExternalDatabases` de `appsettings.json`, el caso del módulo de `DisabledModuleIntegrationTests.cs` y las claves `ExternalDatabases.*` de `Errors.resx` y `Errors.en.resx`. En `.editorconfig`, retirá la sección de `CA1502` de `ExternalQueryCapabilitySource.cs`.
3. En el arnés de calificación del asistente, quitá de `fixtures/agent-cases.json` los casos que consultan datos, cada uno en `es` y en `en`: `agent-silence-data`, `agent-data-and-question` y `agent-no-handoff-support-and-data`. Sin el módulo, `channel-agent` corta antes del primer caso. Ajustá en `AgentOfflineChecks.cs` los controles que los nombran o los cuentan, sacá de `Program.cs` los dos archivos del módulo de `DiagnosticSourceFiles` y actualizá el `README.md` y el `AGENTS.md` del arnés.
4. Retirá `Microsoft.Data.SqlClient` del `.csproj` de Infrastructure y de `Directory.Packages.props` si tu derivado lo usa sólo para este módulo.
5. Revisá `docs/deploy/provision-azure.sh` y los overrides del derivado. Retirá el tratamiento de `MODULES_EXTERNAL_DATABASES_ENABLED`, las variables `Modules__ExternalDatabases__Enabled` y `ExternalDatabases__*`, y los secretos `external-db-*` propios de la instalación derivada. Si su sidecar `cloudflared` servía sólo a estas conexiones, retirá también su configuración al desplegar.

## Front

1. Retirá `src/features/external-databases`, la rama `/configuracion/bases-externas` de `src/app/routes.tsx` y la entrada `navigation.externalDatabases` de `src/layouts/navigation.ts`. Ajustá la prueba de orden de navegación y retirá la traducción de esa entrada y el espacio `externalDatabases` de ambos idiomas.
2. Retirá `external-databases-http` de `src/test/fixtures` y su entrada de `src/test/httpCohort.ts`. Quitá las escenas, capturas y fixtures visuales de Bases externas y su rama en `src/test/visual/fixtures.ts`. Si el derivado conserva MCP, quitá el permiso `externaldatabases.read` del fixture visual de MCP y el token de Bases externas que ese escenario agrega a `installedFeatures`.

## Migración y comprobación

Conservá las migraciones históricas. Generá `RemoveExternalDatabases` con la [receta de migración](migracion.md). `Up` debe eliminar sólo `ExternalDatabaseConnections`. `Down` recrea la estructura. El respaldo permite recuperar los datos.

Compilá backend y front, verificá que EF no detecte cambios pendientes y probá el derivado en una base descartable. `/api/external-databases` debe responder `404`, quedar fuera de OpenAPI y desaparecer de la navegación. El catálogo omite `externaldatabases.*` y `installedFeatures` omite `external-databases`. Comprobá que Usuarios y las rutas de los módulos conservados sigan disponibles. Aplicá el bundle antes de la imagen nueva según el [orden de despliegue](despliegue.md#el-orden-bundle-después-imagen).
