# ADR 0040: los módulos opcionales se prenden por instalación

## Estado

**Aceptada**, 2026-12-07, por el titular, con los ajustes de la revisión de ese día. Rige desde la Etapa 1 del
[plan de módulos por instalación](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#4-etapa-1--especificación-técnica-interruptor-uniforme-modulesmóduloenabled).
Enmienda el [ADR 0007](0007-whatsapp-como-modulo-opcional.md) y el [0036](0036-soporte-como-modulo-opcional.md) (cómo se
sacan las rutas) y precisa MO1-B del [0033](0033-motores-configurables-para-procesos.md).

## Contexto

Cada empresa tiene su instalación con la misma imagen y la misma cadena de migraciones
([producción por cliente](../plans/2026-11-27-produccion-por-cliente.md), PR3), y no todas contratan los mismos módulos.
Hoy un módulo se saca sólo borrando su código (`quitar-*.md`), cosa que sirve a un proyecto derivado pero no a una
instalación. WhatsApp y Soporte se apagan solos sin su configuración, pero igual registran sus servicios. IA y ARCA exigen
su anillo al arrancar (`ValidateOnStart`) aunque nadie los use.

Hay un detalle más: `AddControllers()` descubre todos los controllers del ensamblado de la Api. Si `Program.cs` no
compusiera un módulo, sus rutas seguirían ahí, sin servicios, y responderían 500.

## Decisión

1. **Un interruptor por módulo en la configuración del despliegue:** `Modules:<Módulo>:Enabled`, para `WhatsApp`,
   `BusinessForms`, `ArtificialIntelligence`, `Arca`, `Helpdesk`, `ExternalDatabases` y `Mcp`.
   - `Program.cs` compone el bloque `Add<Módulo>Application().Add<Módulo>Infrastructure(...).Add<Módulo>Api()` sólo con
     el interruptor en `true`.
   - Lo lee un único ayudante (`IsModuleEnabled`), que también usa la convención del punto 2: una sola fuente, sin un
     registro aparte.
   - **Valores por defecto:** `true` en los cinco módulos de hoy y `false` en los dos nuevos, que piden un anillo propio.
     Así una imagen nueva no le exige secretos a una instalación existente.
2. **Una convención del núcleo saca las rutas de lo apagado.** Vive en `Api/Hosting` y es un
   `IApplicationModelConvention`, la misma forma que `ConditionalWhatsAppRouteConvention` y
   `ConditionalHelpdeskRouteConvention`.
   - Quita los controllers de `ArquitecturaBase.Api.Modules.<Módulo>` de todo módulo apagado: sus rutas responden 404
     ProblemDetails y no están en el OpenAPI.
   - Las dos convenciones de hoy siguen para el caso «prendido sin configurar».
3. **Dos niveles que no se pisan:**
   - el despliegue fija qué módulos tiene la instalación;
   - dentro de un módulo prendido, el administrador configura y pausa sus funciones con sus permisos (MO1-B).
   - Ninguna pantalla prende un módulo apagado.
4. **Apagado, el módulo no aporta nada:** ni servicios, ni opciones con `ValidateOnStart`, ni handlers de Wolverine, jobs
   de Hangfire o `IHostedService`, ni permisos (`IPermissionCatalogSource`), ni token en `installedFeatures`, ni
   capacidades del asistente. Quedan los adaptadores neutros del núcleo (`Disabled*`, `Unavailable*`), que ya se
   registran con `TryAdd*`.
5. **La base no cambia:** el esquema y la cadena de migraciones son los mismos con el módulo prendido o apagado.

## Consecuencias

- **Tablas de un módulo apagado:** quedan vacías o con lo que tenían. Prenderlo después es cambiar la variable (y cargar
  su anillo si lo pide).
- **Permisos guardados:** las filas de `RolePermissions` se conservan. Sin su fuente en el catálogo no son permisos
  efectivos, y vuelven a valer al prender el módulo.
- **Mensajes pendientes:** los de Wolverine que un módulo dejó en la cola durable antes de apagarse quedan sin handler y
  se procesan al prenderlo. No se borran: el que apaga un módulo con trabajo pendiente lo hace a sabiendas (lo dice la
  [guía](../guides/modulos-por-instalacion.md)). El que vence con el módulo apagado se estaciona sin vencimiento, sin
  escrituras ni logs en reposo, y el arranque con el módulo prendido lo suelta: corre una vez. Si mientras conviven dos
  revisiones la vieja, con el módulo apagado, lo vuelve a estacionar, la nueva lo suelta otra vez hasta verlo procesado, y
  una falla pasajera al soltarlo se reintenta con `/health` en Degraded (enmienda del 2026-12-13, paso 15 de la revisión
  integral, AB-345).
- **El front se protege igual:** `ProtectedRoute` suma `feature` y muestra `NotFoundPage` si el módulo no está en
  `installedFeatures`. El menú y las menciones transversales (WhatsApp en Mi perfil y Usuarios) se esconden.
- **ARCA suma su token** `arca` en `installedFeatures`.
- **Tests:**
  - `DisabledModuleIntegrationTests` apaga los módulos de a uno y verifica que la app arranca sin su anillo, que sus
    rutas dan 404, que no figuran en el OpenAPI, sus permisos ni su token, y que no corren sus workers;
  - un caso combinado verifica WhatsApp apagado con Formularios, IA y ARCA prendidos.
- **`provision-azure.sh`** recibe `MODULES_<MÓDULO>_ENABLED` y no pide los secretos de lo apagado.
- **Retirada física:** las guías `quitar-*.md` siguen para proyectos derivados.

## Alternativas descartadas

- **Una imagen o una rama por combinación de módulos:** multiplica builds, migraciones y CI.
- **Esconder sólo el menú del front:** deja las rutas vivas y obliga a cargar anillos de lo que no se usa.
- **Un `IControllerFeatureProvider` con un registro que llena cada `Add<Módulo>Api`:** duplica la fuente de verdad y
  abre una segunda forma de sacar rutas al lado de las convenciones que ya existen.
- **Borrar las tablas o los mensajes al apagar:** apagar dejaría de ser reversible.
