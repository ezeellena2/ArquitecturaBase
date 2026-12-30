# Quitar el módulo de formularios

Para un derivado que no usa formularios (`BusinessForms`). No apagues opciones para simular la retirada: quitá
código, configuración y rutas, y generá la migración del modelo nuevo. Esa migración borra las 32 tablas mapeadas del módulo
(definiciones, borradores, carpetas, versiones, catálogos, respuestas y sus resultados, reglas, diseños de PDF, sugerencias, datos
de personas, la bandeja «Documentos recibidos» con sus eventos y las propuestas de «Armar formulario con la IA», DOC6):
respaldá la base antes.

WhatsApp e IA siguen andando y ARCA queda sin emisor. Sin el módulo, el núcleo usa sus versiones apagadas de los puertos de formularios
(`DisabledStructuredFormSource`, `UnavailableStructuredRecordSink` y las demás de `Application/Channels`): WhatsApp no
encuentra formularios para mandar y el asistente pierde las capacidades de formularios: el de WhatsApp (la conversación en
Asistente, Atención manual y Probar) arma la oferta común con las declaraciones instaladas (`WhatsAppAssistantCapabilityPolicy`).
`StructuredContinuation` conserva referencias para capturas, filas ya preparadas y archivos con formulario elegido.
Sin la fuente no dan rol, no registran capacidades ni permiten ejecutarlas. Con
`UnavailableStructuredAttachmentReader` nadie puede adjuntar una planilla: Inicio no muestra el clip (el bootstrap da
`attachments` en false) y una planilla que llega por WhatsApp queda No disponible, sin bajarse. Con `UnavailableStructuredDocumentChannel` y
`UnavailableStructuredDocumentRowsChannel` los documentos que llegan por WhatsApp no pasan a la bandeja ni a una carga por filas.
Las tablas `WhatsAppFlow*` son del otro módulo y se quedan.

- **ARCA.** ARCA no tiene una ruta propia para emitir: registra para Formularios el emisor (`IStructuredRecordIssuer`), la
  consulta del padrón, los catálogos «ARCA» y el estándar «Factura» (`ArcaApplicationRegistration`), puertos del núcleo que sólo
  consume el módulo. Sin Formularios compila y arranca, pero nadie los llama: la conexión, el padrón y los comprobantes ya
  emitidos siguen, y la facturación queda sin nada que emita. Un derivado sin formularios que tampoco factura quita también
  [ARCA](quitar-arca.md); uno que factura conserva Formularios.

## Backend

1. Leé [módulos opcionales](../architecture/backend.md#módulos-opcionales), la
   [regla de formularios](../features/formularios.md) y [migración](migracion.md).
2. Borrá las diez carpetas del módulo: `Modules/BusinessForms` en los cuatro proyectos de `src` y en los cuatro de
   `tests`, y `TestFeatures/Modules/BusinessForms` en Application.UnitTests y Api.IntegrationTests. Antes de borrar,
   verificá que cada ruta esté dentro de tu proyecto. No toques los otros módulos.

   ```bash
   rm -rf src/ArquitecturaBase.Domain/Modules/BusinessForms \
          src/ArquitecturaBase.Application/Modules/BusinessForms \
          src/ArquitecturaBase.Infrastructure/Modules/BusinessForms \
          src/ArquitecturaBase.Api/Modules/BusinessForms \
          tests/ArquitecturaBase.Domain.UnitTests/Modules/BusinessForms \
          tests/ArquitecturaBase.Application.UnitTests/Modules/BusinessForms \
          tests/ArquitecturaBase.ArchitectureTests/Modules/BusinessForms \
          tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms \
          tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/BusinessForms \
          tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/BusinessForms
   ```

   Con ellas se van los controles de migraciones del módulo (`FormMigrationsTests`) y su publicador de prueba, que es
   la señal de las composiciones de WhatsApp: sin él, esas composiciones se omiten y el inventario de WhatsApp deja
   afuera sus siete rutas de formularios. No hace falta tocar otros tests.

3. En `src/ArquitecturaBase.Api/Program.cs`, quitá los tres `using` de `Modules.BusinessForms` y el bloque del módulo,
   con su comentario:

   ```csharp
   // Optional business forms module: draft authoring and recovery.
   builder.Services.AddBusinessFormsApplication().AddBusinessFormsInfrastructure().AddBusinessFormsApi();
   ```

4. Quitá lo que nombra al módulo fuera de sus carpetas. El módulo no tiene configuración en `appsettings`.
   - En `src/ArquitecturaBase.Application/ArquitecturaBase.Application.csproj`, el `ItemGroup` de los estándares de la
     biblioteca (`Modules\BusinessForms\Resources\Standards\*.json`).
   - En `.editorconfig`, las siete secciones que nombran `Modules/BusinessForms`: las tres de Domain (`BusinessFormCatalogValueType.cs`, `BusinessFormPersonAttribute.cs` y `BusinessFormCatalog.Fields.cs`), la de Application (`CA1502`), las dos de Infrastructure (`FormPdfSecurity.cs` y la lista de `CA1502`) y la de `FormHostilePdfFixture.cs` (TestFeatures de la integración).
   - Todas las claves `Forms.*` de `Errors.resx` y `Errors.en.resx`, también las que están sin sangría
     (`Forms.Record.Export*`). Si queda una,
     `ErrorCodeTests.Every_error_key_belongs_to_a_code_declared_in_domain` falla y la nombra.
   - `FormCatalogStateInvalid` de `ValidationMessages` y de `Validation.resx`/`.en.resx`.
   - `harnesses/assistant-qualification`, el arnés manual de calificación del asistente. Está fuera de la solución y el
     build no lo ve, pero usa el módulo y deja de compilar. Borralo, o dejale sólo `home-existing`, el único set que no usa
     formularios, y sacale el código que nombra el módulo: los casos de Inicio con autoría y con planillas también lo usan.
     Actualizá sus menciones en el mapa de instrucciones y en `configurar-ia.md`.
5. Los paquetes de `Infrastructure.csproj` se quedan casi todos: `ClosedXML`, `DocumentFormat.OpenXml`, `SkiaSharp` y
   HarfBuzz los usan los motores de Excel y de PDF del núcleo (`Infrastructure/Documents`), y `OpenMcdf`, la inspección
   de archivos. Sólo `PdfPig` queda sin uso, con su `PackageVersion` de `Directory.Packages.props`.
6. **Conservá todas las migraciones anteriores**: nombran las entidades con cadenas y compilan sin el módulo. Generá
   `RemoveBusinessForms` sobre el código ya borrado, antes de levantar la app:

   ```bash
   dotnet restore ArquitecturaBase.slnx
   dotnet ef migrations add RemoveBusinessForms --project src/ArquitecturaBase.Infrastructure --startup-project src/ArquitecturaBase.Api --output-dir Persistence/Migrations -- --environment Development --ConnectionStrings:appdb "Host=build;Database=build;Username=build;Password=build" --ConnectionStrings:cache "localhost:6379"
   ```

   `dotnet ef` lee el proyecto antes de compilarlo: en un clon sin `obj`, sin el `restore` no lo encuentra.

   <!-- tablas -->
   BusinessFormActionRuns, BusinessFormCaptureReceipts, BusinessFormCatalogItems, BusinessFormCatalogReferences, BusinessFormCatalogs, BusinessFormDocuments, BusinessFormFields, BusinessFormMissingRequests, BusinessFormMissingTopics, BusinessFormPdfDesigns, BusinessFormPersonAttributes, BusinessFormPersonData, BusinessFormPublicationOperations, BusinessFormRecordCatalogFields, BusinessFormRecordFiles, BusinessFormRecordReferences, BusinessFormRecordResults, BusinessFormRecords, BusinessFormRecordValues, BusinessFormRetiredIdentities, BusinessFormRuleSets, BusinessFormsSettings, BusinessFormSuggestions, BusinessFormTasks, BusinessFormVersions, FormDefinitions, FormDocumentProposals, FormDraftChanges, FormFolderMemberships, FormFolders, FormReceivedDocumentEvents, FormReceivedDocuments
   <!-- /tablas -->

   `Up` suelta primero las claves foráneas que cierran ciclos entre tablas del módulo (EF genera tres:
   `FK_FormDefinitions_BusinessFormPdfDesigns_Id_ActivePdfDesignId`, `FK_BusinessFormSuggestions_FormDefinitions_DefinitionId` y
   `FK_BusinessFormVersions_FormDefinitions_DefinitionId`) y después borra sólo sus 32 tablas mapeadas, que son las
   de la lista de arriba (`FormReceivedDocuments` y `FormReceivedDocumentEvents` son la bandeja, `FormDocumentProposals` las
   de DOC6 y `BusinessFormRecordCatalogFields` las columnas de catálogo de las respuestas). Si aparece otra tabla, algo se
   borró de más. El test `FormRemovalGuideTests` compara esta lista con las tablas del modelo del módulo: si el módulo suma una,
   falla hasta que la guía la nombre y su cuenta. Antes de borrar esas tablas, ejecutá en el `Up`
   `migrationBuilder.Sql(FormCatalogResponseCountSql.Down.ReplaceLineEndings("\n"))` y después
   `migrationBuilder.Sql(FormCatalogReferenceSql.Down.ReplaceLineEndings("\n"))`: retiran las cuentas de respuestas por
   catálogo (A5), los triggers, las funciones y la marca de backfill, que EF no modela. Al final del `Down` ejecutá
   `FormCatalogReferenceSql.Up` y después `FormCatalogResponseCountSql.Up`, con la misma normalización de líneas, después de
   recrear las tablas.

   `Down` las recrea desde el modelo, que no tiene las dos claves diferibles de `BusinessFormCatalogItems`: EF no modela
   la diferibilidad, y las crearon a mano `AddUniqueManualCatalogItemPositions` y `DeferCatalogItemCodeUniqueness`. Sus
   `Down` las borran, así que bajar la base más allá de ellas falla, y los tests de migraciones de IA lo hacen.
   Agregalas al final del `Down`. **Hay una tercera clave que EF tampoco modela y que el `Up` generado no suelta:**
   `FK_FormDefinitions_BusinessFormRuleSets_Id_ActiveRuleSetId`, la de la regla activa, que `DeferActiveRuleSetKey` creó en
   SQL como diferible. Sin soltarla, el `Up` falla (`cannot drop table "BusinessFormRuleSets" because other objects depend on it`).
   Agregá al **comienzo** del `Up`:

   ```csharp
   // EF no modela esta clave (la creó DeferActiveRuleSetKey en SQL): hay que soltarla antes de borrar las tablas.
   migrationBuilder.Sql("""
       ALTER TABLE "FormDefinitions"
       DROP CONSTRAINT "FK_FormDefinitions_BusinessFormRuleSets_Id_ActiveRuleSetId";
       """.ReplaceLineEndings("\n"));
   ```

   y al final del `Down`, junto a las otras dos, que se recree diferida como en `DeferActiveRuleSetKey` (si no, bajar la base más
   allá de esa migración falla):

   ```csharp
   migrationBuilder.Sql("""
       ALTER TABLE "FormDefinitions"
       ADD CONSTRAINT "FK_FormDefinitions_BusinessFormRuleSets_Id_ActiveRuleSetId"
       FOREIGN KEY ("Id", "ActiveRuleSetId") REFERENCES "BusinessFormRuleSets" ("DefinitionId", "Id")
       DEFERRABLE INITIALLY DEFERRED;
       """.ReplaceLineEndings("\n"));
   ```

   Las dos claves de las opciones:

   ```csharp
   // EF no modela la diferibilidad: las dos claves de las opciones se recrean como en
   // AddUniqueManualCatalogItemPositions y DeferCatalogItemCodeUniqueness, cuyos Down las borran.
   migrationBuilder.Sql("""
       ALTER TABLE "BusinessFormCatalogItems"
       ADD CONSTRAINT "AK_BusinessFormCatalogItems_CatalogId_Position"
       UNIQUE ("CatalogId", "Position") DEFERRABLE INITIALLY DEFERRED;
       ALTER TABLE "BusinessFormCatalogItems"
       ADD CONSTRAINT "AK_BusinessFormCatalogItems_CatalogId_Code"
       UNIQUE ("CatalogId", "Code") DEFERRABLE INITIALLY DEFERRED;
       """.ReplaceLineEndings("\n"));
   ```

   Tests que dan por instalado el módulo y fallan sin él (borralos en el derivado, o cambialos por un código del núcleo):
   en Application.UnitTests, `WhatsAppFlowDocumentCompilerTests.Marks_fill_the_help_the_errors_the_notice_and_the_twin_of_the_send`,
   `WhatsAppFlowRejectionPolicyTests.A_fixed_validation_sends_the_form_again_in_a_new_send_with_what_was_sent_its_mark_and_the_reason`
   y `WhatsAppFlowReplyServiceTests.A_capture_rejected_by_a_fixed_validation_queues_the_form_again_with_the_rejection`
   (esperan el texto de `Forms.Record.BankAccountInvalid`); en Api.IntegrationTests,
   `AiAssistantSealedVersionTests.A_forms_extraction_sealed_with_the_earlier_version_of_its_capability_is_recovered_after_raising_it`
   (capacidades `forms.documents.*`) y
   `WhatsAppAssistantAgentEndpointsTests.The_chat_carries_the_handoff_the_why_of_a_reply_its_lines_and_the_operators_text_suggestion`
   (`forms.assistant-candidates`). Son acoplamientos de tests de WhatsApp e IA con Formularios, anotados sin tocar el núcleo.
   `WhatsAppAssistantAuthoringPolicy` también nombra por cadena códigos `Forms.*`: sin el módulo no se dispara.

   Después compilá, revisá que el modelo no tenga cambios pendientes y corré todos los tests:

   ```bash
   dotnet build ArquitecturaBase.slnx
   dotnet ef migrations has-pending-model-changes --project src/ArquitecturaBase.Infrastructure --startup-project src/ArquitecturaBase.Api -- --environment Development --ConnectionStrings:appdb "Host=build;Database=build;Username=build;Password=build" --ConnectionStrings:cache "localhost:6379"
   dotnet test
   ```

   Aplicala con el bundle antes de la imagen nueva ([despliegue](despliegue.md#el-orden-bundle-después-imagen)), con
   las rutas de formularios de la versión vieja detenidas. Los permisos `form*` quedan sin efecto, porque el catálogo ya
   no los tiene. Siguen guardados aunque edites el rol. Si volvés a agregar el módulo, revisá los roles porque esos
   permisos vuelven a valer. Los archivos de las respuestas quedan en el almacenamiento privado con su metadata del núcleo
   (`StoredFiles`): la migración no los borra.

## Front

Quitá `src/features/business-forms` y lo que la compone afuera:

- En `src/app/routes.tsx`, las rutas de `/formularios…`, `/catalogos…` y `/datos-de-personas`; el `authenticatedShell`
  queda en `<AppLayout />`. Borrá `src/app/FormOverviewShell.tsx`, `FormOverviewCount.tsx`, `UserDataSectionShell.tsx`,
  `FormMenuShell.tsx`, `FormMenuReader.tsx` y `FormMenuDialogs.tsx` (las carpetas del menú, CM1 a CM6) con sus tests, y
  `src/layouts/formsOverviewNavigation.ts`, el contexto del contador. `FormMenuReader.tsx` y `FormMenuDialogs.tsx`
  importan la feature: si quedan, el build se rompe.
- En `src/layouts/navigation.ts`, el panel `forms`, `isFormsPath` y el ítem `navigation.personData`. En `Sidebar.tsx`,
  el panel, `FormsOverviewLink` y el resaltado de `/formularios…` en `NavItem`; en `Breadcrumbs.tsx`, las migas del PDF,
  de las respuestas y de la carga. Las carpetas del menú (CM1 a CM6) llegan por un contrato neutral, que sin
  `FormMenuShell` queda vacío: compila igual, pero borralas también. Son `src/layouts/folderMenuNavigation.ts`; en
  `Sidebar.tsx`, `folderMenuModel`, la sección de carpetas después de WhatsApp (`FolderContents`, `FolderActions` y
  `MenuActionRow`) y el aviso «No pudimos cargar tu menú.»; en `Breadcrumbs.tsx`, las migas de un formulario abierto desde
  el menú; y `src/shared/ui/menuIcons.ts`, con `Sidebar.folders.test.tsx`. En `common.json`, sus ocho textos: `navigation.forms`, `designForms`, `catalogs`,
  `missingForms`, `formOverview`, `responses`, `personData` y `layout.sidebar.closeForms`. En los tests,
  `Sidebar.permissions.test.tsx` entero y los casos de formularios de `Sidebar.test.tsx`, `Breadcrumbs.test.tsx` y
  `navigation.test.ts`.
- Los namespaces `forms`, `formEntries` y `formFolders`, en español y en inglés, y de `common.json` los textos de las
  carpetas en `layout.sidebar`: `closeMenu`, `newFolder`, `addForms`, `folderActions`, `emptyFolder`, `folderCatalogs_*` y
  `folder`.
- En `src/test` y `src/test/visual`, los archivos que importan la feature, y `src/test/responseAssistanceFixture.ts`.
- En `src/test/httpCohort.ts`, las 17 familias de formularios: todas menos `formFiles`, que usa WhatsApp, las
  `whatsapp*` y `aiAssistant`. Con ellas se van sus capturas de `src/test/fixtures` (`catalogs-http` y las 16 que
  empiezan con `forms-`), sus líneas de `.gitattributes` y sus filas de `httpCohort.test.ts`, cuyo caso sintético pasa
  de `workflow` a `whatsappForms`.
- Las escenas `catalog*.spec.ts`, `form*.spec.ts`, `personData.spec.ts` y `responses*.spec.ts`, con las cuatro
  capturas `catalog-field-in-use-*`. Algunas no son de formularios: `formActionMessages`, `formReplies` y
  `formSharedControls` prueban WhatsApp y el catálogo de componentes, y se quedan; de `formFiles` sale sólo el caso F1,
  y de `catalogMultipleChoice` queda sólo el del chat (CA5). De `comparisons.spec.ts` sale la revisión del borrador.
- En `src/test/visual/fixtures.ts`, los fixtures, escenarios, permisos y manejadores de formularios, y `forms` de
  `installedFeatures`. Los escenarios `forms-chat-*` y `file-cards` son de WhatsApp y se quedan. En `preview.tsx`, la
  ruta `/formularios/catalogos-preview`.

WhatsApp no importa la feature: su envío de formularios consulta la API del canal, que sin fuente no ofrece ninguno.
`installedFeatures` deja de traer `forms` y `form-files`. `src/shared/hooks/userDataSectionContext.ts` es el punto de
extensión neutral de Editar usuario: se queda y, sin proveedor, no agrega nada. Las piezas de `src/shared` que sólo
usaba la feature, como `FilterPanel`, `PasteGrid`, `StepList`, `PhonePreview` o `useCurrentBreadcrumbParent`, son de
la biblioteca común y se conservan. Los tests del núcleo que usan rutas o permisos de formularios sólo como datos, como
`ProtectedRoute`, `httpClient` o `useFilters`, pasan sin cambios.

```powershell
npm run build
npm run lint
npm run test
npm run test:visual
```

## Documentación

Borrá `docs/features/formularios.md`, `docs/plans/formularios/` y los planes de formularios que queden en `docs/plans`.
Después arreglá lo que los enlaza: `grep -rlE "formularios\.md|plans/formularios" --include=*.md .`, sin
`docs/history` ni `docs/reviews`. Actualizá `AGENTS.md`, el [índice de premisas](../architecture/premisas-de-la-plantilla.md)
y el [mapa de instrucciones](../architecture/mapa-de-instrucciones.md), sin las filas de las carpetas borradas. En el
front, quitá las filas de `src/features/business-forms` de su
[mapa de instrucciones](../../../ArquitecturaBaseFront/docs/mapa-de-instrucciones.md), su párrafo de
`src/features/AGENTS.md`, la entrada Formularios de `docs/architecture.md`, las capturas borradas de
`src/test/AGENTS.md` y los diseños de `docs/design` que enlazan escenas borradas. Seguí la
[auditoría documental](auditar-documentacion.md).

## Comprobaciones registradas

**2026-11-16, sobre `72510c01`** (copia descartable de `git archive`; sin tocar el checkout). Se siguió esta guía entera y, para
llegar, hubo que corregirla: la clave de la regla activa que el `Up` no soltaba, las claves `Forms.Record.Export*` sin sangría y los
seis tests de arriba. En el backend:

- Build con `-warnaserror`: 0 advertencias, 0 errores.
- `RemoveBusinessForms`: 30 tablas y tres claves foráneas generadas por EF (más la de la regla activa, a mano), y las tres claves
  diferibles del `Down`. Contra PostgreSQL 18.3 con la base migrada hasta `AddIdentityRetentionIndexes` (79 tablas): el `Up` deja 49
  (se van las 30 del módulo y ninguna otra; ninguna clave de otra tabla apuntaba al módulo, y las del módulo hacia afuera son dos);
  el `Down` vuelve a las 79, con las mismas restricciones e índices que antes, las tres diferidas.
- `has-pending-model-changes`: sin cambios.
- Domain 914/914, arquitectura 220/220 y Application 3328/3331 (las tres de arriba).
- Integración con Docker: 2713 casos, 2523 correctos, 185 omitidos (composiciones de WhatsApp que necesitan el módulo) y 5 fallas.
  Tres eran de carga o de fecha y pasan solas (`RedisFailureTests`, `ArcaVoucherQueueTests`, `AiAssistantUploadConcurrencyTests`);
  las otras dos son las de arriba.

El 2026-11-03 y el 2026-11-04 se había seguido la guía de la misma forma, sobre `d558c421`, cuando el módulo tenía 23 tablas y
cuatro claves foráneas (Domain 384/384, Application 1535/1535, arquitectura 177/177 e integración 1745 correctos, 81 omitidos, sin
fallas). Después el módulo sumó `BusinessFormRecordResults`, `FormFolders` y `FormFolderMemberships`, la bandeja, las propuestas
de DOC6 y las columnas de catálogo de las respuestas. La lista de tablas de la guía la controla `FormRemovalGuideTests`.

`dotnet ef` arma la Api en Development, donde el contenedor se valida al construirse, y no faltó ningún servicio.

Con el módulo, la suite completa sigue en verde. En el front, la última prueba fue sobre `94b11e5f` y **no se repitió**:

- `npm run build` sin advertencias.
- `npm run lint`: oxlint sin diagnósticos en 511 archivos y arquitectura 53/53.
- `npm run test`: 161 archivos y 1842 tests.
- `npm run test:visual`: 314/314 en las 24 escenas que quedan.
