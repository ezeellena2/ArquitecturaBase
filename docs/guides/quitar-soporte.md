# Quitar Soporte

Para un derivado que no tiene un soporte en Jira. No apagues la conexión para simular la retirada: sin
`Helpdesk:Jira:BaseUrl` el módulo ya queda apagado, pero sigue en el código, en el catálogo de permisos y en la base.
Quitá código, configuración y rutas, y generá la migración del modelo nuevo. La regla del área está en
[Soporte](../features/soporte.md) y la decisión, en el [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md).

Quitar el módulo borra sus tablas, con los pedidos de la instalación y su cola de envío: respaldá la base si querés
conservarlos. Un pedido que todavía estaba «Enviando» o «No se pudo enviar» no llega a Jira. Los tickets ya creados
siguen en el proyecto de soporte, con la etiqueta de la instalación. Las capturas y los videos quedan en el almacenamiento
privado con su metadata del núcleo (`StoredFiles`): la migración no los borra. El permiso neutral de subida directa
(`IPrivateFileUploadGrantIssuer`), el rol `Storage Blob Delegator`, el CORS del Storage y `connect-src` son del núcleo de
archivos privados y se quedan. **La cuenta y el token de Jira no se revocan:** son los mismos para todas las instalaciones.
El núcleo no nombra el módulo: WhatsApp, formularios, IA y ARCA siguen igual.

## Backend

1. Leé [módulos opcionales](../architecture/backend.md#módulos-opcionales), la [regla de Soporte](../features/soporte.md)
   y [migración](migracion.md).
2. Borrá las carpetas del módulo: `Modules/Helpdesk` en los cuatro proyectos de `src`, en los de `tests` que la tengan y
   en `harnesses/assistant-qualification`, y `TestFeatures/Modules/Helpdesk` donde exista. Antes de borrar, verificá que
   cada ruta esté dentro de tu proyecto. No toques los otros módulos.

   ```bash
   git ls-files -- 'src/**/Modules/Helpdesk/**' 'tests/**/Modules/Helpdesk/**' 'harnesses/**/Modules/Helpdesk/**' | cut -d/ -f1-2 | sort -u
   rm -rf src/ArquitecturaBase.Domain/Modules/Helpdesk \
          src/ArquitecturaBase.Application/Modules/Helpdesk \
          src/ArquitecturaBase.Infrastructure/Modules/Helpdesk \
          src/ArquitecturaBase.Api/Modules/Helpdesk \
          tests/*/Modules/Helpdesk \
          tests/*/TestFeatures/Modules/Helpdesk \
          harnesses/assistant-qualification/Modules/Helpdesk
   ```

3. En `src/ArquitecturaBase.Api/Program.cs`, quitá los `using` marcados con `// módulo Soporte` y el bloque del módulo,
   con su comentario:

   ```csharp
   // Módulo Soporte (ADR 0036). Para quitarlo: este bloque, los using marcados y docs/guides/quitar-soporte.md.
   if (moduleSwitches.IsModuleEnabled("Helpdesk"))
   {
       builder.Services
           .AddHelpdeskApplication()
           .AddHelpdeskInfrastructure(builder.Configuration)
           .AddHelpdeskApi();
   }
   ```

4. Quitá lo que nombra al módulo fuera de sus carpetas:
   - el caso de Soporte en `DisabledModuleIntegrationTests.cs` y las referencias al interruptor `Modules:Helpdesk:Enabled` en `appsettings.json` y en las variables de `provision-azure.sh`;
   - el arnés de calificación: borrá `harnesses/assistant-qualification/fixtures/helpdesk-classification-cases.json`, sacá
     `"helpdesk-classification"` del `ValidateSet` de `run.ps1` y el set de la clasificación de Soporte de
     `harnesses/assistant-qualification/README.md`, y en `harnesses/assistant-qualification/AGENTS.md` lo que nombra a
     `Modules/Helpdesk` y a `helpdesk-classification`. Si el set queda en `run.ps1`, el `--self-test` del arnés falla en
     `Channel_dictation_case_set_runs_only_the_dictated_cases`, que compara lo que ofrece con los sets que conoce;
   - en `harnesses/assistant-qualification/Program.cs`, sacá de `DiagnosticSourceFiles` sólo
     `"HelpdeskAssistantCapabilitySource.cs"` con la coma que le sigue;
   - en `tests/ArquitecturaBase.ArchitectureTests/AssistantConversationOfferTests.cs`, sacá de `NotOffered` sólo
     `"helpdesk.classify@1"` con la coma que le sigue;
   - los casos de `harnesses/assistant-qualification/fixtures/agent-cases.json` que piden Soporte, cada uno en `es` y en `en`:
     `agent-silence-support`, `agent-support-listed` y `agent-no-handoff-support-and-data`. Sin el módulo, `channel-agent`
     corta antes del primer caso. Ajustá en `AgentOfflineChecks.cs` los controles que los nombran o los cuentan.
     `agent-support-absent` se queda: comprueba que no se ofrezca. El set `channel-support` necesita el módulo y deja de poder
     correrse;
   - en el `.editorconfig` de la raíz, la sección
     `[src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/HelpdeskInfrastructureRegistration.cs]`, que suprime `EXTEXP0001`;
   - la sección `Helpdesk` de `src/ArquitecturaBase.Api/appsettings.json` (con `RequestsPerHour` y `VideoUploadsPerHour`) y, si es la última,
     también la coma que cierra la sección anterior;
   - las claves `Helpdesk.*` de `Errors.resx` y `Errors.en.resx`. Si queda una,
     `ErrorCodeTests.Every_error_key_belongs_to_a_code_declared_in_domain` falla y la nombra;
   - en `docs/deploy/provision-azure.sh`, las variables `HELPDESK_JIRA_*` del encabezado, el control que frena con la
     configuración a medias, el secreto del token y los valores `Helpdesk__*` de la Container App; en
     [despliegue](despliegue.md), lo que nombre a `Helpdesk:*`; en `docs/deploy/README.md`, la fila de
     `HELPDESK_JIRA_*` y la trampa de Soporte, y en `docs/deploy/azure-dev.md`, el pendiente de renovar el token;
   - en `tests/ArquitecturaBase.ArchitectureTests/installation-credentials-script.test.sh`, el secreto `helpdesk-jira-token`,
     `MODULES_HELPDESK_ENABLED` y las variables `HELPDESK_JIRA_*` de sus casos;
   - en `.claude/skills/publicar-en-azure/SKILL.md`, las entradas `HELPDESK_JIRA_*` del diccionario `mine`, el párrafo de
     Soporte y el de la cuenta de servicio, con el bloque que renueva el token;
   - la configuración externa `Helpdesk:*` del host (user-secrets o variables `Helpdesk__*`) y, en cada Container App, las
     variables `Helpdesk__*` y el secreto del token.
5. El módulo no agrega paquetes: `Directory.Packages.props` y los `.csproj` no cambian.
6. **Conservá todas las migraciones anteriores**: nombran las entidades con cadenas y compilan sin el módulo. Generá
   `RemoveHelpdesk` sobre el código ya borrado, antes de levantar la app:

   ```bash
   dotnet restore ArquitecturaBase.slnx
   dotnet ef migrations add RemoveHelpdesk --project src/ArquitecturaBase.Infrastructure --startup-project src/ArquitecturaBase.Api --output-dir Persistence/Migrations -- --environment Development --ConnectionStrings:appdb "Host=build;Database=build;Username=build;Password=build" --ConnectionStrings:cache "localhost:6379"
   ```

   `Up` borra sólo las tablas del módulo, las que empiezan con `Helpdesk`. Si aparece otra tabla, como `StoredFiles`,
   algo se borró de más. `Down` las recrea.

   Después compilá, revisá que el modelo no tenga cambios pendientes y corré todos los tests:

   ```bash
   dotnet build ArquitecturaBase.slnx
   dotnet ef migrations has-pending-model-changes --project src/ArquitecturaBase.Infrastructure --startup-project src/ArquitecturaBase.Api -- --environment Development --ConnectionStrings:appdb "Host=build;Database=build;Username=build;Password=build" --ConnectionStrings:cache "localhost:6379"
   dotnet test
   ```

   Aplicala con el bundle antes de la imagen nueva ([despliegue](despliegue.md#el-orden-bundle-después-imagen)), con
   las rutas y los workers de Soporte de la versión vieja detenidos. Los permisos `helpdesk.*` quedan sin efecto, porque el
   catálogo ya no los tiene. Siguen guardados aunque edites el rol. Si volvés a agregar el módulo, revisá los roles
   porque esos permisos vuelven a valer.

## Front

Quitá la feature de Soporte de `src/features` y lo que la compone afuera:

- En `src/app/routes.tsx`, las rutas protegidas por `helpdesk.request` de `/soporte` (con `/soporte/nuevo`) y la ruta
  `/configuracion/soporte` protegida por `settings.manage`.
- En `src/layouts/navigation.ts`, el ítem de Soporte al pie del menú y el de Configuración › Soporte, con sus textos en
  `common.json`, en español y en inglés; y en `src/layouts`, la barra global de grabación de pantalla.
- Su namespace de `src/locales/{es,en}`. Se carga solo, no hay que registrar nada más.
- Sus escenas de `src/test/visual`, sus datos de prueba (incluido `src/test/fixtures/helpdesk-http`) y sus capturas, y lo
  que les sume `src/test/visual/fixtures.ts`.

Las piezas de `src/shared` que usa la pantalla (el ícono de ayuda, las miniaturas de las capturas y del video) son de la
biblioteca común y se quedan, aunque alguna quede sin otro uso.

```powershell
npm run build
npm run lint
npm run test
npm run test:visual
```

## Documentación

En el backend:

- Borrá `docs/features/soporte.md`. El [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md) queda como decisión
  registrada, y su fila del [índice de ADR](../decisions/README.md) anota que el módulo se quitó.
- Buscá lo que enlaza a lo borrado y arreglalo:

  ```bash
  git grep -lE "features/soporte\.md|quitar-soporte\.md|[(]soporte\.md" -- '*.md' ':!docs/history' ':!docs/reviews'
  ```

- En `AGENTS.md`, Helpdesk en la lista de módulos opcionales y el enlace a la feature en «Más documentación»; en
  [`backend.md`](../architecture/backend.md#módulos-opcionales), su guía de quitar; en el
  [índice de premisas](../architecture/premisas-de-la-plantilla.md), lo que nombre a Soporte; en el
  [mapa de instrucciones](../architecture/mapa-de-instrucciones.md), el bloque de Soporte con sus filas.

En el front, `docs/design/soporte.md`, lo que nombre a Soporte en `docs/design/visual-baseline.md`, su fila del
[mapa](../../../ArquitecturaBaseFront/docs/mapa-de-instrucciones.md) y su párrafo de `src/features/AGENTS.md`. El mismo
`git grep`, sumando `design/soporte`.

Seguí la [auditoría documental](auditar-documentacion.md). Al terminar «Sin rastros», borrá también esta guía.

## Sin rastros

```bash
git grep -nE '\bHelpdesk|\bhelpdesk\b' -- . ':!docs' ':!src/ArquitecturaBase.Infrastructure/Persistence/Migrations' ':!tests/ArquitecturaBase.ArchitectureTests/MigrationCoexistenceTests.cs'
```

En el backend no devuelve nada: quedan sólo las migraciones, las anteriores y `RemoveHelpdesk`, y la excepción de convivencia de `AddHelpdeskSystemRequestsAndConfirmation` en `MigrationCoexistenceTests.cs`, que nombra una migración que se conserva; el filtro las deja afuera.
Sin `-i`, para no encontrar `helpDesk` ni `HelpDesk`, que en los tests de usuarios nombran a una mesa de ayuda del núcleo.
En el front, corré `git grep -nE '\bHelpdesk|\bhelpdesk\b' -- src ':!src/test/fixtures'`, y revisá a mano lo que diga
«soporte»: la palabra también es común.
