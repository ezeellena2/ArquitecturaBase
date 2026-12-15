# Código propio por empresa, fuera de la base: relevamiento y opciones (AB-283 / AB-290)

**Fecha:** 2026-12-07  
**Estado:** verificado por Claude contra el código y elegido por el titular el 2026-12-07 ([sección 5](#5-verificación-de-claude-y-lo-que-eligió-el-titular-2026-12-07)). En CE1 el titular eligió una opción que el documento no traía: una sola app con una carpeta por empresa, cuyo código vive en un repositorio privado y que se prende sólo en su instalación. Sigue AB-291.

**Commits leídos:**
- `ArquitecturaBase`: `f376f630`
- `ArquitecturaBaseFront`: `4c096445`
- `ArquitecturaBaseMutitenant`: `b2334284`

**Punto de partida (decisiones vigentes):**
- **Repositorios públicos y producto genérico:** `ArquitecturaBase` y `ArquitecturaBaseFront` no nombran empresas, sistemas de clientes, datos reales ni rubros ([validar un cambio](../guides/validar-un-cambio.md#antes-de-programar)). El código exclusivo de cada empresa vive en un repositorio privado de esa empresa y no se mezcla con la base ni con el de otra empresa.
- **PR3 y «Marca por empresa» (2026-11-27):** cada instalación recibe exactamente la imagen y el bundle de migraciones que pasaron en verde por `dev`, sin volver a compilar ([plan de producción por cliente](../plans/2026-11-27-produccion-por-cliente.md#decisiones)). Lo que sirve a una sola empresa se convierte primero en una capacidad genérica; si no se puede, va en un repositorio aparte que usa la API de su instalación, nunca en una copia de la base.
- **Reglas rehechas con los patrones de la base (2026-12-07):** al migrar un sistema previo de una empresa, su código no se copia; se rehacen sus reglas de negocio y pantallas con las capas, contratos, permisos, piezas visuales y pruebas de la base.
- **Multitenant y costo:** cada empresa tiene hoy su instalación aislada en Azure (unos USD 35 a 60/mes) hasta pasar a `ArquitecturaBaseMutitenant`. Ninguna opción debe sumar costo fijo relevante por instalación sin una razón fuerte ni introducir mecanismos frágiles. Cuando una opción cambia PR3 o lo decidido el 27/11, lo indica de forma explícita.

---

## 1. Cómo es hoy

### 1.1. Composición de un módulo opcional en la base

Hoy los cinco módulos opcionales (`WhatsApp`, `BusinessForms`, `ArtificialIntelligence`, `Arca` y `Helpdesk`) viven dentro de los dos repositorios públicos y están pensados para **quitarse** en un derivado ([ADR 0007](../decisions/0007-whatsapp-como-modulo-opcional.md), [ADR 0023](../decisions/0023-arca-como-modulo-opcional.md), [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md), [quitar Soporte](../guides/quitar-soporte.md)), no para cargarse desde un repositorio externo:

- **Backend (capas y frontera):**
  - El código de un módulo vive bajo `src/ArquitecturaBase.<Capa>/Modules/<M>/` en `Domain`, `Application`, `Infrastructure` y `Api`, con namespace `ArquitecturaBase.<Capa>.Modules.<M>.*` ([backend.md](../architecture/backend.md#módulos-opcionales)).
  - Cada capa con tipos registrables expone una clase `public static` `<M><Capa>Registration` con `Add<M><Capa>(this IServiceCollection)`, encadenada en un bloque explícito de `src/ArquitecturaBase.Api/Program.cs` (`Program.cs:43-71`). `AddApplication()` excluye `Application.Modules.*` para no registrar validadores de módulos por accidente.
  - `tests/ArquitecturaBase.ArchitectureTests/ModuleBoundaryTests.cs` escanea el texto fuente (`.cs` y `.csproj`, no sólo el IL) para exigir que el núcleo no nombre ningún módulo, que ningún módulo nombre a otro y que todo módulo presente en `src/*/Modules/<M>` esté registrado y llamado desde `Program.cs` (`ModuleBoundaryTests.cs:39-53, 141-159`).
  - La comunicación entre el núcleo y los módulos (o entre dos módulos, como Soporte con IA y WhatsApp) pasa únicamente por puertos neutrales en `src/ArquitecturaBase.Application/Interfaces/Channels/` con versiones apagadas en `Application/Channels/` (por ejemplo `ISupportRequestChannel`, `IAssistantCapabilitySource`, `IAssistantOperations`, `IClientCapabilitySource`).
  - Cuando un módulo se apaga por configuración (por ejemplo sin `Helpdesk:Jira:BaseUrl`), una convención MVC (`ConditionalHelpdeskRouteConvention` en `src/ArquitecturaBase.Api/Modules/Helpdesk/`) saca sus controllers de la tabla de rutas para responder `404` y su `IClientCapabilitySource` omite la clave en `installedFeatures`.
- **Migraciones y persistencia:**
  - Hay un único `ApplicationDbContext` (`src/ArquitecturaBase.Infrastructure/Persistence/ApplicationDbContext.cs:17-45`). No declara propiedades `DbSet<T>` de módulos (`ModuleBoundaryTests.cs:125-132`); los módulos usan `dbContext.Set<T>()` y `ApplyConfigurationsFromAssembly` descubre sus `IEntityTypeConfiguration<T>`.
  - Todas las migraciones comparten una **cadena lineal única** en `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/` y un único `ApplicationDbContextModelSnapshot.cs`. Los `.Designer.cs` nombran entidades con cadenas, por lo que quitar un módulo conserva el historial y exige generar una migración `Remove<M>` (`quitar-soporte.md:67-85`).
  - Los errores del módulo se declaran en `src/ArquitecturaBase.Domain/Modules/<M>/*Errors.cs`, pero sus traducciones viven en los archivos centrales `src/ArquitecturaBase.Application/Resources/Errors.resx` y `Errors.en.resx` (`ErrorCodeTests` verifica paridad 1 a 1 entre códigos de Domain y claves de `Errors.resx`).
- **Permisos:**
  - `IPermissionCatalog` compone `Permissions.All` del núcleo con cada `IPermissionCatalogSource` registrada con `TryAddEnumerable` ([ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md), por ejemplo `HelpdeskPermissionCatalogSource` y sus propios `Resources/Permissions.resx` y `.en.resx`).
  - `RoleSeeder` (`src/ArquitecturaBase.Infrastructure/Persistence/Seed/DatabaseSeeder.cs:47`), el editor de roles (`RoleService`), `PermissionDelegationGuard` (N1) y `PermissionService` (lectura en vivo por pedido sin caché en Redis, [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)) consumen ese mismo catálogo compuesto, incluidas las relaciones `Includes` dentro del mismo prefijo.
- **Tests:**
  - Cada módulo ubica sus pruebas en `tests/ArquitecturaBase.<Proyecto>/Modules/<M>/` y sus dobles en `TestFeatures/Modules/<M>/` ([ADR 0013](../decisions/0013-composicion-de-modulos-en-tests.md)).
  - Sin nombrar módulos desde el núcleo, el arnés descubre por reflexión sólo en tests: `tests/Shared/ModuleApplicationRegistration.cs` (para `Application.UnitTests` y `ArchitectureTests`), `IModuleArchitectureContribution` (prefijos de advisory locks como `helpdesk:`, `StepCoordinators`, `BulkUpdateOwners`, `CapabilityReadPorts`) e `IApiTestModule` en `tests/ArquitecturaBase.Api.IntegrationTests/Support/` (configuración del `ApiFactory`, dobles de proveedores externos e inventario de rutas en `ExplicitRouteInventoryTests.cs`).
- **Front (`ArquitecturaBaseFront`):**
  - El código vive en `src/features/<módulo>/` (por ejemplo `src/features/helpdesk/`). `src/test/architecture/featureDependencies.test.ts` verifica por AST que ninguna feature importe a otra, que `shared` no importe features y que `layouts` no importe `app`.
  - **Tres puntos centrales cablean a mano cada módulo:**
    1. `src/app/routes.tsx` declara las rutas `lazy()` bajo `<ProtectedRoute permission="..." />` y envuelve `<AppLayout />` en shells específicos (`UserDataSectionShell`, `FormOverviewShell`, `FormMenuShell` y `<HelpdeskProblemReporter />`, `routes.tsx:39`).
    2. `src/layouts/navigation.ts` declara a mano los paneles, enlaces, íconos, `permission` y `feature` (contrastado contra `installedFeatures` de `GET /api/settings/presentation`, `navigation.ts:17-20, 89, 131`), y sus rótulos viven en `src/locales/{es,en}/common.json`.
    3. `src/locales/{es,en}/<módulo>.json` aporta las traducciones del módulo, cargadas bajo demanda con `import("../../locales/${language}/${namespace}.json")` en `src/shared/i18n/index.ts:47` y verificadas por `src/locales/parity.test.ts`.

### 1.2. Cómo se arma la imagen y se publica cada instalación

- **Infraestructura por instalación (`docs/deploy/provision-azure.sh`):**
  - Crea un grupo `rg-arquitecturabase-<cliente>` con entorno Consumption de Container Apps (`cae-arquitecturabase-<cliente>` + Log Analytics), Redis interno sin puerto público (`ca-redis-<cliente>`, `0,25 vCPU / 0,5 GiB`, `provision-azure.sh:184-224`), la Api con el SPA embebido (`ca-arquitecturabase-<cliente>`, `0,5 vCPU / 1 GiB`, `minReplicas: 1, maxReplicas: 1`, probes `/alive` y `/health`, `provision-azure.sh:227-253`), Storage privado sin claves compartidas (`Standard_LRS`, contenedor `files-content` + SAS de delegación, `provision-azure.sh:280-304`), PostgreSQL 18 Flexible Server `Standard_B1ms` con base `appdb` (`Maximum Pool Size=15` sobre el tope de ~50 conexiones del B1ms, `provision-azure.sh:311-327`), tres certificados PFX (firma/cifrado OpenIddict y Data Protection), anillos de IA y ARCA con `InstallationId` propio, identidad administrada OIDC para GitHub y environment `prod-<cliente>` con aprobación obligatoria del titular (`provision-azure.sh:478-523`).
  - Todas las instalaciones leen del **mismo Azure Container Registry Basic** (`acrarqbasedev<sufijo>` en `rg-arquitecturabase-dev`, `provision-azure.sh:83-84, 257-259`).
- **Armado único en `dev` (`.github/workflows/deploy.yml`):**
  - Corre en paralelo 4 shards Windows de Playwright (`browser`), 6 shards Ubuntu de Vitest (`front`) y 3 partes Ubuntu de .NET con Testcontainers (`backend`: `WhatsApp`, `Formularios` y `resto`).
  - El job `build` (`deploy.yml:196-336`, sin caché de paquetes por seguridad, `AB-128`) exige el mismo SHA del front en los 10 shards, ejecuta `npm run lint` y `npm run build`, copia `frontend/dist/.` a `backend/src/ArquitecturaBase.Api/wwwroot/`, verifica el SHA-256 de cada asset publicado, empaqueta la imagen OCI en `image.tar.gz` con `dotnet publish /t:PublishContainer` (`deploy.yml:271-276`), compila el ejecutable `efbundle` (`deploy.yml:303-308`), escribe `manifest.json` y sube el artefacto `azure-dev-package` por **30 días**, tras lo cual llama a `publish-azure.yml` sobre `dev`.
- **Promoción sin recompilar (`.github/workflows/deploy-production.yml` y `publish-azure.yml`):**
  - `deploy-production.yml` valida que el destino sea `prod-<cliente>` y que la corrida elegida sea de `deploy.yml` en `main` con conclusión `success` y artefacto vigente (`deploy-production.yml:43-58`).
  - Tras la aprobación del titular, `publish-azure.yml` descarga `azure-dev-package`, verifica probes, hace `docker load` + `docker push` al registry compartido, abre una regla de firewall temporal para la IP del runner en PostgreSQL, lee el secreto `db-connection` de la Container App y ejecuta `package/efbundle` **antes** de actualizar la revisión (`publish-azure.yml:136-195`), espera que la revisión quede `Healthy`, comprueba `/health`, `/`, `/silent-renew.html` y `/.well-known/openid-configuration` desde Internet y apunta el `override_callback_uri` del número de WhatsApp del cliente (`publish-azure.yml:215-277`).

### 1.3. Cómo cambia al llegar a `ArquitecturaBaseMutitenant`

- Un único despliegue compartido (2 o más réplicas de la Api y un único bundle SPA servido en el dominio principal y en `<slug>.plataforma.com`) atiende a **todas las organizaciones** sobre una sola base PostgreSQL con esquemas `platform`, `identity`, `tenant`, `public_site` y `engagement`, filtros EF y **RLS forzado** con rol sin privilegios `mt_app`.
- Los módulos opcionales del producto viven en `Modules/<M>` con `IPersistenceModelContributor` (sin `DbSet` en el núcleo) y se habilitan **por organización** con `[FeatureGate("<clave>")]` + `platform.TenantFeatures` (`Plan`, `Manual` o `Trial`, evaluado por `TenantFeatureFilter` antes de permisos, respondiendo `404` cuando la organización no lo tiene, `docs/rules/modulos-habilitados.md` y `docs/rules/modulos.md`).

---

## 2. Qué tiene que poder enganchar una empresa

Relevado un sistema empresarial real en producción (back .NET 10 y front React) y contrastado con los patrones de `ArquitecturaBase`, una empresa que necesita lógica exclusiva requiere enganchar seis clases de piezas:

1. **Pantallas, rutas y menú propios:**
   - Entre una y dos decenas de pantallas operativas y analíticas agrupadas en **varias secciones temáticas y subgrupos del menú lateral**, con vistas tabulares densas, pestañas internas, tarjetas de indicadores (KPIs), asistentes guiados de varios pasos, ajustes manuales con motivo e historial, generación de documentos PDF con diseño oficial propio y múltiples exportaciones e importaciones `.xlsx` de varias hojas con formato específico.
   - Rutas públicas acotadas por token opaco sin sesión (por ejemplo, un enlace temporal enviado por correo o mensajería a un colaborador o representante externo sin cuenta para completar una devolución puntual, con su propia política de rate limit por IP).
   - Todas esas pantallas deben compartir **identidad visual, marca (`ME10`), tipografía, idioma (`es`/`en`), sesión, manejo de errores (`Toaster`, `409` con revisión, `429` con espera) y piezas de `shared/ui`** (`Page`, `Surface`, `FilterBar`, `Picker`, `DataTable`, `Dialog`, `ConfirmDialog`) con el resto de su instalación, de modo que la gente de la empresa opere en un único entorno coherente.
2. **Tablas, migraciones y reglas de dominio propias:**
   - Decenas de tablas relacionales propias en PostgreSQL: operaciones vinculadas por claves compuestas a registros de sistemas externos de la empresa, cierres mensuales, instantáneas congeladas (*snapshots*) para comparar foto histórica contra cálculo vivo, liquidaciones por período con tasas o costos congelados, catálogos internos con versionado de fichas, objetivos comerciales por unidad/vendedor y parámetros propios editables por el administrador con revisión y `409` ([reglas en Configuración](../architecture/backend.md#reglas-de-negocio-en-configuración-2026-11-22)).
   - Reglas de dominio puras (`Result` y `<Entidad>Errors`), coordinación transaccional (`ExecuteInTransactionAsync` con advisory locks o locks de fila) y composición entre servicios propios (por ejemplo, un tablero gerencial que reutiliza el cálculo de posición con arrastre entre períodos de otro servicio propio en lugar de duplicar la fórmula).
3. **Integraciones con sistemas internos de la empresa:**
   - **Lectura de bases de datos heredadas en la red local de la empresa** (como un ERP de escritorio sobre SQL Server en su LAN interna, sin API HTTP y con más de mil tablas), mediante consultas SQL de sólo lectura validadas contra los reportes oficiales del ERP.
   - **Lectura de archivos operativos en carpetas compartidas de su red** (planillas que otros sectores o balanzas/equipos depositan en un recurso local), más chequeos de salud específicos (degradados, sin voltear la readiness general de la app cuando la red de la oficina de la empresa se corta).
   - **Tablas espejo locales (*Read Model Mirrors*)** en PostgreSQL con metadatos de última sincronización exitosa, duración, cantidad de filas y aviso visible cuando la copia supera un umbral de horas sin refrescarse.
   - *Nota de arquitectura sobre conectividad nube ↔ red local:* desde Azure Container Apps, abrir una VPN sitio a sitio administrada de Azure (`VPN Gateway`) cuesta unos **USD 140/mes fijos** por red virtual (más del doble que toda la instalación) y agrega ~130–160 ms de ida y vuelta por cada consulta SQL en vivo. Por eso el mecanismo debe admitir tanto **un agente/conector saliente liviano en la red de la empresa** que sincronice espejos hacia la API de extensión por HTTPS (sin abrir puertos entrantes ni pagar VPN), como un túnel liviano sólo cuando una lectura puntual en vivo sea imprescindible.
4. **Trabajos programados y en segundo plano:**
   - Refresco periódico o a pedido de espejos del sistema externo (coordinado con locks para que una corrida automática y una manual no pisen la misma copia), limpieza/vencimiento de enlaces externos temporales y cierres o avisos programados, respetando la regla de **cero bucles de sondeo vacío** ([ADR 0038](../decisions/0038-los-workers-esperan-un-aviso.md)) para no sacar al contenedor de la tarifa quieta ni llenar Log Analytics.
5. **Permisos propios e integración con `Roles`:**
   - Entre 15 y 25 permisos propios por área y operación (separando lectura general de operaciones concretas, con relaciones `Includes` donde gestionar incluye ver), nunca roles fijos en el código.
   - El administrador de la empresa tiene que poder verlos y asignarlos en la pantalla **Roles** (`RO3-D`) de siempre, protegidos por `PermissionDelegationGuard` (N1) y sembrados automáticamente en `Admin`.
6. **Uso opcional de capacidades transversales de la base:**
   - Encolar un correo transaccional (por ejemplo, el enlace externo de devolución), guardar o servir un archivo privado en el Storage de la instalación, y —cuando aporte valor— exponer consultas o acciones tipadas al asistente de IA de la instalación.

### Qué parte ya cubre (o cubriría) la base genérica y dónde está su techo

Contrastado contra lo implementado hoy en `ArquitecturaBase` y la hoja de ruta genérica ([ADR 0033](../decisions/0033-motores-configurables-para-procesos.md), [procesos cargados a mano](../plans/2026-11-19-procesos-cargados-a-mano.md) y `AB-40`):

- **Ya resuelto hoy por la base (no se rehace en la empresa):** ingreso OIDC (código por correo/WhatsApp y Google), administración de usuarios, roles y permisos delegados (`RO3-D`), perfil, apariencia y marca (`ME10`), auditoría administrativa, cola cifrada de correos, almacenamiento privado de archivos, Soporte en Jira (`Helpdesk`), chat y asistente de WhatsApp, emisión en ARCA y formularios/catálogos manuales o importados de hasta 10.000 opciones con reglas, aprobación de un nivel, PDF y tablero por formulario.
- **Cubierto cuando estén los motores genéricos propuestos en `AB-40` / ADR 0033:**
  - *Seguimiento de préstamos bancarios y vencimiento de cuotas:* figura explícitamente en el mapa genérico (`C1` lectura de cuotas + catálogo de préstamos + `C8` avisos de vencimiento, `2026-11-19-procesos-cargados-a-mano.md:135`).
  - *Devoluciones de vendedores sobre cuentas vencidas:* figura explícitamente en el mapa genérico (`C6` tareas asignadas por cuenta desde una lista + `C15` saldos importados/espejados del ERP, `línea 133`), lo que incluso evita mantener un portal anónimo aparte cuando los representantes entran por web o WhatsApp.
  - *Padrón de flota/choferes, catálogos internos y órdenes de carga con estados simples:* cubiertos por catálogos con campos extra (`E2`), saldos por lote/ubicación (`C10`), flujos con estados (`C6`) y relaciones entre registros (`C7`).
  - *Catálogos espejados desde tablas/vistas simples de una base externa:* cubiertos por la hoja de ruta de catálogos externos (`C15`).
- **Lo que queda fuera del techo deliberado del ADR 0033 y justifica código propio de la empresa:**
  - El ADR 0033 fija que *«un motor no se vuelve un lenguaje de programación: los conceptos son cerrados y tipados, sin fórmulas libres ni scripts»* (`0033:72`). No entran en un motor configurable sin desnaturalizarlo:
    1. **Consultas y cruces ad-hoc sobre el esquema interno de un ERP heredado** (decenas de tablas con códigos numéricos históricos de depósitos/comprobantes/cuentas contables, semántica contable particular, calendarios fiscales cruzados en un mismo reporte y deduplicación contra planillas externas).
    2. **Pantallas operativas híbridas atadas a claves compuestas vivas del ERP**, donde el usuario no carga un formulario independiente sino que vincula, ajusta o anota filas que nacen y cambian de estado dentro del ERP externo (con máquinas de estado derivadas de columnas del ERP que avanzan solas sin pisar excepciones locales, o cálculos de posición con arrastre entre ejercicios, compras/ventas vivas, ajustes propios y snapshots).
    3. **Liquidaciones y entregables multi-hoja con reglas contables o regulatorias particulares** (comisiones con tasas congeladas al liquidar y reemplazo de costos por artículo, o exportaciones `.xlsx`/`.pdf` con el layout exacto exigido por el ERP o una entidad externa).

---

## 3. Las decisiones

### CE1 · La forma general

**Elegida por el titular el 2026-12-07: ninguna de las tres, una cuarta.** «No podemos tener dentro de nuestro codigo solo
carpetas con desarrollos especificos para cada cliente y que por cada cliente se muestren o no esos desarrollos? entonces el
despliegue sigue siendo siempre el mismo pero solo se muestra el codigo al cliente q corresponde. sino seguis agregando
cosas y costos al desarrollo.» Como los repositorios de la base son públicos, eligió además dónde vive ese código: en un
repositorio privado suyo. Al publicar, un pipeline privado suma esas carpetas a la base y arma una sola app para todas las
instalaciones, y cada una prende sólo la suya. Conserva PR3 y no suma costo en Azure; cambia lo del 27/11 en una cosa: lo de
una empresa ya no va en un repositorio que usa la API de su instalación, sino en una carpeta suya que se arma con la base.
Lo que falta resolver está en la [sección 5](#lo-que-ab-291-tiene-que-resolver).

#### Opción 1 (Recomendada): Servicio satélite por empresa en su repositorio privado (*Federated Satellite Service*), que usa el OIDC y la API de su instalación

- **Cómo funciona:** `ArquitecturaBase` y `ArquitecturaBaseFront` siguen teniendo un solo código y publican en todas las instalaciones **exactamente la imagen y el `efbundle` de `dev`** (conserva **PR3** y lo decidido el **27/11**). El repositorio privado de la empresa contiene su propio backend (.NET 10, con las mismas cuatro capas, `Result`, `ExecuteInTransactionAsync` y `ArchitectureTests`) y su propio frontend (React + Vite con el paquete `@arquitecturabase/ui`), desplegados en una segunda Container App (`ca-ext-<cliente>`) dentro del mismo entorno `cae-arquitecturabase-<cliente>` y usando una segunda base (`extdb`) en el **mismo servidor PostgreSQL B1ms** de la instalación.
- **Qué gana:**
  - **PR3 y 27/11 intactos:** promover una mejora de la base a cualquier cliente nunca recompila código de la base ni toca el código privado de la empresa.
  - **Aislamiento total de fallas y dependencias:** paquetes exclusivos (`Microsoft.Data.SqlClient`, `Dapper`, lectores de planillas), picos de memoria al armar un Excel grande o una demora del ERP de la empresa nunca tumban ni frenan la Api base (ingreso, WhatsApp, Formularios, ARCA, Soporte).
  - **Despliegues rápidos e independientes:** publicar un cambio propio de la empresa tarda ~3–5 minutos en su repositorio, sin correr las 13 máquinas del pipeline de la base (~25–30 min).
  - **Camino directo al multitenant (CE9):** el código privado de la empresa ya nace fuera del binario de la base; al pasar al multitenant no hay que reescribirlo ni mezclar el código y las credenciales de ERP de distintos clientes en un único proceso compartido.
- **Qué pierde / cuánto cuesta:**
  - Suma una segunda Container App sólo en las empresas que tienen código propio (`USD 0` extra en PostgreSQL, Redis, Storage y ACR; **~USD 0 a 2/mes** con `minReplicas: 0` y arranque en frío de 2–4 s, o **~USD 4/mes** con `minReplicas: 1` en tarifa quieta sin sondeos vacíos según el ADR 0038).
  - No comparte transacción SQL (`IUnitOfWork`) ni memoria con el núcleo: necesita costuras limpias y genéricas en la base para sesión OIDC, catálogo de permisos y enlaces del menú (detalladas en CE3 y CE4).
- **Qué se agrega cuando llega una empresa nueva con código propio:** su repositorio privado creado desde una plantilla (`dotnet new` / repo template), `COMPANY_EXT_ENABLED=true` al correr `provision-azure.sh` (crea `extdb` y `ca-ext-<cliente>`) y sus permisos/menú en `EXTRA_SETTINGS_FILE`. Para una empresa sin código propio, **nada**.

#### Opción 2: Host compuesto por empresa sobre paquetes inmutables de la base (*Package-Composed Monolith*), en una sola Container App

- **Decisión que cambia:** **enmienda PR3 y «Marca por empresa» del 27/11** para las instalaciones que tengan código propio (las instalaciones estándar conservan PR3).
- **Cómo funciona:** cada corrida verde de `deploy.yml` publica paquetes NuGet (`ArquitecturaBase.*`) y npm (`@arquitecturabase/shell`, `@arquitecturabase/ui`) inmutables. El repositorio privado de la empresa no copia ni recompila el fuente de la base: tiene un proyecto host mínimo que referencia esa versión exacta, registra su módulo (`Add<M>Application/Infrastructure/Api` con un `ExtDbContext` propio para no tocar el snapshot de migraciones de la base, y `createApp({ extraRoutes, extraNavigation, extraLocales })` en React) y construye la imagen que se despliega en `ca-arquitecturabase-<cliente>`.
- **Qué gana:**
  - **Costo extra en Azure = USD 0:** una sola Container App por cliente.
  - **Un solo SPA y un solo proceso en memoria:** navegación React sin cambio de documento, grabación de pantalla de Soporte continua entre pantallas de la base y de la empresa, y consumo directo en memoria de `IPermissionCatalogSource`, `IEmailQueue`, `IPrivateFileStore` e `IAssistantCapabilitySource`.
- **Qué pierde:**
  - Esa instalación ya no corre el `image.tar.gz` de `dev`, y cada mejora de la base requiere actualizar la versión de los paquetes en el repositorio privado de la empresa y republicar su imagen.
  - Comparte memoria, CPU y pool de hilos con WhatsApp y el núcleo.
  - **Fricción fuerte en el multitenant (CE9):** como el multitenant tiene un único binario para todas las organizaciones, al migrar hay que extraer el módulo a un servicio satélite de todos modos, o armar un build privado del multitenant que mezcle los módulos de todas las empresas.

#### Opción 3: Módulo `Modules/<Empresa>` compilado desde código fuente junto con la base

- **Decisión que cambia:** **rompe PR3 y lo decidido el 27/11.**
- **Cómo funciona:** el repositorio privado trae el código fuente de `ArquitecturaBase` y `ArquitecturaBaseFront` (por submódulo o checkout en Actions), inserta su carpeta `Modules/<Empresa>` y `src/features/<empresa>`, y compila toda la solución `.slnx` y todo el SPA desde cero en una imagen propia.
- **Qué gana:** no exige publicar paquetes NuGet ni npm desde `deploy.yml`, ni abrir costuras HTTP nuevas.
- **Qué pierde:** recompila toda la base por empresa (~25–30 min si corre suites completas, o riesgo alto si las saltea), exige parchear `Program.cs`, `routes.tsx`, `navigation.ts` y `Errors.resx` (con conflictos recurrentes al avanzar `main`), rompe `ApplicationDbContextModelSnapshot.cs` si comparte `DbContext`, e impide pasar limpio al multitenant.

---

### CE2 · Cómo usa la base

**Resuelta por lo elegido en CE1 (2026-12-07):** el código de una empresa es un módulo más, con las mismas capas, puertos y
piezas que los módulos opcionales, y se compila con la base. No consume la API de la base ni paquetes NuGet o npm.

#### Opción 1 (Recomendada): API + contratos exportados (OpenAPI y cohortes HTTP) en el back, más paquete npm privado `@arquitecturabase/ui` (y paquete opcional `ArquitecturaBase.Primitives`)

- **Patrón:** *Contract-First API Consumer + Shared Design System Package*.
- **Cómo funciona:**
  - En el **back**, el satélite no referencia `Application`, `Infrastructure` ni `Api` de la base: se integra por HTTP/OIDC y valida sus clientes contra el `openapi.json` y los cuerpos HTTP reales exportados por `Api.IntegrationTests` de la base (igual que hoy hace `ArquitecturaBaseFront` con sus cohortes `src/test/fixtures/*-http`). Para no copiar a mano los ~10 tipos de base sin dependencias (`Entity`, `Result`, `Error`, `ValidationError`, `PagedRequest`, `PagedResult`) ni las reglas de `ArchitectureTests`, se entrega o bien una plantilla de repositorio privado o un micro-paquete `ArquitecturaBase.Primitives` (sólo BCL, estable).
  - En el **front**, `ArquitecturaBaseFront` publica en GitHub Packages `@arquitecturabase/ui` con `index.css` (tokens Campo y `ME10`), `src/shared/ui/*`, `AppLayout`, formateadores (`dateTime`, `numberFormat`, `typedValue`), `appearanceVariables` y `httpClient`.
- **Qué gana:** desacopla por completo la evolución interna del backend de la base (cualquier refactor en `Infrastructure` o `Application` de la base no rompe la compilación de ninguna empresa) y a la vez garantiza que cada tabla, `Picker`, diálogo, fecha, número y aviso del front de la empresa sea idéntico al de la base y reciba mejoras visuales subiendo una versión de paquete con verificación estática de `tsc -b`.
- **Qué pierde:** hay que configurar la publicación de `@arquitecturabase/ui` en GitHub Packages dentro de `deploy.yml` (y un token de lectura de paquetes en el CI de los repos privados).

#### Opción 2: Sólo su API y sus contratos (OpenAPI y ejemplos exportados), sin paquetes compartidos

- **Cómo funciona:** el repositorio privado de la empresa sólo consume HTTP/OIDC y los artefactos JSON de contrato (OpenAPI + ejemplos exportados); en el front tiene su propia copia de los componentes de `shared/ui` y tokens CSS.
- **Qué gana:** cero publicación de paquetes npm o NuGet y cero credenciales de registro de paquetes entre repositorios.
- **Qué pierde:** **deriva visual y mantenimiento duplicado en el front**: cada vez que la base ajusta `Picker`, `DataTable`, `AppLayout`, accesibilidad o `ME10`, las copias en los repositorios de empresas quedan viejas o hay que portarlas a mano empresa por empresa.

#### Opción 3: Paquetes NuGet completos de las capas del back más paquetes npm del front

- **Cómo funciona:** la base empaqueta y publica `ArquitecturaBase.Domain`, `Application`, `Infrastructure` y `Api` en NuGet y el front entero en npm, y la empresa los referencia directo en C# y TypeScript (indispensable si se eligiera la Opción 2 de CE1).
- **Qué gana:** reutilización máxima en código C# (`UnitOfWork`, `ProblemDetailsMapper`, `RequestValidator`, puertos de canales) sin duplicar infraestructura técnica.
- **Qué pierde:** convierte decenas de tipos internos del backend en superficie pública: un cambio interno de firma en `Application` o `Infrastructure` obliga a adaptar el código de la empresa al actualizar versión, y tienta a acoplar el satélite a detalles internos de persistencia del núcleo.

#### Opción 4 (Descartada / no recomendada): Submódulo de git hacia `ArquitecturaBase` y `ArquitecturaBaseFront`

- **Qué gana:** permite referenciar proyectos `.csproj` y carpetas `src/shared` directamente desde el fuente sin publicar paquetes.
- **Qué pierde:** en Windows y con varias sesiones/agentes trabajando directo en `main` es fuente constante de punteros desincronizados, recompila el código fuente de la base en cada build de la empresa y permite importar cualquier archivo interno sin frontera de contrato.

---

### CE3 · El back (datos, migraciones, ingreso, permisos y configuración)

**Resuelta por lo elegido en CE1 (2026-12-07):** sus tablas van en la base de su instalación, con migraciones propias que
no tocan la cadena ni el snapshot públicos. El ingreso es el de la app. Sus permisos entran con un `IPermissionCatalogSource`
del módulo y aparecen en Roles, y el módulo se prende por la configuración de la instalación.

#### Opción 1 (Recomendada): Base `extdb` propia en el mismo PostgreSQL B1ms con su `ExtDbContext` y `efbundle-ext`; ingreso por introspección OIDC (`/connect/introspect`), permisos por fuente configurable (`Extensions:Permissions`) y configuración aislada

- **Patrones:** *Database-per-Service on Shared Instance* + *RFC 7662 OAuth 2.0 Token Introspection* + *Data-Driven Permission Catalog Source*.
- **Dónde viven sus datos y migraciones:**
  - Una segunda base de datos `extdb` en el **mismo servidor PostgreSQL B1ms** (`psql-arqbase-<cliente>`, costo extra **USD 0**), con su propio usuario de PostgreSQL sin permisos sobre `appdb` y `Maximum Pool Size=10` (sumado a los `15` de `appdb`, queda muy por debajo de las ~50 conexiones del B1ms incluso durante despliegues).
  - Su propio `ExtDbContext` (con los mismos interceptores de `IAuditable` e `ISoftDeletable`, `ExecuteInTransactionAsync` y `pg_advisory_xact_lock` con prefijo propio) y su propio ejecutable `efbundle-ext`. Los respaldos automáticos de 14 días de Azure Flexible Server cubren todo el servidor (ambas bases al mismo instante WAL); en una baja manual se corre `pg_dump` de `appdb` y de `extdb`.
  - Toda entidad de negocio de `extdb` nace ya con `TenantId` (`Guid`, fijo por configuración en la instalación individual) para pasar sin migración traumática al multitenant (CE9).
- **Cómo entra al ingreso y a los permisos de la instalación:**
  - *Verificación clave contra el código actual:* en `OpenIddictRegistration.cs:75-83, 100-103`, OpenIddict cifra los access tokens con el certificado `Encryption` y valida revocación inmediata en base con `EnableTokenEntryValidation()`, y **ya expone** `/connect/introspect` (`OpenIddictRegistration.cs:38`). Por eso el satélite NO comparte los PFX privados ni desactiva el cifrado: `OpenIddictSeeder` suma soporte genérico para clientes configurados (`Authentication:ExtensionClients`: un cliente público o redirect URIs adicionales para el front satélite y un cliente confidencial `ext-api` con secreto en la Container App para introspección), y el satélite valida tokens con `OpenIddict.Validation.SystemNetHttp` (`UseIntrospection()`), conservando el cierre de sesión instantáneo.
  - *Permisos:* la base agrega una única pieza genérica, `ConfigurationPermissionCatalogSource` (`IPermissionCatalogSource`), que lee de configuración (`Extensions:Permissions`, cargada con `EXTRA_SETTINGS_FILE`) las áreas y permisos `{ code, nameEs, nameEn, descriptionEs, descriptionEn, includes }` exigiendo el prefijo reservado `ext-<área>.<acción>` (con guión antes del primer punto, porque `RoleService.AreaOf` en `RoleService.cs:266` agrupa las bandas plegables por lo anterior al primer punto, mientras `PermissionCatalog.PrefixOf` en `PermissionCatalog.cs:118-119` valida `Includes` por lo anterior al último punto). Sin cambiar `RoleService`, `PermissionCatalog` ni `PermissionPicker` en el front (`permissionPicker.ts:16-59`, `usePermissions.ts:3`), cada área propia aparece con su banda plegable, su ayuda `(i)` (`Description`) y sus inclusiones en **Roles** (`RO3-D`), `RoleSeeder` se los otorga a `Admin`, `PermissionDelegationGuard` controla N1 y el satélite autoriza sus controllers con `[HasPermission("ext-...")]` consultando los permisos efectivos del usuario autenticado en la API de la base.
- **Su configuración e integraciones propias:**
  - En `ca-arquitecturabase-<cliente>` sólo existen claves genéricas `Extensions__*` y `Authentication__ExtensionClients__*`.
  - Todo secreto o conexión propia de la empresa (`ConnectionStrings__extdb`, credenciales o clave de agente de su ERP externo) vive exclusivamente en los secretos y variables de `ca-ext-<cliente>`. Las reglas de negocio ajustables de la empresa viven en una tabla `ExtSettings` de `extdb` con revisión, lock y `409`.
  - Para sistemas en la red local de la empresa (ERP sin API o planillas compartidas), `ca-ext-<cliente>` expone endpoints autenticados por cliente de servicio (`client_credentials` / HMAC) para que un conector saliente liviano en la red del cliente actualice tablas espejo en `extdb` sin pagar VPN de Azure ni abrir puertos en la oficina del cliente.
- **Qué gana:** aislamiento total de esquema y migraciones, cero costo de base adicional, seguridad OIDC completa con revocación inmediata y administración de permisos 100 % unificada en la pantalla `Roles` que ya existe.
- **Qué pierde:** una llamada interna rápida de introspección/permisos dentro de la red local del entorno de Container Apps (~1–3 ms en la misma `ACA_ENV`), y la imposibilidad de hacer `JOIN` SQL directo entre una tabla de `extdb` y `AspNetUsers` (los nombres/usuarios se hidratan por lote desde la API de la base o un espejo liviano de ids/nombres).

#### Opción 2: Esquema PostgreSQL propio (`ext`) dentro de la misma base `appdb`, con `ExtDbContext` e historial `__EFMigrationsHistory` separado

- **Cómo funciona:** en vez de crear la base `extdb`, `ExtDbContext` apunta a `appdb` fijando `HasDefaultSchema("ext")` y `MigrationsHistoryTable("__EFMigrationsHistory", "ext")`, idealmente con un usuario PostgreSQL `ext_app` que sólo tenga `ALL` en `ext` y ningún permiso sobre `public`.
- **Qué gana:** un solo `pg_dump` de `appdb` respalda todo junto al dar de baja un cliente.
- **Qué pierde:** si usa el mismo usuario `pgadmin` de `db-connection`, un bug o SQL manual en el satélite puede leer o alterar tablas críticas del núcleo (`AspNetUsers`, `OpenIddictTokens`, `QueuedDeliveries`); y si usa un usuario separado `ext_app`, `provision-azure.sh` y el runner de migraciones tienen que administrar usuarios, roles y `GRANT`/`ALTER DEFAULT PRIVILEGES` en PostgreSQL por cada cliente.

#### Opción 3: Compartir `ApplicationDbContext`, cadena de migraciones y certificados PFX de OpenIddict

- **Qué gana:** permite `JOIN` directo con tablas del núcleo y validación local de tokens sin red interna.
- **Qué pierde:** inviable con repositorios separados: el `ApplicationDbContextModelSnapshot.cs` choca en cuanto la base agrega una migración, compartir los PFX amplía la superficie de compromiso criptográfico y anula la revocación instantánea en base salvo que el satélite lea directamente las tablas de OpenIddict.

---

### CE4 · El front (rutas, menú, textos y piezas de `shared/ui`)

**Elegida por el titular el 2026-12-07:** «lo mismo q antes». Las pantallas de una empresa van dentro de la misma app, en
su carpeta de `src/features`, con las piezas de `shared/ui`. Se muestran sólo en la instalación que prende el módulo, como
hoy el menú de Soporte con `installedFeatures`.

#### Opción 1 (Recomendada): SPA propio de la empresa con `@arquitecturabase/ui`, marca viva de la instalación, SSO silencioso OIDC y menú integrado por configuración (*Same-Design Federated SPA*)

- **Cómo funciona:**
  - El repositorio privado del front de la empresa es una aplicación Vite + React + TypeScript estricta que instala `@arquitecturabase/ui` (mismo `AppLayout`, `Sidebar`, `Page`, `Surface`, `FilterBar`, `Picker`, `DataTable`, `Pagination`, `Dialog`, `ConfirmDialog`, `Toaster`, `ForbiddenPage`, `DisabledReason`, formateadores CLDR `es-AR`/`en-US` y fechas numéricas).
  - Se publica en un subdominio hermano de la instalación (por ejemplo `ops.<cliente>.midominio.com`, o el FQDN directo de `ca-ext-<cliente>` mientras no haya dominio propio), registrado en las `RedirectUris` de OpenIddict. Al entrar, recupera la sesión OIDC en silencio (`prompt=none`) contra el issuer de la instalación sin volver a pedir código, y lee `GET /api/settings/presentation` y `GET /api/me` de la instalación para aplicar en vivo el logo, el ícono, la tipografía y los 60 colores (`ME10`) de la empresa.
  - La base suma en `GET /api/settings/presentation` (o en una lectura autenticada del menú) una lista declarativa `navigationExtensions` leída de `Extensions:Navigation` (grupos, enlaces, clave de ícono de `shared/ui/icons`, URL y permiso `ext-<área>.*`). `Sidebar.tsx` muestra en el menú lateral tanto las secciones de la base como las de la empresa filtradas por los permisos efectivos de la persona: hacer clic dentro del mismo grupo navega instantáneamente con React Router, y cruzar entre una pantalla de la empresa y una de la base (como `Formularios` o `Usuarios`) navega con sesión ya iniciada y exactamente el mismo caparazón visual.
  - Los textos propios viven en `src/locales/{es,en}/<área>.json` del repositorio privado, con el mismo `parity.test.ts` y voseo rioplatense.
- **Qué gana:**
  - **PR3 100 % intacto** en el front de la base y **cero tráfico pasando dos veces** por la Container App de la base (importante: verificamos en `backend.md:76` que Kestrel en la Api base limita los cuerpos a `1 MiB` salvo `[RequestSizeLimit]` explícito, y pasar subidas/descargas de archivos por un proxy dentro de la Api base pagaría doble vCPU y exigiría excepciones de tamaño).
  - **Verificación estática total:** `tsc -b`, `oxlint` (incluidas las reglas de diseño visual), `vitest` y `playwright` corren de forma estándar sobre el repositorio privado sin magia en runtime.
  - **Funciona idéntico hoy y en el multitenant (CE9).**
- **Qué pierde:**
  - Cruzar desde una pantalla de la base a una pantalla propia de la empresa (y viceversa) hace una navegación de documento entre los dos orígenes (~200–400 ms con caché del navegador y sesión OIDC activa), `BroadcastChannel` del cierre de sesión entre pestañas no cruza subdominios (se resuelve con `checkSession` OIDC / revocación al enfocar o cambiar de pantalla), y una grabación de pantalla de `ScreenRecordingBar` iniciada en la base se corta si la persona navega al otro subdominio (desde el SPA propio, «Reportar el problema» redirige igual a `/soporte/nuevo` de la instalación pasando `screenName`, `screenPath` y `traceId`).
  - Con dominio personalizado pide un segundo par `CNAME` + `TXT asuid` en el DNS. *(Variante sin segundo DNS: servir el SPA propio bajo `/ext/` detrás de un proxy reverso YARP en la Api base evita el segundo subdominio y comparte `BroadcastChannel`, a costa de enrutar tráfico por la Api base y abrir el límite de cuerpo en `/ext/api/*`).*

#### Opción 2: Un solo SPA compuesto en tiempo de build por empresa con `@arquitecturabase/shell` (*Build-Time Composed SPA*)

- **Decisión que cambia:** **enmienda PR3 en el front** para las empresas con pantallas propias.
- **Cómo funciona:** `ArquitecturaBaseFront` exporta `createApp({ extraRoutes, extraNavigation, extraLocales })` como paquete `@arquitecturabase/shell`. El repositorio privado del front importa ese paquete, inyecta sus rutas `lazy()`, ítems de menú y traducciones, y compila un único bundle `dist/` con todas las pantallas (las de la base más las propias).
- **Qué gana:** un solo origen, un solo `RouterProvider` en memoria sin ninguna recarga al cambiar entre `WhatsApp`/`Formularios` y las pantallas propias, `BroadcastChannel` único y grabación de pantalla continua en toda la app, manteniendo tipado estático completo en `tsc -b`.
- **Qué pierde:** requiere o bien empaquetar una imagen propia de la Api base con ese `wwwroot` (rompiendo PR3), o bien servir el SPA desde `ca-ext` haciendo proxy hacia la Api base; y **no se puede usar en el dominio compartido del multitenant** (donde un único SPA público atiende a todas las organizaciones).

#### Opción 3: Micro-frontend remoto cargado en runtime por el SPA de la base (*Runtime ESM / Module Federation*)

- **Cómo funciona:** el SPA de la base permanece sin recompilar y, si `installedFeatures` o `presentation` declara un módulo remoto, importa dinámicamente en el navegador `/ext/remoteEntry.js` servido por el satélite, compartiendo `react`, `react-router`, `@tanstack/react-query`, `react-i18next` y `@arquitecturabase/ui` en memoria.
- **Qué gana:** conserva PR3 en la imagen de la base y a la vez mantiene un único documento React en el navegador (funciona también en el multitenant cargando el bundle remoto del tenant activo).
- **Qué pierde:** **complejidad alta y fragilidad en runtime («atado con pinza» para este tamaño de equipo):** compartir singletons de React 19, contextos de Radix/Toaster, React Router Data APIs y hojas de estilo de Tailwind v4 entre builds Vite separados es propenso a fallas silenciosas en producción cuando la base actualiza dependencias o cambia una pieza de `shared/ui` antes de que se recompile el remoto.

---

### CE5 · Publicar (workflows y script de provisión)

**Resuelta por lo elegido en CE1 (2026-12-07):** el pipeline público sigue probando la base. Un pipeline privado le suma las
carpetas de las empresas, corre sus tests y arma la única app, que va a dev. Cada cliente recibe ese mismo paquete con la
aprobación del titular (PR3). El script no crea recursos nuevos.

#### Opción 1 (Recomendada): Conservar intacta la promoción de la base y sumar un bloque opcional en `provision-azure.sh` más un pipeline propio por repositorio privado de empresa

- **Qué cambia en `docs/deploy/provision-azure.sh`:**
  - Sólo cuando se pasa `COMPANY_EXT_ENABLED=true` (y opcionalmente `COMPANY_GITHUB_REPOSITORY=owner/repo-privado` y `COMPANY_CUSTOM_DOMAIN=...`):
    1. Crea la base `extdb` en `$PG` y guarda el secreto `ext-db-connection` en `ca-ext-$INSTALLATION`.
    2. Crea la Container App `ca-ext-$INSTALLATION` en `$ACA_ENV` (`minReplicas: 0` por defecto, o `COMPANY_MIN_REPLICAS=1`, con probes `/alive` y `/health` y `AcrPull` sobre `$ACR`).
    3. Crea una segunda credencial federada OIDC en `$DEPLOY_IDENTITY` (o identidad propia acotada a `ca-ext` y `$PG`) para `repo:$COMPANY_GITHUB_REPOSITORY:environment:prod-$INSTALLATION` y carga sus variables de environment con `gh`.
    4. Carga en `ca-arquitecturabase-$INSTALLATION` los clientes OIDC de extensión y lo que traiga `EXTRA_SETTINGS_FILE` (`Extensions__Permissions`, `Extensions__Navigation`).
  - Para `dev` y cualquier cliente sin `COMPANY_EXT_ENABLED=true`, el script hace **exactamente lo mismo que hoy**.
- **Qué cambia en los tres workflows de `ArquitecturaBase`:**
  - `deploy.yml`: conserva sus 4 jobs actuales y agrega en `build` (sólo en `main`, sin `inputs.ticket` del bot) la publicación de `@arquitecturabase/ui` (y `ArquitecturaBase.Primitives` si se usa) en GitHub Packages con versión `0.0.<run_number>-<sha>`.
  - `publish-azure.yml` y `deploy-production.yml`: **sin cambios**.
- **Cómo publica el repositorio privado de la empresa:**
  - Tiene sus propios `deploy-ext.yml` (corre `tsc -b`, `lint`, `vitest`, `playwright`, tests .NET con Testcontainers, arma `image-ext.tar.gz` bajo el repositorio `$ACR/arquitecturabase-ext/<cliente>` y `efbundle-ext`, y opcionalmente despliega en un `ca-ext-dev` de pruebas) y `deploy-ext-production.yml` (con aprobación obligatoria del titular en `prod-<cliente>`, abre firewall temporal en `$PG`, corre `efbundle-ext` sobre `extdb` antes de actualizar la revisión de `ca-ext-<cliente>` y verifica `/alive`, `/health` y discovery/introspección).
- **Qué gana:** mantiene los repositorios públicos 100 % libres de nombres o referencias a repositorios privados, conserva PR3 y permite desplegar mejoras de la base o cambios de una empresa con ritmos independientes y la misma disciplina de `efbundle` antes de imagen.
- **Qué pierde:** una empresa con código propio tiene dos promociones independientes cuando un cambio extraordinario toca a la vez un contrato nuevo de la base y su consumidor en el satélite (primero se promueve la base, después el satélite).

#### Opción 2: Un workflow orquestador único que promueve base y satélite juntos en cada despliegue del cliente

- **Qué gana:** un solo «Run workflow» actualiza los dos contenedores del cliente en orden.
- **Qué pierde:** exige guardar en `ArquitecturaBase` tokens con acceso a repositorios privados de clientes (riesgo de credenciales cruzadas que `.github/workflows/AGENTS.md` evita expresamente) e impide publicar un ajuste urgente de una regla de la empresa sin promover a la vez una corrida nueva de la base.

#### Opción 3: Compilar y publicar una única imagen combinada desde el repositorio privado (correspondiente a CE1 Opción 2/3)

- **Decisión que cambia:** **enmienda PR3.**
- **Qué gana:** una sola Container App que actualizar en `publish-azure`.
- **Qué pierde:** el repositorio privado reemplaza a `deploy-production.yml` para ese cliente, tiene que correr `efbundle` de la base **y** `efbundle-ext` propio en cada despliegue, y obliga a reconstruir y promover la imagen privada cada vez que se quiere llevar una mejora general de `ArquitecturaBase` a ese cliente.

---

### CE6 · El trabajo en la PC con Aspire

**Resuelta por lo elegido en CE1 (2026-12-07):** en la PC, el repositorio privado se clona al lado de la base. La solución,
el AppHost y el front de la base suman las carpetas de las empresas cuando están, y compilan igual sin ellas.

#### Opción 1 (Recomendada): `AppHost` propio en el repositorio privado de la empresa que levanta la base y el satélite juntos, dejando `ArquitecturaBase.AppHost` sin tocar

- **Cómo funciona:**
  - `src/ArquitecturaBase.AppHost/AppHost.cs` no se toca: quien trabaja en la base corre `aspire run` y `aspire stop` como siempre.
  - El repositorio privado de la empresa trae su propio `Company.AppHost` (unos 60 renglones) que asume los repositorios vecinos `../ArquitecturaBase` y `../ArquitecturaBaseFront`:
    1. Reutiliza el mismo contenedor PostgreSQL persistente en el puerto `5433` (`arquitecturabase-pgdata`) declarando **ambas bases** (`appdb` y `extdb`), más `cache` (Redis 8.6) y `storage` (Azurite).
    2. Levanta `ArquitecturaBase.Api` (`../ArquitecturaBase/src/ArquitecturaBase.Api/ArquitecturaBase.Api.csproj`) y `ArquitecturaBaseFront` (`../ArquitecturaBaseFront`, puerto `5173`) inyectándoles por variables de entorno los permisos `Extensions__Permissions`, los enlaces `Extensions__Navigation` y el cliente OIDC local del satélite.
    3. Levanta `Company.Api` (conectada a `extdb`, al issuer local `https://localhost:5173` y a un contenedor o doble local con datos ficticios del ERP de la empresa — nunca a la IP productiva del cliente por defecto) y `company-front` (en un puerto HTTPS fijo, por ejemplo `5174`).
  - Se levanta todo con un solo `aspire run` desde el repo de la empresa y **se apaga siempre con `aspire stop`**.
- **Qué gana:** prueba en la PC el recorrido real completo (login OIDC único, edición de permisos propios en `Roles` de la base, marca `ME10`, navegación de ida y vuelta y datos propios) sin escribir una sola línea sobre empresas en `ArquitecturaBase`. Para los tests automatizados (`Company.Api.IntegrationTests`), el satélite usa un doble liviano de introspección/API de la base sobre `Testcontainers`, así `dotnet test` del satélite corre aislado en segundos sin levantar los cuatro repositorios.
- **Qué pierde:** levantar los dos pares (Api + Vite de la base y Api + Vite de la empresa) consume ~1,5 a 2 GB más de RAM en la PC mientras dura la prueba integrada (para programar lógica pura o componentes aislados de la empresa alcanza con sus tests unitarios/Vitest sin abrir Aspire).

#### Opción 2: Enchufar el satélite por configuración local (`user-secrets`) dentro del `AppHost` de `ArquitecturaBase`

- **Qué gana:** un único punto desde donde correr `aspire run`.
- **Qué pierde:** como `ArquitecturaBase.AppHost.csproj` es público y no puede tener `<ProjectReference>` al `.csproj` privado, tendría que lanzar la Api privada con `AddExecutable("dotnet", "run ...")`, perdiendo depuración integrada de proyectos en el IDE y metiendo código de carga dinámica en el `AppHost` público.

#### Opción 3: Levantar sólo el satélite en la PC con un simulador OIDC/API de la base

- **Qué gana:** consumo mínimo de memoria y arranque instantáneo.
- **Qué pierde:** no verifica contra el `OpenIddict`, el `PermissionService` ni la pantalla `Roles` reales de la base; los desajustes de redirect URIs, CSP o permisos recién aparecen al desplegar en la nube.

---

### CE7 · Cómo llegan las mejoras de la base a cada empresa

**Resuelta por lo elegido en CE1 (2026-12-07):** cada mejora de la base entra en la próxima app armada, que es la misma para
todas. Antes de dev, el pipeline privado corre los tests de las empresas contra esa base.

#### Opción 1 (Recomendada): Promoción directa del servidor base + contrato HTTP/OIDC estable con cohorte exportada + actualización controlada de `@arquitecturabase/ui`

- **Cómo funciona:**
  1. **Mejoras del back y de las pantallas de la base** (parches de seguridad, mejoras en WhatsApp, Formularios, IA, ARCA, Soporte o Administración): llegan a la instalación de la empresa **exactamente con `deploy-production.yml`**, sin recompilar ni redesplegar el satélite.
  2. **Protección contra roturas del contrato:** el satélite sólo toca contratos estables (OIDC estándar, `GET /api/me` y `GET /api/settings/presentation`), regidos por cambios aditivos ([ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md)). Un test de `ArquitecturaBase.Api.IntegrationTests` exporta los cuerpos reales de esos endpoints de extensión como artefacto/cohorte, y el CI del repositorio privado de cada empresa valida sus esquemas estrictos (`zod` y DTOs C#) contra esa cohorte.
  3. **Mejoras de diseño y piezas comunes (`@arquitecturabase/ui`):** cada empresa fija una versión exacta en su `package.json` (nunca `latest`, para que un cambio de la base no rompa su build por sorpresa). Un workflow semanal automatizado en el repo privado prueba subir `@arquitecturabase/ui` a la última versión publicada por `main`, corre `tsc -b`, `lint`, `vitest` y `playwright`, y deja el PR listo para unir y promover.
- **Qué gana:** una empresa nunca frena a `main` de la base, una mejora urgente del núcleo o de WhatsApp se promueve en minutos sin tocar código privado, y ningún cliente queda meses atrás en componentes visuales.
- **Qué pierde:** las mejoras de `shared/ui` (por ejemplo un ajuste en `Picker` o `DataTable`) aparecen en las pantallas de la base apenas se promueve la base, y en las pantallas propias de la empresa recién cuando se aprueba y publica la actualización semanal de `@arquitecturabase/ui`.

#### Opción 2: Pipeline cruzado que corre las suites de todas las empresas en cada push de la base

- **Qué gana:** detecta en el acto si un cambio en `@arquitecturabase/ui` o en un endpoint afecta a alguna empresa.
- **Qué pierde:** acopla el CI público con repositorios privados, escala mal en minutos de GitHub Actions al sumar empresas y hace que una prueba rota de un cliente bloquee despliegues de `dev`.

#### Opción 3: Congelar cada empresa en la versión con la que salió y actualizar sólo cuando pide cambios nuevos

- **Qué gana:** cero mantenimiento periódico mientras la empresa no pida desarrollos.
- **Qué pierde:** acumula divergencia visual entre las pantallas de la base (que avanzan) y las del satélite (congeladas), y vuelve costosa cualquier actualización futura.

---

### CE8 · El criterio: qué va a la base genérica y qué va al código de una empresa

**Elegida por el titular el 2026-12-07:** «A la base». Las preguntas 1 y 2 de la opción 1 quedan como están. La 3 sigue lo
del 27/11: si algo puede ser genérico y configurable, va a la base aunque lo pida una sola empresa. No se adopta la regla
del segundo cliente.

#### Opción 1 (Recomendada): Árbol de tres preguntas alineado al ADR 0033 (concepto configurable vs. regla/esquema idiosincrático, con regla del segundo consumidor para lo dudoso)

Al relevar cualquier pedido nuevo o pantalla a migrar de un cliente, se pasa por estas tres preguntas en orden:

1. **¿Es un concepto de negocio generalizable donde lo particular de la empresa son sólo definiciones y datos?**
   - Si se resuelve con lo que ya existe en la base o con uno de los motores cerrados y deterministas previstos en el [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md) (`C1` a `C17`: formularios con bloques, catálogos con orígenes externos, flujos con estados y asignación `C6`, relaciones `C7`, avisos por tiempo `C8`, saldos por movimientos `C10`, tableros cruzados `C12`), **va a la base** como capacidad genérica, configurable a mano y con la IA, sin nombrar empresa ni rubro.
2. **¿Exige acoplarse a la semántica interna de un sistema heredado de esa empresa o a fórmulas/formatos exclusivos que romperían el techo del ADR 0033?**
   - Si requiere consultas SQL específicas sobre tablas internas de su ERP sin API, conciliar estados vivos atados a claves compuestas particulares de ese ERP, cálculos multi-período con excepciones contables propias o entregables `.xlsx`/`.pdf` con diseño reglamentario/operativo exclusivo —cosas que en un motor genérico obligarían a meter scripts o fórmulas libres prohibidos por el ADR 0033—, **va al repositorio privado de la empresa**, rehecho con las capas, permisos, piezas de `shared/ui` y tests de la base.
3. **¿Es un concepto potencialmente reutilizable que no está en `C1–C17` y hoy sólo lo necesita una empresa?**
   - Se aplica la **regla del segundo consumidor (*Rule of Two/Three*)**: si diseñar y calificar con IA un motor universal nuevo frena la entrega sin evidencia de cómo lo usan otras empresas, nace acotado y limpio en el satélite de la primera empresa; cuando una **segunda empresa** pide el mismo concepto, ya con dos casos reales se diseña el esquema cerrado en la base (ADR 0033) y se migra.

- **Qué gana:** protege a `ArquitecturaBase` tanto de contaminarse con parches por rubro/cliente como de inventar motores hiper-abstractos sin segundo caso real, y destraba la migración completa de una empresa real desde el día uno.
- **Qué pierde:** exige disciplina en la planificación para no usar el repositorio privado como atajo para procesos que sí eran un formulario, un flujo `C6` o un saldo `C10` (por ejemplo, préstamos y cuotas o tareas de devolución sobre cuentas vencidas).

#### Opción 2: «Todo motor genérico primero» (sólo el adaptador crudo del ERP va al código de la empresa)

- **Qué gana:** casi toda pantalla nueva suma capacidades para todos los clientes futuros.
- **Qué pierde:** bloquea la migración de la primera empresa hasta haber diseñado, programado y calificado con IA los cinco motores nuevos de `AB-40`, y empuja a forzar reglas contables irrepetibles dentro de esquemas JSON que se vuelven difíciles de usar para las demás empresas.

#### Opción 3: «Todo al repositorio de la empresa primero» y extraer a la base recién cuando se repita en varios clientes

- **Qué gana:** velocidad inicial máxima para el primer cliente.
- **Qué pierde:** contradice el ADR 0033 y multiplica código a mantener en privado para necesidades que ya están relevadas como comunes en `2026-11-19-procesos-cargados-a-mano.md`.

---

### CE9 · Qué pasa al migrar al multitenant (`ArquitecturaBaseMutitenant`)

**Postergada por el titular el 2026-12-07:** «olvidate de la parte multitenant, dsps vere eso». Se decide con el plan de
pase al multitenant.

#### Opción 1 (Recomendada): El satélite de cada empresa sigue corriendo aislado y pasa a autenticarse y autorizarse contra su organización en el multitenant (*Tenant-Bound Satellite*)

- **Cómo funciona:**
  - `ArquitecturaBaseMutitenant` y `ArquitecturaBaseMutitenantFront` permanecen **100 % puros, públicos y sin una sola línea de ninguna empresa**: todas las organizaciones estándar comparten la misma Api (2+ réplicas) y la misma base con RLS.
  - Cuando una empresa con código propio migra su instalación individual al multitenant:
    1. Sus usuarios, roles, configuración, WhatsApp y formularios pasan a su organización (`TenantId`) en el multitenant.
    2. Su servicio satélite (`ca-ext-<empresa>`) **no se reescribe**: conserva su repositorio privado, sus pantallas y su base `extdb`; sólo cambia su `Authentication:Issuer` al dominio principal del multitenant y agrega una guarda global que exige en todo token `access == "business"` y `tenant_id == <Guid fijo de su organización>` (cualquier token `consumer`, `platform` o de otra organización recibe `403`/`404`).
    3. En el multitenant, una extensión por organización (en la misma línea de `platform.TenantFeatures` y `[FeatureGate]`, `docs/rules/modulos-habilitados.md`) aporta los permisos `ext-<área>.*` y enlaces `navigationExtensions` **únicamente cuando el tenant activo es esa organización**: ninguna otra organización ni operador ajeno ve esos permisos en `Roles` ni esos ítems en su menú.
- **Qué gana:**
  - **Cumple en el multitenant la regla central de `AB-283`:** el código de una empresa nunca se mezcla con el de `ArquitecturaBase` ni con el de otra empresa.
  - **Seguridad y estabilidad del SaaS:** las credenciales hacia el ERP interno de la Empresa A existen sólo en el contenedor satélite de la Empresa A, jamás en las réplicas compartidas del multitenant que atienden a las Empresas B, C y D; y desplegar un cambio para la Empresa A nunca redespliega el multitenant.
  - **Baja el costo fijo mensual de esa empresa:** deja de pagar un servidor PostgreSQL propio (si `extdb` pasa como base aislada en el servidor compartido), un Redis propio y una Container App base propia (~USD 35–60/mes), quedando únicamente su liviano `ca-ext-<empresa>` (~USD 0–4/mes en tarifa quieta o escala a cero).
- **Qué pierde:** en `ArquitecturaBaseMutitenant` hoy los permisos de organización son estáticos en `Permissions.cs` (con unión cerrada `OrganizationPermission` en `usePermissions.ts`) y OpenIddict expone `authorize|token|logout|userinfo|revoke` sin `introspect` ni `client_credentials` (`backend.md:174-175`, `docs/rules/permisos.md:25`), por lo que el plan de paso al multitenant debe habilitar `/connect/introspect` y extender el catálogo de permisos y enlaces de menú con metadatos dinámicos acotados a un `TenantId` específico.

#### Opción 2: Empaquetar los módulos privados de todas las empresas dentro de un despliegue privado del multitenant, separados con `[FeatureGate]` y RLS

- **Cómo funciona:** al llegar al multitenant se retiran los satélites; un repositorio privado «ensamblador» del proveedor junta `ArquitecturaBaseMutitenant` con los módulos `Modules/<EmpresaA>`, `Modules/<EmpresaB>`, etc., guarda todas sus tablas en el esquema `tenant` con `ITenantOwned` + RLS forzado y prende cada uno sólo para su organización con `[FeatureGate("custom-<empresa>")]` en `platform.TenantFeatures`.
- **Qué gana:** cero contenedores satélite en producción y un único SPA para todas las organizaciones sin cambio de subdominio.
- **Qué pierde:** **viola directamente la decisión del 6/12 de no mezclar el código de una empresa con el de otra**: acopla en un mismo binario y proceso las dependencias, migraciones y credenciales hacia ERPs externos de todos los clientes con código propio, obliga a redesplegar todo el SaaS cada vez que una empresa cambia una pantalla suya y exige reescribir la persistencia de cada empresa si hoy nació como satélite.

#### Opción 3: Mantener en instalación dedicada (`produccion-por-cliente`) a las empresas con código propio y pasar al multitenant sólo a las empresas 100 % estándar

- **Cómo funciona:** el multitenant no incorpora ningún mecanismo de extensión por empresa; tener código propio o conexión a un ERP interno implica quedarse en su grupo `rg-arquitecturabase-<cliente>` dedicado (*Single-Tenant Enterprise Tier*).
- **Qué gana:** simplicidad máxima en `ArquitecturaBaseMutitenant` (cero permisos ni enlaces dinámicos por tenant) y aislamiento físico total de base, caché, archivos y red para esos clientes.
- **Qué pierde:** conserva el piso de ~USD 35 a 60/mes de infraestructura dedicada en Azure por cada empresa que tenga aunque sea un módulo propio chico, y obliga a seguir operando y promoviendo esas instalaciones una por una. *(Nota: es compatible como nivel comercial opcional encima de la Opción 1 para un cliente grande que pague aislamiento físico dedicado, sin obligar a ello a todos).*

---

## 4. Revisión adversarial contra el código

Cada afirmación sobre el estado actual y sobre la viabilidad de las opciones recomendadas fue contrastada contra los archivos reales de los repositorios:

| Punto revisado | Verificación contra el código | Impacto / ajuste aplicado en este documento |
| --- | --- | --- |
| Composición y frontera de módulos en `ArquitecturaBase` | `src/ArquitecturaBase.Api/Program.cs:43-71` y `tests/ArquitecturaBase.ArchitectureTests/ModuleBoundaryTests.cs:39-53, 141-159, 272-329`. El detector escanea todos los `.cs` y `.csproj` de `src` y `tests` y exige un registro público estático por capa llamado desde `Program.cs`. | Confirmado: una fuente genérica `ConfigurationPermissionCatalogSource` vive en el núcleo (`Application/Channels`) sin tocar `Modules/*` ni violar `ModuleBoundaryTests`. |
| Agrupación de áreas e inclusiones en `IPermissionCatalog` y `RO3-D` | `src/ArquitecturaBase.Application/Services/Roles/RoleService.cs:80-93, 266`, `src/ArquitecturaBase.Application/Channels/PermissionCatalog.cs:67-70, 86, 118-119`, `ArquitecturaBaseFront/src/features/roles/lib/permissionPicker.ts:16-59` y `src/auth/usePermissions.ts:3-21`. | **Hallazgo corregido en CE3:** `RoleService.AreaOf` corta en el **primer** punto para armar las bandas plegables de `RO3-D`, mientras que `PermissionCatalog.PrefixOf` corta en el **último** punto para validar `Includes`, y `areaHelp` exige `Description` para el tooltip `(i)`. Usar `ext.<área>.<acción>` habría colapsado todas las áreas de la empresa en una sola banda `"ext"`; con `ext-<área>.<acción>` cada área propia tiene su banda e inclusiones sin tocar `RoleService` ni el front de Roles (`PermissionRequirement` en el front ya es `string \| readonly string[]`). |
| Un solo `ApplicationDbContext` y snapshot único | `src/ArquitecturaBase.Infrastructure/Persistence/ApplicationDbContext.cs:17-45` y `docs/guides/quitar-soporte.md:56-57, 67-85`. También `ErrorCodeTests` exige que toda clave de `Errors.resx` exista en Domain. | Confirmado por qué compartir `ApplicationDbContext` entre repositorios separados rompe `ApplicationDbContextModelSnapshot.cs` y `ErrorCodeTests`: el código por empresa necesita su propio `DbContext` e historial de migraciones (`extdb`) y sus propios `.resx`. |
| Validación de tokens OIDC entre la base y un servicio satélite | `src/ArquitecturaBase.Infrastructure/Identity/OpenIddict/OpenIddictRegistration.cs:38, 75-83, 100-103` y `src/ArquitecturaBase.Infrastructure/Persistence/Seed/OpenIddictSeeder.cs:40-79`. | **Hallazgo crítico corregido en CE3:** OpenIddict en la base **no** desactiva el cifrado del access token (es JWE cifrado con el PFX `Encryption`) y usa `EnableTokenEntryValidation()` contra la base para revocación inmediata. Validar un JWT por JWKS público fallaría al leer un token cifrado. Como `SetIntrospectionEndpointUris` (`/connect/introspect`) **ya está registrado** (`línea 38`), la opción recomendada usa introspección estándar OAuth 2.0 con un cliente confidencial sembrado en `OpenIddictSeeder`, sin compartir PFX ni perder revocación instantánea. |
| Límite de cuerpo y fallback del SPA si se hiciera proxy por la Api base | `docs/architecture/backend.md:76, 224-228` y `ArquitecturaBaseFront/vite.config.ts:33-40`. Kestrel limita los cuerpos a `1 MiB` salvo `[RequestSizeLimit]`, y `UseSpaFallback` intercepta `GET`/`HEAD` sin endpoint fuera de `BackendPrefixes`. | **Hallazgo incorporado en CE4:** enrutar el satélite a través de la Api base chocaría con el tope de `1 MiB` en importaciones Excel/archivos y pagaría doble cómputo en Container Apps; por eso en CE4 se prioriza subdominio propio directo a `ca-ext-<cliente>` (dejando `/ext/` por proxy sólo como variante consciente de esos dos ajustes). |
| Capacidad de conexiones del PostgreSQL B1ms | `docs/deploy/provision-azure.sh:324-326`. La Api base fija `Maximum Pool Size=15` para dejar margen a dos revisiones y al `efbundle` dentro de las ~50 conexiones del `Standard_B1ms`. | Confirmado en CE3: `ca-ext-<cliente>` debe fijar `Maximum Pool Size=10` (15 + 10 = 25 en régimen; incluso con una revisión saliente y un `efbundle`, entra dentro del tope del B1ms sin subir de tier). |
| Tarifa quieta y costo de una segunda Container App | `docs/plans/2026-11-27-produccion-por-cliente.md:273-279` (ADR 0038) y `docs/deploy/provision-azure.sh:184-252`. | Confirmado en CE1 y CE5: `ca-ext-<cliente>` no puede tener workers con bucles de espera fija, y con `minReplicas: 0` (o `1` sin sondeos vacíos) mantiene el costo marginal entre ~USD 0 y ~USD 4/mes. |
| Cableado de rutas, menú, traducciones y fronteras en `ArquitecturaBaseFront` | `src/app/routes.tsx:39-208`, `src/layouts/navigation.ts:12-25, 59-137`, `src/shared/i18n/index.ts:46-58` y `src/test/architecture/featureDependencies.test.ts:16-50`. | Confirmado: hoy rutas y menú son listas estáticas en TypeScript e `i18n` resuelve `../../locales/${language}/${namespace}.json` relativos al bundle compilado; por eso mostrar enlaces hacia una extensión sin tocar código por empresa requiere `navigationExtensions` declarativas en `Sidebar`, mientras que el SPA propio carga sus propios JSON locales con la misma estructura. |
| Seguridad de caché en GitHub Actions | `.github/workflows/AGENTS.md:15` y `.github/workflows/deploy.yml:240-247` (`AB-128`). El job `build` corre con `package-manager-cache: false`. | Confirmado en CE5: si `deploy.yml` publica `@arquitecturabase/ui`, debe hacerlo desde un job limpio sin restaurar caché escribible por ramas del bot y con permisos mínimos (`packages: write` separado de secretos de Azure). |
| Módulos, permisos y OIDC en `ArquitecturaBaseMutitenant` | `ArquitecturaBaseMutitenant/docs/rules/modulos-habilitados.md:10-28`, `docs/rules/modulos.md:14-15`, `docs/rules/permisos.md:24-28`, `docs/architecture/backend.md:173-177` y `ArquitecturaBaseMutitenantFront/docs/rules/accesos-y-permisos.md:12-35`. | **Hallazgo incorporado en CE9:** a diferencia de `ArquitecturaBase` (que ya tiene `IPermissionCatalogSource` y `/connect/introspect`), el multitenant declara hoy `Permissions.cs` estático (con unión cerrada `OrganizationPermission` en el front) y no habilita aún `/connect/introspect` ni `client_credentials`. Queda explícito en CE9 qué dos piezas puntuales suma el multitenant al recibir el primer satélite, sin meter código de clientes en `Modules/*`. |

### Lo que no se pudo verificar en esta subtarea

1. **Facturación efectiva de la tarifa quieta en Azure Container Apps tras el ADR 0038 (`AB-288`):** `AV1–AV6` está en programación; no tenemos acceso a Azure desde este entorno para medir si el probe `Readiness` actual (`periodSeconds: 10` contra `/health`, `provision-azure.sh:245`) permite que una Container App con `minReplicas: 1` entre efectivamente en tarifa quieta o si para un satélite conviene `minReplicas: 0` por defecto (o `Readiness` liviano sin golpear bases cada 10 s).
2. **Latencia y topología de red de salida desde la red local de la primera empresa:** no se verificó desde este entorno si el servidor local donde corre su ERP tiene salida HTTPS directa irrestricta para un conector saliente hacia Azure o restricciones de proxy corporativo.
3. **Rule-based routing (`httpRouteConfigs`) en la suscripción y región `centralus` de Azure Container Apps:** no se ejecutó `az` contra Azure para comprobar disponibilidad/limitaciones de ruteo por path a nivel de entorno de Container Apps (no bloquea la opción recomendada de CE4, que usa subdominio/FQDN directo de `ca-ext-<cliente>`).

---

## 5. Verificación de Claude y lo que eligió el titular (2026-12-07)

Claude contrastó el documento contra `ArquitecturaBase` en `c3a71c87`, `ArquitecturaBaseFront` en `4c096445` y
`ArquitecturaBaseMutitenant` en `b2334284`. Entre `f376f630`, el que leyó Antigravity, y `c3a71c87` entraron el ADR 0039 y el
primer corte de avisos: no mueven las rutas citadas, pero sí lo que el documento dice de los trabajos en segundo plano (fila
B13). De 50 afirmaciones de hecho, 41 están bien y 9 están mal, incompletas o desactualizadas; además, el costo de CE1-1
estaba subestimado.

### Lo que eligió el titular

- **CE1:** una opción que el documento no traía: una sola app con una carpeta por empresa, que cada instalación prende o no.
  El código de cada empresa vive en un repositorio privado suyo y un pipeline privado lo suma a la base al armar la app.
- **CE4:** las pantallas de una empresa, dentro de la misma app.
- **CE8:** a la base, como el 27/11, sin la regla del segundo cliente.
- **CE9:** postergada hasta el plan de pase al multitenant.
- **CE2, CE3, CE5, CE6 y CE7** salen de CE1; cada una tiene su renglón arriba.

### Resolución de AB-291 al 15/12/2026

Tras la [comparación](2026-12-07-antigravity-codigo-por-empresa-comparacion.md#recomendación-para-este-caso-concreto), se adopta la opción A en el [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md). CE1 a CE8 quedan definidas en el [plan](../plans/2026-11-27-produccion-por-cliente.md#extensiones-privadas-por-empresa). CE9 sigue diferida. El análisis siguiente conserva las preguntas y estimaciones originales del 07/12.

### Lo que AB-291 tiene que resolver

Lo elegido todavía no tiene su mecanismo. El ADR y el plan de AB-291 lo fijan con lo más simple que cumpla las reglas de la
base:

1. **El repositorio privado:** uno del titular, con una carpeta por empresa y la misma estructura que un módulo opcional (sus
   capas, su `src/features/<m>` y sus tests). Nada de una empresa en la carpeta de otra. Si conviene un repositorio por
   empresa, lo dice el ADR.
2. **El armado, sólo en privado:** un workflow del repositorio privado toma la base en el commit de una corrida verde de
   `deploy.yml`, le suma las carpetas, compila, corre los tests de las empresas y arma la imagen y el bundle. En un
   repositorio público los logs y los artefactos los ve cualquiera (el `azure-dev-package` se puede bajar), así que ahí no
   entra nada privado, y el repositorio público no guarda un token hacia el privado.
3. **PR3 sigue:** dev recibe la app armada y cada cliente recibe ese mismo paquete con la aprobación del titular. El plan
   decide quién publica en dev (hoy, el job `deploy` de `deploy.yml`) y cómo sigue `deploy-production.yml`.
4. **Un punto de composición que no nombra empresas:** `Program.cs`, `routes.tsx` y `navigation.ts` no pueden nombrar a una
   empresa. La base trae un punto vacío que el armado completa, sin reflexión ni descubrimiento por convención, y
   `ModuleBoundaryTests` y `featureDependencies.test.ts` lo aceptan como lugar de composición.
5. **Se prende por instalación:** con una clave de configuración que define el módulo y carga el script con
   `EXTRA_SETTINGS_FILE`, que ya existe. Apagado, sus rutas responden 404 y su menú no aparece, como Soporte con
   `installedFeatures`.
6. **Migraciones propias:** la cadena y el snapshot públicos no pueden nombrar entidades privadas. Cada empresa tiene su
   `DbContext`, su esquema y su historial de migraciones en la base de su instalación, y su bundle corre después del de la
   base. El plan decide cómo entra en `IUnitOfWork` y si el bundle de una empresa corre sólo donde está prendida.
7. **Textos, errores y permisos:** el `Errors.resx` central es público, así que los textos de una empresa van en sus `.resx`
   y `ErrorCodeTests` y `ResourceParityTests` los leen igual. Los permisos, con un `IPermissionCatalogSource` del módulo
   (ADR 0010): aparecen en Roles y el seed se los da a Admin.
8. **Tests:** los de una empresa viven en el repositorio privado, en `Modules/<M>` y `TestFeatures/Modules/<M>`, y corren en
   el armado. El CI público y el bot corren sin ellos.
9. **En la PC:** el repositorio privado se clona al lado de la base. La solución, el AppHost y el front suman sus carpetas
   cuando están y compilan igual sin ellas, y ningún archivo de una empresa puede terminar en un commit del repositorio
   público.
10. **Trabajos en segundo plano:** si una empresa los necesita, usa Wolverine y Hangfire como la base (ADR 0039).
11. **Costo:** USD 0 en Azure. El armado privado usa minutos de GitHub Actions privados; la cuenta gratis trae 2.000 por mes.
12. **Las reglas que cambian:** la línea de producto genérico del `AGENTS.md` raíz, el punto 4 de «Antes de programar», su
    fila en las premisas y lo del 27/11 en el plan de producción por cliente. La base sigue sin nombrar empresas, y lo
    exclusivo de una empresa va en su carpeta privada, que se arma con la base y se prende sólo en su instalación.

### Back

| # | Afirmación | Veredicto | Evidencia |
| --- | --- | --- | --- |
| B1 | Bloque de módulos en `Program.cs:43-71` y `AddApplication()` sin `Application.Modules.*` | Confirmada | `Program.cs:43-71`; `DependencyInjection.cs:126-128` |
| B2 | `ModuleBoundaryTests` lee el fuente, exige registro por capa y prohíbe `DbSet` de módulos | Confirmada | `ModuleBoundaryTests.cs:39-53, 125-132, 141-159` |
| B3 | `ConditionalHelpdeskRouteConvention` en `Api/Modules/Helpdesk/` | Confirmada | Está en la subcarpeta `Routing/` |
| B4 | Un `ApplicationDbContext`, `ApplyConfigurationsFromAssembly`, migraciones en una cadena y `RemoveHelpdesk` al quitar | Confirmada | `ApplicationDbContext.cs:17, 42`; `quitar-soporte.md:67-72` |
| B5 | Los textos de errores de un módulo viven en el `Errors.resx` central | Confirmada | `ErrorCodeTests.cs:60, 92` |
| B6 | Catálogo compuesto con `IPermissionCatalogSource` y `TryAddEnumerable`; `RoleSeeder` en `DatabaseSeeder.cs:47` | Confirmada | Cinco fuentes de módulos; `DatabaseSeeder.cs:47` |
| B7 | `RoleService.AreaOf` corta en el primer punto y `PermissionCatalog.PrefixOf` en el último | Confirmada | `RoleService.cs:83, 266`; `PermissionCatalog.cs:67-70, 86, 118-119` |
| B8 | Arnés de tests: `ModuleApplicationRegistration`, `IModuleArchitectureContribution` e `IApiTestModule` | Confirmada | `IApiTestModule` está en `Support/ApiTestModules.cs` |
| B9 | `/connect/introspect` registrado, access token cifrado y revocación en el momento | Confirmada | `OpenIddictRegistration.cs:38, 75-83, 100-103`; no hay `DisableAccessTokenEncryption` |
| B10 | Con eso un servicio aparte valida por introspección | Incompleta | OpenIddict sólo contesta la introspección a un cliente que sea audiencia o presentador del token (`ValidateAuthorizedParty`), y hoy el token sólo nombra el recurso de la Api. La base no tiene CORS (ni `AddCors` ni `UseCors` en `src`): un SPA en otro origen no puede canjear el código en `/connect/token` ni leer `/api/me` desde el navegador |
| B11 | `GET /api/me` y `GET /api/settings/presentation` existen | Confirmada | `/api/me` devuelve `Permissions` (`CurrentUserResponse.cs:26`); `presentation` es anónimo (`SettingsController.cs:31-32`) |
| B12 | Kestrel acepta cuerpos de hasta 1 MiB; `UseSpaFallback` y `BackendPrefixes` | Confirmada | `backend.md:76, 224-228` |
| B13 | Los trabajos en segundo plano siguen el ADR 0038, sin sondeos | Desactualizada | El ADR 0039 (7/12) lo reemplazó: lo que se prende solo va con Wolverine y lo que va por reloj, con Hangfire |
| B14 | ADR 0033:72 y el plan de procesos (`:133`, `:135`) | Confirmada | Citas textuales |
| B15 | AppHost: PostgreSQL en 5433 con volumen persistente, Redis 8.6, Azurite y Vite en 5173 | Confirmada | `AppHost.cs:9-14, 27, 37-41` |
| B16 | La introspección conserva el cierre de sesión instantáneo | Sólo dentro de una aplicación | Al cerrar sesión, la base revoca la autorización de quien cierra y su cookie (`ConnectController.cs:89-98`); los tokens de otra aplicación siguen valiendo. Revocar todo lo de una persona (`SignInService.cs:63-64`) es para bloquear o borrar una cuenta |

### Front

| # | Afirmación | Veredicto | Evidencia |
| --- | --- | --- | --- |
| F1 | Cada módulo en `src/features/<módulo>/`; `featureDependencies.test.ts` prueba por AST que una feature no importe otra | Confirmada | `featureDependencies.test.ts:16-50` |
| F2 | `routes.tsx` con rutas `lazy()`, `ProtectedRoute` y los shells | Confirmada | `routes.tsx:37-207`; `HelpdeskProblemReporter` va al lado de `AppLayout`, no lo envuelve |
| F3 | `navigation.ts` declara a mano el menú con `permission` y `feature` | Confirmada | `navigation.ts:17, 89, 131`; la comparación con `installedFeatures` está en `Sidebar.tsx:580` |
| F4 | Textos por namespace cargados con `import()` y `parity.test.ts` | Confirmada | `shared/i18n/index.ts:47`; `parity.test.ts:36-42` |
| F5 | `permissionPicker.ts` agrupa por área y `areaHelp` exige la descripción | Equivocada en parte | Los grupos llegan armados de `GET /api/permissions`; `areaHelp` sólo arma el texto. `PermissionRequirement` sí es `string \| readonly string[]` (`usePermissions.ts:3`) |
| F6 | `oxlint` con reglas de diseño visual | Equivocada en parte | `.oxlintrc.json` tiene dos reglas de React; las de diseño son tests de Vitest (`designRules.ts`) que corre `npm run lint` |
| F7 | `ScreenRecordingBar` y «Reportar el problema» hacia `/soporte/nuevo` | Confirmada, con detalles corridos | La barra está en `layouts/components/`; la pantalla recibe `screen` y `lastTraceId` |
| F8 | Piezas de `shared/ui`, formateadores, `appearanceVariables`, `httpClient` y tokens «Campo» | Confirmada | `shared/ui/*`, `shared/lib/*`, `shared/api/httpClient.ts`, `index.css:38`; `AppLayout` está en `layouts/` |
| F9 | Cohortes HTTP exportadas por el back en `src/test/fixtures/*-http` | Confirmada | `helpdesk-http/provenance.json` y `src/test/AGENTS.md:10` |
| F10 | Marca con 60 colores (ME10) | Confirmada | `appearance.ts:51-75`, `appearanceRoles.ts:4-14` |
| F11 | El front podría publicar `@arquitecturabase/ui` | Todavía no | `package.json` es `private`, sin `exports` ni compilación de librería |
| F12 | Un SPA en otro subdominio recupera la sesión de la instalación en silencio | No con el front de hoy | El front supone un solo origen para SPA, Api y OIDC: `authConfig.ts:3`, `accessRequests.ts:12-13`, `fetch` relativo (`httpClient.ts:74`) y recuperación por iframe con la cookie del mismo origen (`SessionRecovery.tsx:9-10`) |

### Despliegue

Los cuatro archivos no cambiaron entre `f376f630` y `c3a71c87`.

| # | Afirmación | Veredicto | Evidencia |
| --- | --- | --- | --- |
| D1 | Grupo, entorno, Log Analytics, Redis interno de 0,25 vCPU y 0,5 GiB | Confirmada | `provision-azure.sh:81, 94, 96, 159, 191-217`; que el entorno sea Consumption no lo fija el script |
| D2 | Api de 0,5 vCPU y 1 GiB, una réplica, probes `/alive` y `/health` | Confirmada | `:241, 243-248`: inicio y vida contra `/alive` (10 y 30 s), lista contra `/health` cada 10 s |
| D3 | Storage privado sin claves compartidas, `files-content` y SAS de delegación | Confirmada | `:283, 291, 297` |
| D4 | PostgreSQL 18 B1ms con `appdb` y `Maximum Pool Size=15` sobre unas 50 conexiones | Confirmada, líneas corridas | `:319-326`; la base se crea en `:346-348` |
| D5 | Tres PFX, anillos de IA y ARCA, credencial federada y `prod-<cliente>` con aprobación | Confirmada, líneas corridas | PFX `:363-379`, anillos `:380-384`, credencial `:484-488`, environment `:512-519` |
| D6 | Un registry Basic compartido en el grupo de dev | Confirmada | `:82, 146, 257-259` |
| D7 | `EXTRA_SETTINGS_FILE` y `CUSTOM_DOMAIN` | Confirmada: ya existen | `:442-447` y `:261-278`; todo entra con un solo `--set-env-vars` sobre la Api (`:476`) |
| D8 | 4 shards de Playwright, 6 de Vitest y 3 de .NET: 13 máquinas, unos 25 a 30 minutos | Confirmada; la duración es una estimación | `deploy.yml:46-157`; «20 a 30 minutos» en `docs/deploy/README.md:76`, sin mediciones |
| D9 | El job `build` arma la imagen, el bundle y el paquete de 30 días, y llama a `publish-azure.yml` | Confirmada con una corrección | `deploy.yml:240-317`; a `publish-azure.yml` lo llama el job `deploy` (`:338-351`), sólo en `main` y sin ticket |
| D10 | Ningún job publica paquetes hoy | Confirmada | Ningún job tiene `packages: write` |
| D11 | `deploy-production.yml` valida destino, origen `main` y artefacto vigente | Confirmada | `deploy-production.yml:43-57` |
| D12 | `publish-azure.yml`: firewall temporal, bundle antes de la revisión, `Healthy`, comprobaciones y webhook | Confirmada | `publish-azure.yml:107-277`; actualiza sólo `--image` y el sufijo (`:188-191`) |
| D13 | `.github/workflows/AGENTS.md` evita expresamente las credenciales cruzadas entre repositorios | Equivocada | `AGENTS.md:15` habla de cachés y de que las pruebas sólo tienen un `GITHUB_TOKEN` de lectura; no dice nada de otros repositorios |
| D14 | Una instalación cuesta unos USD 35 a 60 por mes | Confirmada | `produccion-por-cliente.md:13`; presupuesto de 70 (`provision-azure.sh:100`) |

### Multitenant

| # | Afirmación | Veredicto | Evidencia |
| --- | --- | --- | --- |
| M1 | Un despliegue compartido con dos o más réplicas y un solo SPA para todos los subdominios | Confirmada como diseño | `architecture/backend.md:221`, `architecture/multitenancy.md:89`; todavía no está desplegado (la Etapa 10 está pendiente y su P1 fija una réplica mínima) |
| M2 | Una base con esquemas `platform`, `identity`, `tenant`, `public_site` y `engagement`, filtros y RLS forzado con `mt_app` | Confirmada | `RlsSql.cs:16`, `RuntimeRoleValidator.cs:38-40`; el RLS cubre `tenant`, `public_site` y `engagement` |
| M3 | Módulos en `Modules/<M>` con `IPersistenceModelContributor` | Confirmada | `rules/modulos.md:3, 14`; `IPersistenceModelContributor.cs:6` |
| M4 | `[FeatureGate]` con `platform.TenantFeatures` (`Plan`, `Manual`, `Trial`) antes de los permisos y 404 apagado | Confirmada; `modulos.md` tiene las líneas corridas | `rules/modulos-habilitados.md:10-28`; `Program.cs:89-90` |
| M5 | Permisos de organización estáticos y unión cerrada `OrganizationPermission` en el front | Confirmada | `Permissions.cs:67-97`, validados en `Role.cs:120`; `accesos-y-permisos.md:22`; no hay un catálogo ampliable |
| M6 | OpenIddict sin `introspect` ni `client_credentials` | Equivocada en `introspect` | El código registra `/connect/introspect` (`OpenIddictRegistration.cs:57`), aunque ningún cliente puede usarlo; lo de `client_credentials` es cierto y `backend.md:174-175` está desactualizado |
| M7 | Claims `access` (`business`, `consumer`, `platform`) y `tenant_id` | Confirmada | `TenantClaimTypes.cs:6-7`; `OpenIdPrincipalFactory.cs:112-135` |
| M8 | El multitenant no tiene hoy nada para código de una empresa | Confirmada | Sin extensiones ni menú dinámico; el menú del front es estático (`moduleComposition.ts:5-6`) |

### El sistema actual de la primera empresa (sección 2)

Contrastado contra el sistema actual, sin copiar nada de él:

- **Confirmado:**
  - back en .NET 10 y front en React;
  - unas dos decenas de pantallas en varias secciones del menú, unas cincuenta tablas propias y unos veinte permisos, uno
    por pantalla;
  - el ERP se lee con SQL de sólo lectura;
  - planillas de una carpeta compartida, con un chequeo de salud que se degrada sin tumbar la app;
  - espejos del ERP con su estado;
  - un enlace público con token, vencimiento y límite por IP;
  - exportaciones `.xlsx` de varias hojas.
- **Equivocado o de más:**
  - los espejos no guardan la duración de la sincronización;
  - no hay trabajos programados: todo corre a pedido, al leer o con un botón;
  - el PDF se arma en el navegador;
  - las importaciones leen una sola hoja;
  - los permisos no declaran inclusiones: salen de políticas que aceptan varios roles.
- **Queda para el plan de la empresa:** cómo llega la app, en Azure, al ERP y a las planillas de la red de la empresa. Hoy
  el sistema corre adentro de esa red.

### El servicio aparte (CE1-1, no elegido)

Queda registrado por si hace falta algún día, por ejemplo en el multitenant:

- **Costo:** el documento decía USD 0 a 4 por mes. Con los precios de la factura del 6/12 (vCPU activa USD 0,000024 por
  segundo, quieta 0,000003, y memoria 0,000003 por GiB y segundo), una réplica de 0,25 vCPU y 0,5 GiB siempre prendida cuesta
  USD 5,83 por mes si Azure la cobra quieta y USD 19,44 si la cobra activa todo el día; con 0,5 vCPU y 1 GiB, de USD 11,66 a
  38,88. Si se apaga sola, no corren sus trabajos por reloj. La misma cuenta da los USD 31 por mes de vCPU activa de la Api
  de hoy y los USD 27 de diferencia contra la tarifa quieta que se midieron el 6/12.
- **Ingreso:** como estaba propuesto no anda (filas B10, B16 y F12). Lo correcto sería que su servidor ingrese como cliente
  confidencial de la instalación (*Backend for Frontend*) y pida los permisos a `GET /api/me`, sin abrir CORS ni la
  introspección.
- **Multitenant:** tendría que sumar un cliente confidencial atado a una organización, un catálogo de permisos ampliable por
  organización (hoy `Role.cs:120` rechaza lo que no esté en `Permissions.All`) y el menú por `/api/me`.
