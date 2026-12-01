# Arquitectura canónica del backend: MVC, servicios y persistencia especializada

**Estado:** vigente. **Alcance:** el backend de `ArquitecturaBase` (el front es un proyecto aparte; `ArquitecturaBaseMultitenant` queda fuera). Prevalece sobre descripciones anteriores con handlers o Minimal APIs de negocio. Reglas funcionales en [`docs/features/`](../features/), resumen en [AGENTS.md](../../AGENTS.md), motivos en los [ADR](../decisions/README.md) e índice compartido con el front en las [premisas](premisas-de-la-plantilla.md). Lo [pendiente](../plans/README.md) no se da por cumplido por estar escrito acá.

## Revisión y validación de cada cambio

Todo desarrollo sigue la [rutina compartida](../guides/validar-un-cambio.md): parte de un patrón existente, justifica lo nuevo, revisa responsabilidades y dependencias y valida el comportamiento. La entrega separa garantías automáticas, revisión y pendientes. Nunca se debilita una regla para que pase la implementación.

## Recorrido obligatorio de un caso de uso HTTP

```text
Cliente
  → Controller MVC (Api)
  → interfaz de servicio (Application/Interfaces/Services)
  → servicio de aplicación (Application/Services/<Área>)
  → interfaz de repositorio, lector o integración (Application/Interfaces)
  → implementación (Infrastructure)
  → ApplicationDbContext, Identity, SMTP u otro proveedor
```

El controller traduce HTTP al pedido del servicio, y el resultado a HTTP. El servicio coordina. El repositorio escribe o recupera un agregado; el lector resuelve consultas (proyecciones, filtros, paginado). Se puede separar lectura y escritura **sin** comandos, handlers, bus ni `IRepository<T>` genérico. Un servicio agrupa una responsabilidad coherente: no hay un servicio por endpoint ni un repositorio artificial por clase.

## Proyectos y dependencias

| Proyecto | Contiene | Puede depender de |
|---|---|---|
| `Domain` | entidades, value objects, reglas y errores; sin eventos de dominio ([ADR 0003](../decisions/0003-sin-eventos-de-dominio.md)) | BCL |
| `Application` | interfaces de los casos de uso, servicios, modelos, validación y configuración funcional | `Domain`, abstracciones de Microsoft y FluentValidation |
| `Infrastructure` | EF Core, `ApplicationDbContext`, repositorios, lectores, Identity, OpenIddict, correo, clientes externos y workers | `Application`, `Domain` |
| `Api` | controllers, contratos HTTP, autorización, cookies, redirecciones, errores y host | `Application`; `Infrastructure` solo desde la raíz de composición |
| `AppHost` | orquestación de Aspire | `Api` |
| `ServiceDefaults` | configuración técnica compartida de Aspire | ninguna capa de negocio |

No hay proyectos `Interfaces` ni `Repositories`: son carpetas. `Domain` no conoce otras capas, `Application` no conoce `Infrastructure` ni `Api`, e `Infrastructure` no conoce `Api`. Dónde va cada pieza: la tabla de [AGENTS.md](../../AGENTS.md#dónde-va-cada-cosa) y el [mapa de instrucciones](mapa-de-instrucciones.md), con Roles como área de referencia ([ADR 0004](../decisions/0004-roles-como-area-de-referencia.md)). Hay un contrato de servicio por punto de entrada, y no hace falta crear carpetas vacías.

## Reglas de ubicación y acceso

1. **Api:** cada ruta de negocio es una acción MVC que recibe servicios por interfaz; nunca `ApplicationDbContext`, `UserManager`, `RoleManager`, `IQueryable`, repositorios ni lectores. Son de Api el binding, la autorización HTTP, `Challenge`, cookies, redirecciones, el cuerpo crudo de un webhook y la conversión de `Result` a HTTP.
2. **Application:** coordina reglas, validadores, transacciones, persistencia y puertos, sin EF Core, Npgsql, `HttpContext`, `IActionResult` ni entidades de Identity. Sus contratos no exponen `IQueryable`, `ApplicationUser` ni `ApplicationRole`.
3. **Domain:** el modelo puro, con `IAuditable` e `ISoftDeletable`. Los contratos de persistencia van en Application.
4. **Infrastructure:** el EF de negocio va detrás de repositorios o lectores. `SignInService` (bloqueo, cookie, cierre de sesiones) usa Identity y OpenIddict sin consultas de negocio; las cuentas van por `IUserReader` e `IUserRepository`. `PermissionService` lee por `IPermissionReader`, sin Identity ni OpenIddict. Solo usan el contexto directo `UnitOfWork`, migraciones, seeders, health checks, interceptores y los stores de Identity, OpenIddict y Data Protection. Un contrato que solo usa Infrastructure puede quedar privado ahí.
5. **DI:** cada capa registra lo suyo y `Program.cs` compone, con un bloque por [módulo](#módulos-opcionales). Lifetimes compatibles con `DbContext` (normalmente scoped), sin service locator en la lógica de negocio.
6. **Servicios de fondo:** un worker de Infrastructure maneja programación, scopes y proveedores, e invoca un servicio de Application. Una operación EF de negocio sin caso de uso (una retención) va en un repositorio especializado, con el scheduler en Infrastructure. Lo que un servicio necesita correr en un scope nuevo lo pide por un puerto que implementa Infrastructure.

## Módulos opcionales

Un módulo que un proyecto derivado puede quitar ([ADR 0007](../decisions/0007-whatsapp-como-modulo-opcional.md); quitar [WhatsApp](../guides/quitar-whatsapp.md), [IA](../guides/quitar-ia.md), [Formularios](../guides/quitar-formularios.md), [ARCA](../guides/quitar-arca.md) o [Soporte](../guides/quitar-soporte.md)) vive en `Modules/<Módulo>` de los mismos proyectos, con namespace `ArquitecturaBase.<Capa>.Modules.<Módulo>.…`, y cumple las mismas reglas que el núcleo: los tests comparan el namespace canónico (`ModuleNamespaces.Canonical`). Los módulos son `WhatsApp`, `BusinessForms`, `ArtificialIntelligence`, `Arca` y `Helpdesk`, que es [Soporte](../features/soporte.md): no se llama `Support` porque los tests usan ese nombre para sus ayudantes.

- **Frontera:** el núcleo no nombra un módulo, ni un módulo a otro, ni en el IL ni en el fuente (`using`, `cref`, `nameof`, constantes, `global using`); solo `Program.cs` los compone. `ApplicationDbContext` no expone entidades de módulos: usan `dbContext.Set<T>()`. Lo verifica `ModuleBoundaryTests`, sin excepciones, sobre el fuente (no sobre lo que EF genera en las migraciones).
- **Composición:** una clase `public static` `<M><Capa>Registration` por capa con tipos (salvo Domain), en la raíz del módulo, con `Add<M><Capa>(this IServiceCollection)` que devuelve la colección. `Program.cs` las llama en un bloque propio, después del núcleo. Cada una registra todo lo del módulo, incluidos sus validadores (`AddApplication` excluye `Application.Modules.*`), rate limits, convenciones de MVC, repositorios y lectores (no `PersistenceRegistration`). Opciones y convenciones usan `Configure`, así el orden no cambia el resultado (`ModuleBoundaryTests`).
- **Migraciones:** van en la cadena única, porque hay un solo `ApplicationDbContext`. Nombran las entidades con cadenas: compilan sin el módulo y no se borran al quitarlo. Quitar un módulo genera su propia migración, que borra sus tablas; sin ella falla `MigrationsTests.Model_has_no_pending_changes` y en Development la Api no arranca.
- **Puertos:** interfaz en `Application/Interfaces/Channels`, versión del núcleo (si hay) en `Application/Channels`, adaptador en `Modules/<M>/Channels`, fuera de `Services`. Tres formas:
  - **uno solo** (`IPhoneChannel`): el núcleo registra el apagado (`DisabledPhoneChannel`) con `TryAdd` y el módulo lo reemplaza con `Replace`;
  - **uno por canal** (`IInvitationChannel`, `IInvitationDeliveryStatusSource`): todos con `TryAddEnumerable`; el núcleo trae el correo (`EmailInvitationChannel`) y su fuente de estado, que da la cola (`EmailInvitationDeliveryStatusSource`, N5). Se elige por canal; dos del mismo canal son un error de registro;
  - **todos avisados** (`IPhoneLinkParticipant`): cada módulo suma el suyo con `TryAddEnumerable` y el núcleo no trae ninguno; `PhoneNumberLinker` los llama en orden de registro y toma sus locks antes que el de la cuenta.

  Registrar dos veces no duplica; en las dos primeras formas, el orden no cambia el resultado. Sin el módulo, el núcleo funciona con lo suyo ([identidad.md](../features/identidad.md), [administracion.md](../features/administracion.md)).
- **Otros puertos:** `IClientCapabilitySource` publica las capacidades instaladas fuera del valor cacheado de ajustes; una colección vacía es válida y un identificador vacío o repetido es un error de composición. `IAssistantCapabilitySource` (`Interfaces/Channels`) aporta lecturas o propuestas con Id/versión, permisos explícitos de Actor/Subject, esquemas, DTO y codec cerrados y presupuesto. `IAssistantCapabilityExecutor` (`Interfaces/Integrations/Assistant`) crea un scope por capacidad. Las fuentes no guardan ni producen efectos; el motor único de IA llama al transporte y el módulo dueño valida y ejecuta las propuestas ([ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md), [IA](../features/inteligencia-artificial.md)).
- **Permisos:** `IPermissionService` sólo consulta permisos efectivos, y las capacidades lo pueden recibir. Los lee de la base sin caché, con una consulta por persona y por pedido (`IPermissionReader.ListPermissionsForUserAsync`, con el contexto del pedido: adentro de un límite, en su conexión y su transacción) que se memoriza en ese scope ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)). `IPermissionCatalog` compone `Permissions.All` con las `IPermissionCatalogSource` de los módulos; roles, `RoleSeeder` y `PermissionService` usan ese catálogo, así un módulo quitado no conserva permisos efectivos. Los permisos efectivos son los del catálogo más lo que incluyen (`IPermissionCatalog.Effective`, con lo que declara cada `Includes` de Domain), en `PermissionService` y en `PermissionDelegationGuard` ([administración](../features/administracion.md)). Un código duplicado, o una inclusión que no es de su fuente, no está en el catálogo o no tiene su mismo prefijo (todo lo que va antes del último punto), falla al componer, y los textos salen en la cultura del pedido ([ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md), [receta](../guides/permiso-nuevo.md)).
- **Ubicación:** errores en la raíz de `Domain/Modules/<M>/` (el módulo es el área), con sus textos en el `Errors.resx` del núcleo bajo el prefijo del módulo; helpers en `Application/Modules/<M>/Services`. Quitar el módulo borra esos textos: `ErrorCodeTests` exige que cada clave tenga un código declarado en Domain.
- **Tests** ([ADR 0013](../decisions/0013-composicion-de-modulos-en-tests.md)): los aportes viven en `tests/<Proyecto>/Modules/<M>` y se componen con `IApiTestModule`, `IModuleArchitectureContribution` y `tests/Shared/ModuleApplicationRegistration.cs`. El arnés del núcleo no nombra módulos ni usa `partial void`. Un test del núcleo pasa con y sin módulos. La reflexión se limita a los tests.

## Borde HTTP

Rige para las rutas de negocio. Un controller con protocolo propio (OpenIddict, redirección a un proveedor externo, webhook de un módulo) lleva `[OwnProtocol]`: queda fuera de la convención de OpenAPI y declara a mano sus respuestas.

1. **Entrada ([ADR 0002](../decisions/0002-contratos-http.md)):** cada parámetro de body o query, también el body que infiere `[ApiController]`, es un contrato de `Api/Contracts/<Área>` (`*HttpRequest` o `*Query`) o un valor simple (primitivo, enum, `string`, `Guid`, fecha u hora, o su nulable); una colección en la query necesita contrato; ruta, header y servicios quedan fuera (`ControllerInputContractTests`). El mapeo es a mano. Las respuestas serializan los `*Response` de Application: renombrar una propiedad cambia el contrato. Un contrato con correo, número, código, token o datos del perfil sobrescribe `ToString()`: lo que registra MVC de los argumentos lo decide el contrato. `ControllerInputContractTests` lo exige por el nombre de la propiedad: termina en `Email`, `Phone`, `Code`, `Token`, `ApiKey` o `DisplayName`, o es `Number`. Un modelo de Application con datos privados también oculta el suyo, para cualquier log o excepción. En los records neutros de `Models/StructuredData` y `Models/Assistant` lo exige `NeutralModelRedactionTests` para un texto, un valor abierto o un record anidado que los imprime, salvo las excepciones justificadas de su lista.
2. **Autorización:** `[HasPermission(Permissions.<Área>.<Acción>)]`; si alcanza cualquiera de varios permisos, `[HasAnyPermission(Permissions.X, Permissions.Y)]`. Cada alternativa existe en el catálogo; un atributo OR pide cualquiera y varios atributos se cumplen todos (AND). Se usa el mismo proveedor/handler y `IPermissionService`; nunca `[Authorize(Roles = …)]` ni `[Authorize(Policy = …)]` a mano (`PermissionAuthorizationTests`). Sin sesión, 401; sin permiso, 403. Un `[Authorize]` sin permiso solo pide sesión.
3. **Resultado** (`ControllerResultExtensions`): `ToActionResult` (200, o 204 sin valor), `ToAcceptedResult` (202, nunca con `Location`) y `ToCreatedResult(this, nameof(Get), id => new { id })` (201 con `Location`; la acción nombrada tiene que existir en el controller). Nada de `Accepted(...)`, `StatusCode(202)` ni `IsSuccess ? … : …` a mano. El error sale siempre de `ProblemDetailsMapper.FromError(error, factory, httpContext)` con el `ProblemDetailsFactory` de MVC (`ProblemDetailsMapperTests`), que deja el `title` traducido del `ErrorType` y el `code`. `ErrorType.Gone` da el 410 de un resultado durable vencido (`[ProducesProblem(410)]`, `Title.Gone`).
4. **ProblemDetails y JSON:** el `traceId` sale solo de `ProblemDetailsMapper.AddTraceId`, y se rastrea en los logs: fuera de Development y Testing la consola escribe JSON con los scopes del pedido (`TraceId`, `RequestPath` y, con sesión, `UserId`), también en el log del 500 (N10, [despliegue](../guides/despliegue.md#logs-trazas-y-alertas)). Las opciones JSON de MVC y de `Http.Json` salen de un único `ConfigureJson`, donde va todo conversor nuevo (`JsonOptionsTests`). El 400 `Request.Invalid` (cuerpo ilegible o parámetro inconvertible) no trae `errors`, para no mostrar la forma interna del modelo; los `errors` por campo salen solo de los validadores.
5. **OpenAPI:** cada acción declara su éxito con `[ProducesResponseType<T>(status)]` o `[ProducesResponseType(StatusCodes.Status204NoContent)]`. `ProblemResponsesConvention` declara los errores según la firma: 500 siempre; 400 con body o query; 401 si pide sesión sin `[AllowAnonymous]`; 403 si además pide permiso; 404 con un parámetro como `{id}`; 429 con `[EnableRateLimiting]` sin un `[DisableRateLimiting]` más cercano. Lo demás va con `[ProducesProblem(status)]`, solo si el servicio de verdad lo responde. `OpenApiTests` falla si una operación de `/api` no declara un 2xx con esquema (salvo un 204 o un 202 de su lista) o el 500, o si declara un error que no es ProblemDetails.

## Errores del framework, pipeline y JSON

- Los errores del framework (ruta inexistente, 405, 401/403) salen como ProblemDetails (`ProblemDetailsMapper.CompleteFrameworkProblem` y `UseStatusCodePages`), con códigos de `ApiErrorCodes`: `Http.*`, `General.Unexpected` para los 5xx y `Request.Invalid` para los demás 4xx. El 429 lo arma `RateLimitingExtensions`, con `Retry-After` y `retryAfter` de al menos un segundo, aun cuando el limitador de concurrencia no aporta metadata de espera. La marca interna `retryable` no se copia desde Metadata a ProblemDetails; `retryAfter` sigue siendo público.
- Todo middleware que pueda cortar con un error va después de `UseStatusCodePages`, o su respuesta sale vacía. `UseAuthentication` y `UseAuthorization` se declaran explícitos, y `UseRateLimiter` va entre los dos, para particionar por operador autenticado; las políticas por IP cubren lo anónimo, con una IPv6 agrupada por su /64 (`AddressPartition`, en `Application/Common/RateLimiting`, N20), que usan también el tope de códigos por dirección de WhatsApp y el de los códigos por correo (N7, que guarda la dirección agrupada con cada código por correo y cuenta en la base). Antes de `UseAuthentication`, que ya consulta la base, van los límites de todos los pedidos (`UseGlobalRequestLimits`, N6): una ventana por IP para las rutas anónimas sin política propia y un tope de pedidos a la vez que no cuenta `/health` ni `/alive`. Kestrel acepta cuerpos de hasta 1 MiB, salvo en la ruta que declara el suyo con `[RequestSizeLimit]` ([despliegue](../guides/despliegue.md#límites-de-pedidos)).
- Los enums viajan por nombre (`JsonStringEnumConverter`), nunca por número.

## Validación, guardado y errores

- **Validación:** FluentValidation valida **antes** de cualquier cambio; un pedido inválido no abre transacción. Servicios y helpers reciben un solo `IRequestValidator` (scoped), que resuelve los `IValidator<T>` del tipo **estático** del pedido: pasado como tipo base u `object`, no valida nada. Cada regla dice un texto del proyecto, de `ValidationMessages` o del `<Entidad>Errors` de su área, también en los módulos: con un `WithMessage(_ => …)`, que lo lee en el idioma de cada pedido, o con un helper de `ValidationRules`. Sin él respondería con el de FluentValidation, en español de España y con el nombre de la propiedad en inglés (`ValidationMessageTests` lo impide).
- **Declaración:** los errores van en clases `public static` `<Entidad>Errors` en `Domain/<Área>/` (no en `Common`, `Results` ni `ValueObjects`), aunque solo los use Application. El prefijo del código no tiene que coincidir con la carpeta y no cambia si la clase se muda.
- **Quién arma un `Error`:** fuera de Domain, nadie usa las fábricas (`Failure`, `Validation`, `Unauthorized`, `Forbidden`, `NotFound`, `Conflict`, `TooManyRequests`), el constructor ni un `with`. De `ValidationError`, el constructor de mensajes por campo se usa solo en `RequestValidator`, `FieldErrors` y `ExternalLoginController`, y el de código, descripción y mensajes, solo en `FieldErrors`; nunca un `with` (`ErrorDeclarationTests`).
- **Log de la operación:** un método público de servicio que devuelve `Result` envuelve todo su cuerpo en `OperationLog.RunAsync(logger, "Operación", () => …)`: "Handling" antes, "Handled" o "failed with {ErrorCode}" (`Warning`) después, nunca el pedido. No atrapa excepciones. Un punto de entrada sin `Result` (el webhook de WhatsApp) usa `OperationLog.Handling` y `Handled`. Un sondeo que corre cada segundo (el claim y la reconciliación del asistente de IA) no lo usa: sin trabajo no escribe, y su falla la registra en `Warning` quien sondea. Nadie más declara esos textos (`OperationLoggingTests`).

## Una sola forma de guardar

`IUnitOfWork.ExecuteInTransactionAsync(trabajo, CommitPolicy, ct)` es la única forma de guardar: una vez por método público de un servicio que escribe ([ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md)). El ejemplo a copiar es `RoleService.UpdateAsync` con su `UpdateCoreAsync`.

1. **Antes:** `ThrowIfNull`, el log de inicio y el validador.
2. **Un solo límite:** `OnSuccess`, u `OnAnyResult` si también hay que guardar al devolver error, con un comentario que diga qué queda registrado.
3. **Adentro, en orden:** locks, lecturas de lo que se modifica, reglas, escrituras y los efectos marcados en la fila (encolar, `MarkSent`). Los locks: `login-code:` del correo y del número (dos llamadas) → participantes del número → `login-link:` o `user-invitation:` → la fila de la cuenta (`IUserRepository.LockAsync`) → los roles que se asignan (`FOR KEY SHARE`) → `users:admins`, solo si se va un administrador activo. Una excepción: el alta de una cuenta toma `user-invitation:` al final, al encolar la invitación, después de la fila de la cuenta que restaura y de los roles. No se traba porque la cuenta es nueva, o está borrada hasta que el alta confirme, y quien más toma ese lock (el reenvío y el aviso de entrega) no espera la fila: el reenvío de una cuenta borrada responde `NotFound` sin escribir.
4. **Después y solo si se confirmó:** invalidar caché, la cookie (`ISignInService.SignInAsync` lanza dentro de un límite), `Notify` y el log de resultado. Quien abre el límite no lo envuelve en try/catch. Solo lo atrapan quienes corren el límite de otro como unidad: el reintento único ante un 23505, en un scope nuevo, y los hosts en segundo plano.
5. **Helpers** ([sufijos](#convención-de-sufijos-de-los-helpers)): nunca reciben `IUnitOfWork` ni guardan. Un servicio no llama al método de escritura de otro: anidar lanza.

La única excepción, que no se copia, es un servicio sin límite que llama al punto de entrada que lo abre, porque esa es la unidad que se reintenta: el webhook de WhatsApp ([whatsapp.md](../features/whatsapp.md)).

`TransactionBoundaryTests` (IL) fija que solo un punto de entrada (clase de `Application/Services` con contrato en `Interfaces/Services`) recibe `IUnitOfWork` y abre el límite, salvo `DatabaseSeeder`; que solo `PersistenceRegistration` nombra `UnitOfWork` y solo `UnitOfWork` guarda; que el SQL y las claves de los locks viven en un solo lugar; que `IUnitOfWork` tiene un solo método; y que el núcleo no usa `ExecuteUpdate`/`ExecuteDelete` (un módulo declara los suyos en `IModuleArchitectureContribution.BulkUpdateOwners`). También cuenta los `ExecuteInTransactionAsync` del recorrido de cada método público de quien abre el límite, con los métodos propios que llama, sus lambdas y sus máquinas `async`: a lo sumo uno, y uno dentro del trabajo de otro también suma. No verifica que cada escritura abra un límite ni ve uno repetido en un bucle: eso lo cubren las escrituras que exigen la transacción y la revisión.

### Locks

- Un repositorio pone en fila las operaciones sobre un recurso con `pg_advisory_xact_lock` (clave de `AdvisoryLockKeys`) o con el lock de la fila, dentro de la transacción; sin ella lanza `InvalidOperationException`, también con cero claves. La fila va con `FOR UPDATE` si quien la toma puede cambiar una columna con índice único (el correo o el número de una cuenta): ese `UPDATE` choca con el `FOR KEY SHARE` de quien inserta una fila que la referencia, y con `FOR NO KEY UPDATE` de entrada los dos se trababan. Si no, alcanza `FOR NO KEY UPDATE`.
- Solo `ExecuteInTransactionAsync` abre la transacción, en READ COMMITTED y sin subir el aislamiento. No hay `EnableRetryOnFailure` (si se activa, por ejemplo con `AddNpgsqlDbContext` de Aspire, `BeginTransactionAsync` lanza) ni estrategia de ejecución, porque el trabajo encola mensajes y no se puede repetir.
- Las claves del núcleo están solo en `AdvisoryLockKeys` (`login-code:`, `login-link:`, `user-invitation:`, `external-login:`, `users:admins`, `seed:database`, `delivery:`, `delivery-retention:` e `identity-retention:`, que toma solo la retención de los datos del ingreso, sin esperar: la copia que lo encuentra tomado termina su corrida); las de un módulo, en las suyas. El texto es el lock: cambiarlo deja de poner en fila a quien use el viejo. Un prefijo nuevo va también en `LockKeyPrefixes` de `TransactionBoundaryTests` (el de un módulo, en `IModuleArchitectureContribution.LockPrefixes`).
- En una llamada, las claves se toman ordenadas y sin repetir (`AdvisoryLockExtensions`); entre llamadas rige el orden de la regla 3: `users:admins` último ([administracion.md](../features/administracion.md)) y los participantes antes que la cuenta ([whatsapp.md](../features/whatsapp.md)). Cada módulo documenta sus locks.

### Identity y escrituras que exigen la transacción

- `UserManager` y `RoleManager` autoguardan (no se toca `AutoSaveChanges`) dentro de la transacción, con un savepoint por guardado: un 23505 traducido se puede atrapar; un error de SQL crudo (55P03, 40P01), nunca.
- Las escrituras de `IUserRepository`, `IRoleRepository` e `ISignInService` lanzan `InvalidOperationException` fuera de un límite, también en un test. Los roles se escriben solo por `IRoleRepository`.
- Quedan fuera a propósito la retención de WhatsApp, `ConnectService.RevokeAuthorizationAsync`, las migraciones, el servidor OpenIddict y Data Protection.

### El seed de arranque

`SeedExtensions.SeedDatabaseAsync` usa `DatabaseSeeder` en un scope propio: un límite `OnSuccess` con el lock `seed:database` que corre roles, ajustes y OpenIddict, y después los `IDatabaseSeedParticipant` de los módulos (con `TryAddEnumerable`; no abren límite, no guardan ni llaman a proveedores). Los errores son excepciones: `UnitOfWork` deshace, vacía el tracker y relanza. Dos réplicas siembran una después de otra. Nada del seed llama a `SaveChanges`, y los managers de OpenIddict no abren transacción propia (`DatabaseSeederTests`).

### Robustez proporcional al efecto

La regla está en AGENTS.md ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)): la configuración interna (borradores, catálogos, reglas, diseños, ajustes, y también las cuentas, los roles y el perfil, N2) usa este patrón con revisión y 409; lo durable se reserva para efectos externos, mensajes a personas y efectos que dispara una regla. Si un plan pide más para algo interno, prevalece esta regla salvo que el cambio justifique el riesgo. `RevisionContractTests` exige `expectedRevision` en la edición de usuarios, roles, perfil y configuración.

### Reglas de negocio en Configuración (2026-11-22)

Una regla de negocio que un administrador querría ajustar en su instalación (un tope, un plazo, un cupo, una espera o un
valor por defecto) no queda fija en el código ni en `appsettings`: va a la configuración de su dueño, con su valor por
defecto, su mínimo y su máximo. El núcleo no nombra los módulos, así que cada módulo la guarda en la suya. Quedan en el
código lo que fija un proveedor o una norma (Meta, ARCA, OpenAI, el correo) y lo técnico (leases, lotes, polling,
timeouts, reintentos, presupuestos de bytes o del motor, topes de capacidad); quedan en `appsettings` los límites de
seguridad, costo o abuso (el código de ingreso, los cupos de códigos, los rate limits), y un valor de ahí puede ser el
techo de lo configurable (los días de Inicio de la IA).

- Se guarda como la configuración interna: una fila con revisión, lock y 409 ([robustez](#robustez-proporcional-al-efecto)).
- Se lee de la base en cada uso o en cada corrida, no al arrancar.
- Sin fila, o guardada antes del cambio, vale el valor por defecto; también lo que escriba la versión anterior mientras
  conviven.
- Un texto que nombra el número lo recibe como parámetro.
- La política de privacidad es un sitio aparte: la (i) de cada plazo de retención avisa que tiene que prometer el mismo
  valor (P1-A).
- Lo que todavía queda por decidir está en el [plan de reglas a Configuración](../plans/2026-11-22-reglas-a-configuracion.md).

## Caché compartido en Redis

Redis directo es el único caché de datos ([ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md)). `Program.cs` llama a `AddRedisCaching` (un `IConnectionMultiplexer` por proceso) y `AddInfrastructure` registra el adaptador. Application y Domain no conocen el cliente. Una lectura nueva sigue [agregar-cache.md](../guides/agregar-cache.md).

- **Fábricas:** `RedisCache.GetOrCreateInOwnScopeAsync` es la única forma de llenar Redis; no hay `Set` público. La fábrica lee en su propio scope, para no cachear algo sin confirmar (por eso `SystemSettingsReader` se puede llamar dentro de un límite). Su estado lleva identificadores o filtros, nunca servicios, contextos ni entidades seguidas, y respeta el token. Una fábrica por fila o por pedido puede agotar el pool: definí cachés por lectura útil, con TTL.
- **Permisos:** no se cachean desde el 2026-11-16 ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)); se leen de la base en cada pedido ([identidad.md](../features/identidad.md)).
- **Ajustes:** claves y TTL en [administracion.md](../features/administracion.md). El seed descarta los ajustes después de confirmar; sin Redis, sigue. Redis puede estar caliente al reiniciar la Api.
- **Concurrencia:** un miss toma una lease con token y vencimiento y vuelve a leer antes de la fábrica; solo publica o libera quien tiene el token. El descarte borra dato y lease, así un llenado anterior no queda cacheado. Como la lease vence, la fábrica puede repetirse y solo lee. Dato y lease comparten hash tag (Redis Cluster). Las leases no reemplazan los locks de PostgreSQL.
- **Límites:** espera y fábrica de 30 s, lease de 15 s, reintento cada 25 ms, comandos y conexión de 3 s. Un resultado de más de 1 MiB no se guarda. Las opciones se ajustan en `Caching`.
- **Disponibilidad:** sin Redis la app sigue (N9, [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)): su chequeo (`StackExchange.Redis`, en `/health` y no en `/alive`) queda en Degraded, que responde 200; los ajustes se leen de la base sin cachear (`RedisCache.IsUnavailable`: sin conexión, un comando vencido, un error del servidor o la espera del llenado; el adaptador convierte en `TimeoutException` toda cancelación que no pidió quien llama, como la de un comando que el cliente suelta con un socket colgado, y en `RedisConnectionException` la excepción del pipe con que el cliente puede fallarlo en vez de cancelarlo), con un Warning por proceso y por minuto, y el seed termina igual. Lo que necesita Redis para su efecto falla: el envío de WhatsApp (su lease por destinatario) y la consulta cacheada de ARCA. Si el descarte falla después del commit, la escritura quedó y la respuesta es 500: no se repite la transacción. Lo prueba `RedisFailureTests`, con Redis caído y con Redis pausado.
- **Despliegue:** fuera de Aspire, `ConnectionStrings__cache` es obligatorio. `Caching__KeyPrefix` separa instalación y ambiente, coincide entre réplicas y es obligatorio: sólo Development y Testing lo derivan de aplicación, ambiente y base, que no distingue dos servidores con bases del mismo nombre. Producción: red privada y TLS ([despliegue](../guides/despliegue.md)).
- **Pruebas:** `CacheBoundaryTests` prohíbe un cliente o una escritura fuera del adaptador, y también `AddMemoryCache`, `AddDistributedMemoryCache` y `AddHybridCache`. Las métricas no registran claves ni datos personales. La memoización de recursos embebidos, las colas y el rate limiter tienen reglas propias.

## Colas transaccionales

El correo y las colas de acceso de los módulos encolan contenido cifrado en `QueuedDeliveries`, en la transacción del caso de uso ([ADR 0015](../decisions/0015-colas-transaccionales-cifradas.md)). `TryEnqueue` exige el límite y no guarda ni llama al proveedor. La fila se ve después del commit: un rollback deshace el envío y un reinicio conserva los pendientes.

- **Capacidad:** `Email:QueueCapacity` o `<M>:QueueCapacity`, de 1 a 10.000 (100 por defecto), contada bajo el lock `delivery:<canal>`. Cuenta todo lo pendiente, también lo que espera su reintento (`AvailableAtUtc`). `false` significa sin capacidad, contenido vencido o módulo apagado; encolar no confirma la entrega. Insertar nunca espera a SMTP ni a Meta.
- **Cifrado y vencimiento:** Data Protection con un propósito por canal y tipo; nada legible en la tabla, en logs ni en `ToString()`. El correo de un código vence en la cola cuando se puede pedir otro (`LoginCode:ResendCooldownSeconds`, N5; sin esa espera, con el código), así ningún reintento del viejo sale después del nuevo; el de WhatsApp conserva el del código, y el resto vence a un día (`QueuedDelivery.DefaultLifetime`). Al reservar se borran los vencidos bajo `delivery-retention:expired`, antes del lock del canal; el consumidor de correo también limpia lo de un módulo apagado. Al completar, se borra el contenido.
- **Réplicas y caídas:** `IDeliveryQueueService` confirma la reserva antes de llamar al proveedor, sin transacción abierta. Una fila reservada no se reintenta: queda incierta y se borra al vencer. Las excepciones son la que el worker devuelve porque la Api se apagaba antes de llamar al proveedor (mientras esperaba su turno, el reintento que la cola ya iba a hacer o, en el correo, antes de que saliera el cuerpo: `ReleaseAsync`, 2026-11-13): vuelve a su lugar para otra copia, que empieza de cero sus intentos; y la del correo que falló antes del cuerpo (`RetryLaterAsync`, abajo). Lo que una copia no puede leer (no lo descifra o su versión no conoce el contenido) tampoco se borra: vuelve a la cola con una espera de 30 s (`AvailableAtUtc`) hasta diez veces, y a la lectura fallida siguiente se borra; la reserva toma sólo los tipos que la copia conoce (N27 y H25, 2026-11-14). Mientras conviven versiones, lo que espera puede salir después de algo posterior, y una fila de un tipo que ninguna copia conoce ocupa capacidad hasta vencer. Completar y devolver usan un token propio, no el del apagado. No hay entrega exactamente una vez.
- **Correo (N5 y N8, 2026-11-16):** un intento por reserva, sin esperas en memoria. Lo que el servidor no tomó por algo que puede pasar (la conexión, las credenciales, también un 530 a MAIL FROM, o un 4xx, también después del punto final, que dice que no lo tomó, RFC 5321) vuelve a pendiente con una espera en `AvailableAtUtc` que se duplica en cada intento (lo que la fila lleva esperando, de `Email:RetryDelaySeconds`, de 1 a 300, a 15 minutos), sin contar como lectura fallida; si el próximo intento caería después del vencimiento, se completa como vencido; si devolverlo falla, no se informa como vencido: queda reservado, como lo deja una caída, con un log. Un 5xx no se reintenta, y un corte o el plazo vencido mientras salía el cuerpo queda incierto y no se repite. El envío tiene un plazo propio de 12 s desde que conecta, y lo que sigue (anotar el resultado y completar la fila, o devolverla a esperar) comparte un token de 10 s: los dos caben en los 25 s del apagado, que frena los workers a la vez (`HostOptions.ServicesStopConcurrently`). El token del apagado sólo corta antes del cuerpo: ahí el worker lo devuelve (`GiveBackCurrent`). Una invitación lleva su cuenta y su id (`EmailMessage.Invitation`): salió guarda el Message-ID (`Sent`), venció o la rechazaron queda fallida y la cortada, sin confirmar (`IEmailDeliveryService`); sin noticias, es `Pending` mientras su fila puede vivir (un día desde que se guardó, `QueuedDelivery.DefaultLifetime`) y después `Uncertain`, porque ninguna copia la tomó a tiempo o una reserva abandonada a mitad del envío pudo haber salido. Cada correo lleva un id para los logs, también el que la cola llena no toma (O3); `/health` suma `email`, Degraded y no Unhealthy, enseguida con un 535 y a las tres fallas seguidas con la conexión, un 4xx o el remitente rechazado (un 5xx a MAIL FROM, como el cupo diario de Gmail, que no se reintenta; los topes diarios que dejan los códigos y las invitaciones por debajo de ese cupo, N7, están en [despliegue](../guides/despliegue.md#cupo-del-correo)); y `ArquitecturaBase.Email`, creado con `IMeterFactory`, cuenta `email.outcomes` por resultado (`sent`, `retry`, `returned`, `uncertain`, `rejected`, `expired`).
- **Sobrecarga:** si el mensaje acompaña al caso de uso, se confirma sin enviar (sin `MarkSent` o con `MarkSendFailed`). Si el caso de uso es solo la orientación de acceso, se lanza y se revierte.
- **Piezas:** `DurableMessageStore` inserta; Delivery reserva y completa con `IUnitOfWork`. Los codecs de un módulo quedan en su carpeta. Las colas con `Channel` solo existen en pruebas de transporte.

Las claves de Data Protection se cifran antes de guardarse ([ADR 0016](../decisions/0016-proteccion-de-claves-data-protection.md)): con DPAPI en Development sobre Windows y, fuera de eso y de Testing, con un PFX externo obligatorio ([despliegue](../guides/despliegue.md#data-protection)).

## Convención de sufijos de los helpers

Un helper es una pieza interna de un área (`Application/Services/<Área>` o `Application/Modules/<M>/Services`) que no implementa un contrato de `Interfaces/Services`. Se registra por su tipo concreto (`services.AddScoped<UserGuard>()`), es `internal sealed` y termina en uno de estos sufijos:

| Sufijo | Para qué |
|---|---|
| `Policy` | decide |
| `Guard` | protege una regla |
| `Issuer` | emite |
| `Verifier` | verifica |
| `Linker` | vincula |
| `Revoker` | revoca |
| `Recorder` | registra |

No se usan `Operations` ni `Change`, ni helpers en la raíz de `Services` o del módulo. No son helpers los adaptadores de puertos, los validadores, `RequestValidator`, las opciones ni los tipos estáticos o creados con `new` (`ApplicationHelpersTests`).

## Nombres de repositorios y lectores

Rige para los métodos de `Application/Interfaces/Persistence`, salvo `IUnitOfWork`, según el tipo de retorno ([ADR 0008](../decisions/0008-nombres-de-repositorios-y-lectores.md)):

| Prefijo | Devuelve | Dónde |
|---|---|---|
| `Get…` | una entidad seguida por EF, para modificarla (si toma lock de fila, su XML lo dice); `null` si no existe | solo `*Repository` |
| `Find…` | una proyección, un registro o un escalar, nunca una entidad ni una colección; `null` o un valor por defecto documentado | lectores y repositorios |
| `List…` | una colección (no `string`) o `PagedResult<T>` | los dos |
| `Exists…` | `Task<bool>` | los dos |
| `Count…` | `Task<int>` o un registro terminado en `Counts`; cuenta en SQL | los dos |
| `Lock…` | `Task`: toma un lock de Postgres y exige la transacción | solo repositorios |
| `Add` | `void`: da de alta en el contexto; lo guarda el límite | solo repositorios |
| `Create…`, `Update…`, `Delete…`, `Set…`, `Remove…`, `Restore…`, `Clear…`, `Add…Async` | escrituras; exigen la transacción | solo repositorios |

- Un lector (`I*Reader`) solo tiene `Find`, `List`, `Exists` y `Count`, y es el único que usa `AsNoTracking`.
- No siguen la tabla los contratos de `Interfaces/Integrations` ni un tipo terminado en `Reader` fuera de `Interfaces/Persistence`.
- Un lector no descarta su caché: lo hace un contrato de `Interfaces/Integrations/Caching` (`ISystemSettingsCache.InvalidateAsync`, después del commit), y la clave vive en la implementación del caché.
- Lo verifica `PersistenceNamingTests`.

## Modelos: Response y Row

- **La salida de un servicio termina en `Response`:** el tipo de nivel superior que devuelve un método de `Interfaces/Services`, sin contar `Task`, `Result<T>`, `PagedResult<T>` ni la colección. Quedan afuera los tipos anidados, los escalares y `UserFilterCounts` (`ServiceOutputNamingTests`).
- **Una fila que proyecta un lector termina en `Row`** y vive en `Models/<Área>`, sin subcarpeta. El servicio la traduce a su `Response`, así la consulta cambia sin tocar el contrato HTTP; un lector también puede armar directo el `Response`. Queda afuera `UserAccount`, la vista de la cuenta de `IUserReader`; las excepciones de un módulo, como un lote de filas o un modelo neutral de puerto, van con su motivo en el aporte del módulo (`ReaderOutputExceptions`). Lo verifica `ReaderOutputNamingTests`.

## Migraciones

- `dotnet ef migrations add` recibe las conexiones de PostgreSQL y Redis como argumentos, sin conectarse. El bundle usa `--connection` para la base real y no corre el seed. Comando y trampas: [guía de la migración](../guides/migracion.md).
- En Development, la Api las aplica al iniciar; fuera de Development rige el [ADR 0006](../decisions/0006-migraciones-y-seed-fuera-de-development.md). `MigrationsTests` falla si falta una migración.
- **Una migración de datos se escribe a mano dentro de la generada.** Si cambia un valor guardado y no el modelo (un enum guardado como texto), el `UPDATE` va en `Up` y el inverso en `Down`, con un comentario y un test que migre filas y vuelva atrás (`StoredValuesMigrationTests`).
- **Una restricción que EF no modela va en SQL dentro de la generada**, con un comentario en la migración y en la configuración, y queda fuera del modelo: las claves únicas diferidas de los catálogos (renumerar o intercambiar códigos en un commit) y la clave foránea diferida de la revisión de reglas activa (`DeferActiveRuleSetKey`). Esta última es el caso de **dos filas nuevas que se apuntan entre sí** en un solo guardado (la definición que «Agregar» crea y su primera revisión de reglas): con la relación en el modelo, EF no puede ordenar los dos inserts; diferida (`DEFERRABLE INITIALLY DEFERRED`, con `NO ACTION`), Postgres la controla al confirmar y el caso de uso sigue siendo una sola transacción y un solo `SaveChanges` ([ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md)). `EnsureCreated` no las crea: sus pruebas corren en una base migrada.
- Un renombre de columna tiene que salir como `RenameColumn`, nunca `DropColumn` y `AddColumn`. Ninguno de estos dos casos convive con la imagen anterior en un despliegue ([despliegue](../guides/despliegue.md#el-orden-bundle-después-imagen)): después de `20261116130834`, `MigrationCoexistenceTests` rechaza un renombre, un borrado junto con su reemplazo y un CHECK nuevo sobre una tabla que ya existía, que van en dos despliegues ([convivencia de versiones](../guides/migracion.md#convivencia-de-versiones)).

## Excepciones de protocolo y conservación funcional

- `/connect/revoke`, `/connect/introspect` y `/.well-known/*` son de OpenIddict, y los endpoints de Aspire conservan su framework. Las acciones propias de `/connect` son controllers MVC (passthrough, PKCE, cookies, formularios, redirecciones). Nada de esto habilita Minimal APIs de negocio.
- Un cambio de estructura conserva contratos HTTP, autorización, rate limits, OpenIddict, front, workers y módulos. El inventario verbo/ruta es `ExplicitRouteInventoryTests`. Las rutas condicionales de un módulo aparecen o desaparecen del enrutamiento según su configuración: un 404 dentro de una ruta registrada no equivale a omitirla.
- `POST /api/users` y `POST /api/roles` responden 201 con `Location` al detalle. El de usuarios responde `{ id, restored }` (`CreateUserResponse`: si el alta restauró una cuenta borrada, N4); el de roles, el id. En OpenAPI, los esquemas de los cuerpos llevan el nombre de su contrato.
- Una base vacía arranca con esquema, seed y flujos principales; una desplegada conserva su cadena de migraciones y sus datos.

## Front y hosting del SPA

El SPA vive en `../ArquitecturaBaseFront` (React + Vite) y AppHost lo levanta. Un prefijo de backend nuevo (`BackendPrefixes`) sigue su [guía](../guides/prefijo-de-backend.md).

- **Un solo origen, sin CORS.** En desarrollo, Vite (`https://localhost:5173`) sirve el SPA y reenvía a la Api los prefijos de su `server.proxy`: `/api`, `/account`, `/connect`, `/signin-google`, `/.well-known` y `/webhooks`. En producción la Api sirve las dos cosas. `/webhooks` es del núcleo y queda aunque se quite el módulo, para que una ruta inexistente bajo él responda ProblemDetails y no el `index.html`.
- **El issuer es el origen público** (`Authentication:Issuer`). `SetIssuer` cambia solo el campo `issuer`; el resto del discovery sale del `Host` del pedido, por eso el proxy usa `changeOrigin: false`. Si el front cambia de origen, se mueven también las redirect URIs del cliente `web`.
- **El fallback no toca el backend:** `UseSpaFallback` es un middleware, no un `MapFallback`. Atiende solo GET y HEAD sin endpoint, que no parecen un archivo ni empiezan con un prefijo de backend; así la Api conserva sus ProblemDetails, su 405 y su 415.
- **Encabezados y cookie del navegador.** `UseSecurityHeaders` (`Api/Hosting/SecurityHeadersExtensions.cs`) agrega a toda respuesta una CSP limitada al propio origen (estilos en línea, imágenes `https:`/`data:`, `frame-ancestors 'self'` y `form-action` hacia Google), `X-Content-Type-Options: nosniff` y `Referrer-Policy: no-referrer`; fuera de Development se suma HSTS. Una fuente externa nueva (script, conexión, iframe o destino de formulario) cambia esa política y `SpaHostingTests`. La cookie de Identity es `HttpOnly`, `Secure` y `SameSite=Lax`, de 30 días deslizantes. `/account` solo acepta JSON: un formulario o un `text/plain` recibe 415 (`LoginCodeEndpointsTests`), lo que evita el CSRF de ingreso sin CORS.
- Fuera de Vite, la Api sirve el SPA desde `wwwroot` (generado, sin versionar); sin `wwwroot/index.html`, el middleware no se instala. El despliegue copia todo `dist/` antes de publicar .NET ([despliegue](../guides/despliegue.md#front-dentro-de-la-imagen)). `UseSpaStaticFiles` guarda un año (`immutable`) lo de `/assets`, que Vite nombra por hash, y deja en `no-cache` el resto: `silent-renew.html` se abre en cada carga para recuperar la sesión y nombra assets por hash. La Api comprime con Brotli o gzip el SPA y el JSON, también por HTTPS (`AddResponseCompression` en `DependencyInjection.cs`); no abre BREACH porque otro sitio no puede hacer que el navegador pida con sesión. `SpaHostingTests` y `ResponseCompressionTests` lo prueban.

## Tests: arquitectura y arnés

**ArchitectureTests.** Cada regla de este documento cita su test. Además:

- reglas de capas (NetArchTest y referencias de cada `.csproj`) y `ControllerServiceRepositoryTests` (controllers → servicios, también en módulos);
- `ApplicationPackagesTests` (paquetes de una lista, sin `FrameworkReference`), `ApplicationPublicApiTests` (sin `IQueryable` ni `Expression` públicos), `MinimalApiRoutesTests` (sin `Map*` fuera de ServiceDefaults), `ApplicationServicesTests` (cada `*Service` con su interfaz), `ApiRequestContextTests` (adaptadores en `Api/RequestContext`) y `EntityConfigurationTests` (una configuración por entidad);
- `ErrorCodeTests`: claves `Area.Entidad.Motivo`, salvo las reservadas (`Title.*`, `Validation.Failed`, `ApiErrorCodes`), que tienen que seguir existiendo, y cada código de una clase `*Errors` de Domain, leído del IL, con texto en `Errors.resx` y `Errors.en.resx`;
- `IdentityBoundaryTests` (IL): los límites de Identity, listados en [identidad.md](../features/identidad.md);
- `PersistenceRegistrationTests` (IL): en `src`, solo `PersistenceRegistration`, el `<M>InfrastructureRegistration` (lo suyo), `SeedExtensions` y `DatabaseSeeder` nombran repositorios, lectores o seeders concretos;
- `ServiceDependencyLimitTests`: hasta 8 dependencias por constructor en `Application.Services`, contando `ILogger`, `IOptions` y `TimeProvider`, sin excepciones: la clase que se pasa se parte por responsabilidad;
- `InstructionChainSizeTests`: la cadena de `AGENTS.md` de cada carpeta queda por debajo de 30 KB ([receta](../guides/instrucciones-por-carpeta.md#tamaño-de-las-guías)).

Dos controles corren en la integración: `PersonalDataRetentionTests` (cada tabla del núcleo con datos personales nombra quién la purga o por qué se conserva, N16, [identidad](../features/identidad.md#retención-de-los-datos-del-ingreso-n16-2026-11-16)) y `HttpClientRetryTests` (ningún cliente HTTP con nombre repite un POST ante un 503, N18: `ServiceDefaults` no pone resiliencia por defecto y cada cliente declara la suya).

Una regla sin llamada real prueba su detector con un caso de control. Un paquete, una clave reservada o un `Map*` técnico nuevo se suma a la lista de su test, con el motivo.

**Api.IntegrationTests:** `ApiFactory` usa Testcontainers `postgres:18.3` y `redis:8.6`; el prefijo del caché sale de la base, así dos réplicas con la misma base comparten claves. Reutiliza el registro del DbContext de producción (solo cambia a `TestDbContext`); no se registra otra vez. `AuthFlow.LoginAsync` hace el ingreso real; `X-Test-UserId` usa el usuario de prueba. El correo del administrador del arnés admite 100 códigos por ventana (el máximo de la opción) y el reloj sólo avanza a mano: un test que no prueba su ingreso pide con la sesión de prueba (`RequestSessions.SeedAdminIdAsync`, `AdminUsersApi.WithTestSessionAsync`). `factory.EmailSender` guarda los correos (el código es la primera palabra del asunto). Un test del núcleo no usa lo de un módulo (`IApiTestModule`); a lo sumo lo apaga nombrando una clave como texto (`UseSetting("WhatsApp:PhoneNumberId", "")`). Los datos que se arman con escrituras de cuentas o roles van en `factory.InTransactionAsync(...)`. Los límites están relajados; para probar uno, `factory.WithWebHostBuilder(...)`. Las clases de `ApiTestGroup` se reparten en 32 colecciones, cada una con su `ApiFactory` (`ApiTestCollectionFactory`); arrancan primero las que más tardaron en la última medición y corren a la vez la mitad de los hilos de la máquina (`xunit.runner.json`). Una escucha de trazas o métricas oye a todo el proceso y elige lo suyo por un identificador del escenario.

**Unidad de trabajo en los tests:** `FakeUnitOfWork` aplica la regla de producción (`CommitPolicyExtensions.Commits`) y cuenta transacciones, commits y rollbacks; `CommitFailure` hace fallar el commit. Los dobles de lock, `InMemoryUserAccounts` y `FakeSignInService` lanzan fuera del límite; los datos previos van en `InMemoryUserAccounts.ArrangeAsync`. `FakeSignInService.SignInAsync` lanza dentro del límite. En integración, `FailingCommitUnitOfWork.Replace(services, probe)` hace fallar el commit real.

## Cómo mantener fija esta decisión

Antes de una función nueva, ubicá cada pieza en el recorrido; si no encaja, aclará su responsabilidad en vez de sumar un handler o un repositorio genérico. No se reintroducen `Application/Features`, `Api/Endpoints`, `IEndpoint`, `ICommandHandler`/`IQueryHandler`, sus decoradores ni Scrutor. El cierre de un área pide unitarias, integración HTTP, persistencia y transacción, inventario de rutas y la suite completa. Esta decisión solo cambia con un ADR nuevo; mover un archivo o agregar una funcionalidad no cambia los límites de las capas.

## Presentación general y precedencia (2026-09-30)

El contrato está en [administracion.md](../features/administracion.md#configuración-general-2026-09-30).

- **Idioma del pedido:** manda `Accept-Language`. Si no trae un idioma admitido, se usa el idioma general de `ISystemSettingsService`, solo en `/api`, `/account` y `/connect`, sin EF ni HTTP a la propia API. Las demás rutas usan `es`.
- `UseExceptionHandler` envuelve la localización para cubrir una falla de Redis, y `GlobalExceptionHandler` conserva `IRequestCultureFeature` al traducir el error.
- **Fechas para una persona (2026-11-10):** siempre con números, `dd/MM/yyyy` en español y `MM/dd/yyyy` en inglés (`03/11/2026`), con `InvariantCulture`: nunca el mes en letras ni `"d"`/`"D"` de la cultura, que no pone el cero ([regla del front](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#fechas-sólo-con-números--2026-11-10)). **Excepción (O48, decisión del usuario del 2026-11-25):** la pregunta de fecha de un formulario de WhatsApp queda como la dibuja el selector de fecha de WhatsApp («22 Nov. 2026» en el formulario, «Nov 22 2026» en su resumen). El formato lo pone Meta y no se elige; no se cambia por un texto con números ni se deja el calendario de WhatsApp. Lo que la app escribe de esa fecha (avisos, planilla, PDF) sigue con números.
- **Números para una persona (2026-11-12):** el estándar CLDR de la región de cada idioma, es-AR (`1.210`, `1.234,5`) y en-US (`1,210`, `1,234.5`), el mismo de Intl en el front. `DisplayNumbers` es la única pieza: `Culture` da la región, `Number` escribe un entero o un decimal con los decimales pedidos, y `Format` arma un texto con un `ICustomFormatter` que escribe con sus miles todo número sin formato propio y conserva el que lo trae (`{0:0.##}`). Un porcentaje sale de `Percent`, o de `{0:percent}` en un texto, con el signo pegado en las dos regiones («21%», «10,5%»), como Intl: el patrón de porcentaje que .NET toma del ICU de Windows todavía pone un espacio para es-AR, así que la pieza escribe el signo. Una alícuota que llega como dato de ARCA va como viene. Por ella pasan el PDF de las respuestas y el fiscal, los avisos, WhatsApp, los correos y los textos del Excel; las celdas numéricas del Excel siguen siendo números. Los mensajes de validación ponen `:N0` a sus marcadores y FluentValidation los escribe en el idioma del pedido. Los identificadores van como texto y los formatos de máquina (JSON, valores canónicos, los servicios de ARCA) siguen en `InvariantCulture`. `NumberFormattingTests` impide un formato propio fuera de la pieza ([regla del front](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#números-con-la-región-de-cada-idioma--2026-11-12)).
- **Tamaño de página:** si el listado paginado de usuarios o de roles lo omite, el controller lo resuelve con el servicio de configuración; uno explícito se valida entre 1 y 100. Una consulta que lee menos filas por vez le pasa su tope a `PagedRequestValidator`, nunca mayor que 100 (las opciones de una pregunta, 50): el error es uno solo y dice ese tope.
- **Orden de un listado (OT1-C, 2026-11-22):** toda columna con un dato figura en `SortableFields` y en el mapa de su lector, con el `id` de la columna del front como nombre. `ApplySort` deja lo vacío al final en los dos sentidos (en un `ASC` ya lo hace PostgreSQL; en un `DESC` agrega un término «es nulo» antes de la clave), ordena un enum por su orden de declaración con un `CASE` aunque se guarde como texto, acepta un campo de varias claves declarado con un tipo anónimo y desempata por el orden de siempre de la lista y después por la clave única. Un orden de siempre de varias claves (Formularios) usa `ApplySortWithDefaultOrder` ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#ordenar-por-columnas--2026-11-22)).

## Formularios estructurados (módulo BusinessForms)

Reglas en [formularios.md](../features/formularios.md), incluida la [política de idioma original y traducción opcional](../features/formularios.md#idioma-original-y-traducción-opcional--2026-10-19); lo del canal, en [whatsapp.md](../features/whatsapp.md#publicación-durable-de-flows--2b-2026-10-10).

- Puertos neutrales en `Application/Interfaces/Channels`, con modelos en `Models/StructuredData`: `IStructuredFormChannel`, `IStructuredFormSource`, `IStructuredRecordSink`, `IStructuredRecordSource`, `IStructuredRecordActionChannel`, `IStructuredRecordIssuer` e `IStructuredCatalogFeed`.
- Entre BusinessForms y el canal: commits separados, IDs cruzados opacos, sin FK ni joins. Nunca se llama al escritor de otro módulo dentro de una transacción.


## Archivos privados

El núcleo expone `IPrivateFileStore` y `IFileContentProcessor` neutrales; Azure Blob y los decodificadores viven en `Infrastructure/Files`. `StoredFile` hereda Entity/IAuditable y sus claves no salen por HTTP. El consumidor autoriza y confirma metadata/referencias en su UoW; subir contenido ocurre antes y fuera de la transacción. `WriteAsync` permite sobrescritura idempotente de una captura; `WriteOnceAsync` crea condicionalmente y conserva la primera copia. Un intento repetido lee los bytes existentes para confirmar tamaño y SHA-256, sin asumir que coincidan con los que intentó subir. No se agrega outbox ni staging sin un consumidor que lo requiera (ADR 0018).

La limpieza de objetos de más de un día une las claves con metadata confirmada y las contribuciones opcionales de `IPrivateFileRetentionSource`. Así un efecto durable puede conservar su archivo pendiente de confirmación sin un plazo máximo supuesto. Las fuentes se consultan por lote antes de borrar; si una falla, ese lote no se borra. El núcleo no conoce las reglas ni las entidades del consumidor. Cada objeto se borra con el ETag que trajo el listado (N28, 2026-11-16): una foto que se volvió a subir con la misma clave después del barrido no se borra; no cubre a quien reaprovecha un archivo con `WriteOnceAsync` sin reescribirlo. La limpieza corre en cada copia y recorre todo el contenedor: su lease queda para antes de pasar de una réplica ([pendiente](../plans/verificacion-y-produccion.md#núcleo-lo-que-quedó-fuera-de-los-arreglos-del-2026-11-14)). El contenedor de Azure se crea con borrado temporal y versionado (N15, [Azure](../deploy/azure-setup.md)).

La API transmite miniaturas/originales bajo el permiso del recurso y nunca entrega SAS ni URL públicas. Credencial de Azure explícita sin fallback. Aspire provisiona únicamente el emulador privado local; la API no crea contenedores cloud. Guía de [configuración y verificación](../guides/azure-blob-en-local.md), [reglas de formularios](../features/formularios.md#fotos-y-documentos--implementación-local-2b-2026-10-15) y [ADR 0012](../decisions/0012-azure-blob-como-primer-proveedor-de-archivos.md). El piloto del 2026-10-15 verificó cámara/PDF, miniatura, visor y descargas íntegras contra Azure real con AzureCli y contenedor privado; Azurite sigue como predeterminado local y para la suite.
