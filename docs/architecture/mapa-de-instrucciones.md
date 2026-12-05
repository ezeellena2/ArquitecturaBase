# Mapa de instrucciones del backend

El 2026-10-02 los ámbitos existentes de `Application/Channels`, `Interfaces/Channels`, `Infrastructure/Caching` y los módulos WhatsApp amplían responsabilidades: catálogo de permisos compuesto, lease exclusiva de envío, bandeja y salida manual durable. Sus guías enlazan el [ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md) y la [fuente funcional](../features/whatsapp.md#chat-de-atención--2026-10-02). El área productiva del front está en `src/features/whatsapp`, con guía propia en su mapa.

Relevamiento del 2026-09-30, reconciliado el 2026-10-18, reorganizado el 2026-10-21 y el 2026-11-07, y contrastado en el núcleo el 2026-11-18. Hay **148 ámbitos** con `AGENTS.md` y su `CLAUDE.md`, incluidos el arnés documental y, desde el 2026-11-29, el bot de desarrollo. La cadena de guías de cada uno queda por debajo de 30 KB, y lo comprueba `InstructionChainSizeTests` ([receta](../guides/instrucciones-por-carpeta.md#tamaño-de-las-guías)). Cada enlace abre la guía del ámbito; el archivo de Claude importa esa misma fuente con `@AGENTS.md`.

## Cómo entrar a un desarrollo

Leé la raíz y después las guías de las carpetas que contienen los archivos que vas a cambiar, de mayor a menor alcance. Si una operación cruza áreas, leé cada área y la guía funcional enlazada. Una guía local complementa la raíz: no redefine la arquitectura.

La arquitectura canónica está en [backend.md](backend.md); el [mapa del front](../../../ArquitecturaBaseFront/docs/mapa-de-instrucciones.md) cubre el repositorio vecino. Antes había 18 ámbitos, concentrados en áreas funcionales; se completaron capas, adaptadores, persistencia, tests y documentación.

Cada desarrollo sigue además la [rutina compartida de revisión y validación](../guides/validar-un-cambio.md): patrón existente, responsabilidades, controles y evidencia de cierre.

## Carpetas con guía propia

| Ámbito | Para qué sirve |
|---|---|
| [`./`](../../AGENTS.md) | Reglas de la plantilla, comandos, capas y dónde ubicar cada pieza. |
| [`.github/bot/`](../../.github/bot/AGENTS.md) | El bot de desarrollo: el orquestador de los `bot-*.yml`, que lleva un ticket de AB asignado a su cuenta de «Para planificar» a sus PR con un agente de Claude por paso, sus pedidos y sus tests. |
| [`.github/workflows/`](../../.github/workflows/AGENTS.md) | Verifica ambos repositorios, empaqueta SPA/API y bundle, y publica con OIDC y comprobación de la revisión: en Azure dev con cada push y en cada cliente con aprobación del titular. También corre el bot de desarrollo y la suite completa de sus tickets. |
| [`docs/`](../AGENTS.md) | Arquitectura y premisas, reglas funcionales, guías y auditoría documental, ADR, planes pendientes y procedencia recuperable desde Git; diseños y materiales de operación. |
| [`harnesses/`](../../harnesses/AGENTS.md) | Tareas repetibles de desarrollo: procedimiento compartido para Codex y Claude, adaptadores de invocación, controles y aplicación de propuestas documentales. |
| [`src/ArquitecturaBase.Api/`](../../src/ArquitecturaBase.Api/AGENTS.md) | `Program.cs` compone capas y ordena el pipeline. |
| [`src/ArquitecturaBase.Api/Authentication/`](../../src/ArquitecturaBase.Api/Authentication/AGENTS.md) | `OpenIdPrincipalFactory` transforma los datos de Application en el principal y destinos de claims que usa OpenIddict. |
| [`src/ArquitecturaBase.Api/Authorization/`](../../src/ArquitecturaBase.Api/Authorization/AGENTS.md) | Los atributos `HasPermission` y `HasAnyPermission`, el proveedor de políticas y el handler conectan permisos simples u OR con el mismo servicio de permisos. |
| [`src/ArquitecturaBase.Api/Contracts/`](../../src/ArquitecturaBase.Api/Contracts/AGENTS.md) | Define cuerpos `*HttpRequest` y parámetros `*Query` por área. |
| [`src/ArquitecturaBase.Api/Controllers/`](../../src/ArquitecturaBase.Api/Controllers/AGENTS.md) | Recibe contratos HTTP, mapea pedidos y devuelve resultados de los servicios de Application. |
| [`src/ArquitecturaBase.Api/ErrorHandling/`](../../src/ArquitecturaBase.Api/ErrorHandling/AGENTS.md) | Mapea `Result`, validación, excepciones y errores del framework a ProblemDetails. |
| [`src/ArquitecturaBase.Api/Hosting/`](../../src/ArquitecturaBase.Api/Hosting/AGENTS.md) | Configura headers de seguridad, proxies de confianza y el fallback del SPA; permite reproducción de audio privado por blob sin abrir conexiones externas. |
| [`src/ArquitecturaBase.Api/Modules/WhatsApp/`](../../src/ArquitecturaBase.Api/Modules/WhatsApp/AGENTS.md) | Aloja controllers, contratos y convenciones de rutas de webhook, códigos y perfil del canal. |
| [`src/ArquitecturaBase.Api/RequestContext/`](../../src/ArquitecturaBase.Api/RequestContext/AGENTS.md) | `CurrentUser` y `RequestInfo` implementan puertos de Application sobre `HttpContext`. |
| [`src/ArquitecturaBase.AppHost/`](../../src/ArquitecturaBase.AppHost/AGENTS.md) | Orquesta PostgreSQL, Redis, Api y el front del repo vecino. |
| [`src/ArquitecturaBase.Application/`](../../src/ArquitecturaBase.Application/AGENTS.md) | Coordina operaciones de negocio sin depender de EF ni de HTTP. |
| [`src/ArquitecturaBase.Application/Channels/`](../../src/ArquitecturaBase.Application/Channels/AGENTS.md) | Implementa el canal de invitaciones por correo y la versión deshabilitada del canal de teléfono. |
| [`src/ArquitecturaBase.Application/Common/`](../../src/ArquitecturaBase.Application/Common/AGENTS.md) | `Pagination` define el pedido y resultado paginado; `Validation`, el puente a FluentValidation y errores por campo; `Logging`, operaciones; `Exceptions`, fallas técnicas que cruzan puertos; `RateLimiting`, la partición de una dirección para los límites por dirección. |
| [`src/ArquitecturaBase.Application/Interfaces/`](../../src/ArquitecturaBase.Application/Interfaces/AGENTS.md) | Las dependencias se definen por su función: `Services`, entrada a casos de uso; `Persistence`, acceso a datos; `Integrations`, proveedores técnicos; `Channels`, extensión por canales opcionales. |
| [`src/ArquitecturaBase.Application/Interfaces/Channels/`](../../src/ArquitecturaBase.Application/Interfaces/Channels/AGENTS.md) | Define capacidades que aportan canales opcionales: ingreso por teléfono, entrega y estado de invitaciones, y participantes de un vínculo de número. |
| [`src/ArquitecturaBase.Application/Interfaces/Integrations/`](../../src/ArquitecturaBase.Application/Interfaces/Integrations/AGENTS.md) | Agrupa contratos de Identity, seguridad, correo, petición, teléfonos y descarte de caché. |
| [`src/ArquitecturaBase.Application/Interfaces/Integrations/Identity/`](../../src/ArquitecturaBase.Application/Interfaces/Integrations/Identity/AGENTS.md) | Expresa lo técnico del ingreso y la sesión (`ISignInService`), el origen público, Google, el administrador inicial, la revocación y la poda de OpenIddict, y el catálogo y la consulta de permisos. Las cuentas y los roles van por `Interfaces/Persistence`; los permisos no tienen caché que invalidar ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)). |
| [`src/ArquitecturaBase.Application/Interfaces/Persistence/`](../../src/ArquitecturaBase.Application/Interfaces/Persistence/AGENTS.md) | Define repositorios, lectores y la unidad de trabajo. |
| [`src/ArquitecturaBase.Application/Interfaces/Services/`](../../src/ArquitecturaBase.Application/Interfaces/Services/AGENTS.md) | Define las operaciones que puede ejecutar el borde HTTP. |
| [`src/ArquitecturaBase.Application/Models/`](../../src/ArquitecturaBase.Application/Models/AGENTS.md) | Contiene pedidos, respuestas y filas de cada área. |
| [`src/ArquitecturaBase.Application/Models/Identity/`](../../src/ArquitecturaBase.Application/Models/Identity/AGENTS.md) | Describe cuenta, proveedores de ingreso externo, asignación de roles y los tramos de la poda de OpenIddict sin depender de ASP.NET Identity. Los permisos no tienen proyección acá. |
| [`src/ArquitecturaBase.Application/Models/Users/`](../../src/ArquitecturaBase.Application/Models/Users/AGENTS.md) | Define entradas funcionales, respuestas y filas de usuarios, perfil, invitaciones y filtros. |
| [`src/ArquitecturaBase.Application/Modules/WhatsApp/`](../../src/ArquitecturaBase.Application/Modules/WhatsApp/AGENTS.md) | Índice del módulo en Application: lectura obligatoria, carpetas, frontera con el núcleo y otros módulos, colas de salida, ventana de 24 h, UoW y logs. |
| [`src/ArquitecturaBase.Application/Modules/WhatsApp/Services/`](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Services/AGENTS.md) | Casos de uso y helpers por responsabilidad: acceso y códigos, webhook y entrada, chat y modos, salida durable, Flows (compilación, publicación, retiro, envío y respuestas), avisos de reglas, asistente, audios y retención. El detalle por tema está en [whatsapp-servicios.md](../features/whatsapp-servicios.md). |
| [`src/ArquitecturaBase.Application/Modules/WhatsApp/Channels/`](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Channels/AGENTS.md) | Adaptadores de los puertos neutrales del núcleo: teléfono, invitaciones, permisos, formularios estructurados, acciones y origen de registros, capacidades del asistente y retención de audio. |
| [`src/ArquitecturaBase.Application/Resources/`](../../src/ArquitecturaBase.Application/Resources/AGENTS.md) | Los `.resx` de errores, validación y permisos tienen español e inglés. |
| [`src/ArquitecturaBase.Application/Services/`](../../src/ArquitecturaBase.Application/Services/AGENTS.md) | Cada subcarpeta agrupa un área. |
| [`src/ArquitecturaBase.Application/Services/Auth/`](../../src/ArquitecturaBase.Application/Services/Auth/AGENTS.md) | Coordina ingreso, registro explícito, acceso externo, códigos, los topes diarios del correo y la retención de los datos del ingreso. El enlace de ingreso se retiró (B4). |
| [`src/ArquitecturaBase.Application/Services/Roles/`](../../src/ArquitecturaBase.Application/Services/Roles/AGENTS.md) | `RoleService` coordina lectura y cambios de roles y permisos. |
| [`src/ArquitecturaBase.Application/Services/Settings/`](../../src/ArquitecturaBase.Application/Services/Settings/AGENTS.md) | `SystemSettingsService` consulta la política persistida y guarda uno o más ajustes con lock, una transacción y una revisión. |
| [`src/ArquitecturaBase.Application/Services/Users/`](../../src/ArquitecturaBase.Application/Services/Users/AGENTS.md) | Coordina listados, alta, acceso, roles, invitaciones y perfil propio. |
| [`src/ArquitecturaBase.Application/Validation/`](../../src/ArquitecturaBase.Application/Validation/AGENTS.md) | Agrupa validadores FluentValidation por área. |
| [`src/ArquitecturaBase.Domain/`](../../src/ArquitecturaBase.Domain/AGENTS.md) | Define entidades, valores y errores de negocio. |
| [`src/ArquitecturaBase.Domain/Authentication/`](../../src/ArquitecturaBase.Domain/Authentication/AGENTS.md) | Modela los hechos y las reglas puras del acceso: propósito y destino de códigos, consumos, intentos, auditoría de ingresos y errores de cuenta. `LoginLink` queda sólo hasta que la retención vacíe su tabla (B4). |
| [`src/ArquitecturaBase.Domain/Authorization/`](../../src/ArquitecturaBase.Domain/Authorization/AGENTS.md) | Define permisos, roles del sistema y errores de roles. |
| [`src/ArquitecturaBase.Domain/Modules/WhatsApp/`](../../src/ArquitecturaBase.Domain/Modules/WhatsApp/AGENTS.md) | Define contactos/mensajes y las transiciones de Flow; estado final por mensaje evita heredar resultados entre replays. El retiro conserva estado, lease y fence separados de la publicación. |
| [`src/ArquitecturaBase.Domain/Settings/`](../../src/ArquitecturaBase.Domain/Settings/AGENTS.md) | Define los ajustes del sistema, modo de registro, paleta global y sus errores. |
| [`src/ArquitecturaBase.Domain/Users/`](../../src/ArquitecturaBase.Domain/Users/AGENTS.md) | Contiene reglas puras de cuenta, invitaciones y sus errores. |
| [`src/ArquitecturaBase.Infrastructure/`](../../src/ArquitecturaBase.Infrastructure/AGENTS.md) | Implementa los puertos de Application. |
| [`src/ArquitecturaBase.Infrastructure/Caching/`](../../src/ArquitecturaBase.Infrastructure/Caching/AGENTS.md) | `RedisCache` es el único adaptador de datos cacheados; `RedisCacheKey`, scripts y opciones definen claves, leases y límites. |
| [`src/ArquitecturaBase.Infrastructure/Emails/`](../../src/ArquitecturaBase.Infrastructure/Emails/AGENTS.md) | Implementa templates localizados, cola y worker de correo y adaptadores de entrega. |
| [`src/ArquitecturaBase.Infrastructure/Identity/`](../../src/ArquitecturaBase.Infrastructure/Identity/AGENTS.md) | Implementa con ASP.NET Identity la sesión, la consulta de permisos (sin caché), Google, el administrador inicial y Data Protection, y aloja el worker de la retención de los datos del ingreso. |
| [`src/ArquitecturaBase.Infrastructure/Identity/OpenIddict/`](../../src/ArquitecturaBase.Infrastructure/Identity/OpenIddict/AGENTS.md) | Configura protocolo, cliente web, credenciales y revocación. |
| [`src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/`](../../src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/AGENTS.md) | Índice del módulo: clientes de Graph, webhook, cola de acceso, protectores y workers con lease por destino; verifica WABA/número antes de cada efecto y no repite efectos inciertos. |
| [`src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/`](../../src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/AGENTS.md) | Contactos, historial, salida durable, Flows, asistente y audio: índices únicos, orden de locks, predicado compartido de trabajo abierto y retención con el único `ExecuteUpdate`. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/`](../../src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md) | `ApplicationDbContext` configura el modelo; `UnitOfWork` abre, confirma y deshace transacciones; `PersistenceRegistration` registra contexto, interceptores, repositorios, lectores, salud y seed. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Configurations/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Configurations/AGENTS.md) | Cada entidad tiene un `IEntityTypeConfiguration<T>` con columnas, límites, conversiones y restricciones. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Extensions/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Extensions/AGENTS.md) | Reúne paginado y orden, patrones de búsqueda, filtros de modelo y locks transaccionales. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Interceptors/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Interceptors/AGENTS.md) | Completa campos auditables al guardar y convierte el borrado lógico en modificación. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Migrations/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Migrations/AGENTS.md) | Contiene migraciones EF, sus metadatos y el snapshot. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Readers/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Readers/AGENTS.md) | Implementa consultas sin seguimiento, materializadas en filas o respuestas de Application. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Repositories/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Repositories/AGENTS.md) | Implementa los puertos que cargan entidades para modificar, agregan o quitan filas y toman locks. |
| [`src/ArquitecturaBase.Infrastructure/Persistence/Seed/`](../../src/ArquitecturaBase.Infrastructure/Persistence/Seed/AGENTS.md) | `DatabaseSeeder` coordina roles, ajustes y cliente OpenIddict en una sola transacción. |
| [`src/ArquitecturaBase.Infrastructure/Phones/`](../../src/ArquitecturaBase.Infrastructure/Phones/AGENTS.md) | `LibPhoneNumberParser` implementa `IPhoneNumberParser` para representación canónica, formato y máscara. |
| [`src/ArquitecturaBase.Infrastructure/Security/`](../../src/ArquitecturaBase.Infrastructure/Security/AGENTS.md) | Genera los códigos de ingreso y los hashea con la clave HMAC de la configuración. |
| [`src/ArquitecturaBase.ServiceDefaults/`](../../src/ArquitecturaBase.ServiceDefaults/AGENTS.md) | `Extensions.cs` concentra los defaults compartidos de Aspire: OpenTelemetry, descubrimiento de servicios y endpoints de salud. |
| [`tests/`](../../tests/AGENTS.md) | Domain.UnitTests prueba reglas puras; Application.UnitTests, validación y coordinación; ArchitectureTests, fronteras y convenciones; Api.IntegrationTests, HTTP y adaptadores reales. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/`](../../tests/ArquitecturaBase.Api.IntegrationTests/AGENTS.md) | `ApiFactory` hospeda la Api con PostgreSQL y Redis de Testcontainers. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/Caching/`](../../tests/ArquitecturaBase.Api.IntegrationTests/Caching/AGENTS.md) | Prueba lectura, expiración, payloads, invalidación, leases, concurrencia, fallas y seed. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/`](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/AGENTS.md) | Prueba webhook y flows con Meta simulado, WABA/PhoneNumberId, reintentos, reconciliación, acceso, cuotas y persistencia. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/Support/`](../../tests/ArquitecturaBase.Api.IntegrationTests/Support/AGENTS.md) | Contiene `ApiFactory`, helpers de autenticación y scopes de prueba. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/`](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/AGENTS.md) | Aloja entidades, contexto, controllers, dobles técnicos y puentes neutrales del AppPreview aislado. |
| [`tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/WhatsApp/`](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/WhatsApp/AGENTS.md) | Proveedor/cliente capturador y puertos neutrales para los tests HTTP de WhatsApp, sin red Meta ni tipos BusinessForms. |
| [`tests/ArquitecturaBase.Application.UnitTests/`](../../tests/ArquitecturaBase.Application.UnitTests/AGENTS.md) | Espeja servicios, modelos, validadores y recursos de Application. |
| [`tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/`](../../tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/AGENTS.md) | Prueba clasificación entrante, orientación pública, códigos, perfil y canales con dobles de los puertos del módulo. |
| [`tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/WhatsApp/`](../../tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/WhatsApp/AGENTS.md) | Dobles de contratos propios del módulo y datos ficticios, sin proveedores externos. |
| [`tests/ArquitecturaBase.ArchitectureTests/`](../../tests/ArquitecturaBase.ArchitectureTests/AGENTS.md) | Verifica capas, paquetes, ubicación, llamadas, nombres y límites de la arquitectura. |
| [`tests/ArquitecturaBase.Domain.UnitTests/`](../../tests/ArquitecturaBase.Domain.UnitTests/AGENTS.md) | Espeja las áreas de Domain y prueba invariantes, entidades, valores y resultados sin proveedores externos. |
| [`tests/ArquitecturaBase.Domain.UnitTests/Modules/WhatsApp/`](../../tests/ArquitecturaBase.Domain.UnitTests/Modules/WhatsApp/AGENTS.md) | Prueba entidades y reglas puras del módulo, sin proveedores. |

## Carpetas cubiertas por su ámbito padre

El módulo de [IA](../features/inteligencia-artificial.md) agrega estos ámbitos independientes:

| Ámbito | Responsabilidad |
| --- | --- |
| [Domain/Modules/ArtificialIntelligence](../../src/ArquitecturaBase.Domain/Modules/ArtificialIntelligence/AGENTS.md) | Conexión, negocio tipado y conversaciones/turnos privados; estados, revisiones, fencing, consumo de audio, comprobantes, permisos y errores. |
| [Application/Modules/ArtificialIntelligence](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/AGENTS.md) | Adaptador de operaciones neutrales en Channels; aceptación/lectura/ejecución/dispatch/retención del asistente y normalización de audio en el mismo motor; herramientas, evidencia y recursos; catálogo/prueba y Places independientes. |
| [Application/Modules/ArtificialIntelligence/Services](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AGENTS.md) | Casos de uso y políticas de configuración y del motor; cierre único de texto/audio y aviso neutral postcommit sin interpretar el canal. |
| [Infrastructure/Modules/ArtificialIntelligence](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/AGENTS.md) | EF, cifrado externo, adaptadores OpenAI/Anthropic y STT con bytes privados; mismo worker con scopes separados, métricas y mantenimiento; Places con credencial independiente. |
| [Api/Modules/ArtificialIntelligence](../../src/ArquitecturaBase.Api/Modules/ArtificialIntelligence/AGENTS.md) | Contratos HTTP, controller y límites por operador. |
| [Domain.UnitTests/Modules/ArtificialIntelligence](../../tests/ArquitecturaBase.Domain.UnitTests/Modules/ArtificialIntelligence/AGENTS.md) | Invariantes puras. |
| [Application.UnitTests/Modules/ArtificialIntelligence](../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AGENTS.md) | Coordinación con dobles. |
| [Api.IntegrationTests/Modules/ArtificialIntelligence](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/ArtificialIntelligence/AGENTS.md) | Docker, dos hosts, cifrado y HTTP simulado, sin facturación. |
| [ArchitectureTests/Modules/ArtificialIntelligence](../../tests/ArquitecturaBase.ArchitectureTests/Modules/ArtificialIntelligence/AGENTS.md) | Aportes de lock, punto de entrada neutral y lector de capacidades propios. |
| [tests/Shared](../../tests/Shared/AGENTS.md) | Registro de módulos de Application enlazado en los arneses. |

La feature [artificial-intelligence del front](../../../ArquitecturaBaseFront/src/features/artificial-intelligence/AGENTS.md) aporta conexión/prueba, negocio/Places e Inicio asistido, compuesto desde app; no importa settings ni WhatsApp.

El módulo [ARCA](../decisions/0023-arca-como-modulo-opcional.md), ordenado por [familias de servicios](../decisions/0025-familias-de-servicios-arca.md), agrega estos ámbitos:

| Ámbito | Responsabilidad |
| --- | --- |
| [Domain/Modules/Arca](../../src/ArquitecturaBase.Domain/Modules/Arca/AGENTS.md) | Permisos, entidades y errores; una carpeta por familia y los errores en la raíz. |
| [Application/Modules/Arca](../../src/ArquitecturaBase.Application/Modules/Arca/AGENTS.md) | Permisos y textos; puertos, modelos y servicios con una carpeta por familia debajo de cada carpeta de capa. |
| [Api/Modules/Arca](../../src/ArquitecturaBase.Api/Modules/Arca/AGENTS.md) | Rutas de la conexión, el robot de delegación, el padrón y la facturación, con permisos y límites por operador. |
| [Infrastructure/Modules/Arca](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/AGENTS.md) | Anillo propio, opciones por ambiente y servicio, clientes HTTP por familia sin reintentos globales; WSAA, ticket compartido, clientes del padrón y de WSFEv1, persistencia y locks por familia; el robot de delegación con Playwright. |
| [Domain.UnitTests/Modules/Arca](../../tests/ArquitecturaBase.Domain.UnitTests/Modules/Arca/AGENTS.md) | Reglas puras por familia: CUIT, conexión, certificado, ticket, padrón y punto de venta. |
| [Application.UnitTests/Modules/Arca](../../tests/ArquitecturaBase.Application.UnitTests/Modules/Arca/AGENTS.md) | Permisos y pruebas por familia. |
| [Application.UnitTests/TestFeatures/Modules/Arca](../../tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/Arca/AGENTS.md) | Host con los servicios reales, almacén en memoria y familias de prueba. |
| [Api.IntegrationTests/Modules/Arca](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/Arca/AGENTS.md) | Anillo de prueba, clientes sin red, opciones, composición y persistencia por familia. |
| [Api.IntegrationTests/TestFeatures/Modules/Arca](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/Arca/AGENTS.md) | Escenario de persistencia y dobles de ARCA, sin red. |
| [ArchitectureTests/Modules/Arca](../../tests/ArquitecturaBase.ArchitectureTests/Modules/Arca/AGENTS.md) | Frontera entre familias: cada una usa sólo `Connection`; dueño y prefijos de los locks. |

El módulo [Soporte](../features/soporte.md) (`Helpdesk`, [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md)) agrega estos ámbitos:

| Ámbito | Responsabilidad |
| --- | --- |
| [Domain/Modules/Helpdesk](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/AGENTS.md) | Permisos (`request`, `readall`, `delete`); el pedido (`HelpdeskRequest`) con origen (`App` o `WhatsApp`), `ProposalId` único, `SearchText` y términos de búsqueda, seguidores (`HelpdeskRequestFollower` con `NewsAtUtc` propio), adhesión (`Join`), capturas, video, clasificación con IA (opciones guardadas y motivos), estados de Jira (`deleted` incluido), cierre y reglas de borrado; respuestas y adhesiones (`HelpdeskReply`), consulta (`HelpdeskSync`), configuración (`HelpdeskSettings`) y errores. |
| [Application/Modules/Helpdesk](../../src/ArquitecturaBase.Application/Modules/Helpdesk/AGENTS.md) | Permisos y textos, la capacidad `helpdesk`, `ISupportRequestChannel` y `helpdesk.propose-request@1`, opciones de conexión, alta con capturas y video verificado, búsqueda de parecidos (`IHelpdeskSimilarRequestService`), adhesión (`IHelpdeskJoinService`), visibilidad (`HelpdeskAccessPolicy`), permiso SAS de subida, topes con `classifies` (`IHelpdeskLimitsService`), clasificación con IA antes del alta (`helpdesk.classify@1` en `helpdesk-classification`), «Mis pedidos» (propios y seguidos), detalle y rangos, consulta a Jira, respuestas, configuración con revisión, borrado de cerrados, retención diaria y envío sin duplicar. |
| [Infrastructure/Modules/Helpdesk](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/AGENTS.md) | Opciones, persistencia, aviso en memoria, versión de la Api, cliente REST v3 de Jira (sin loggers ni reintentos; opciones de la clasificación; encabezados de canal WhatsApp, de «Clasificación» y de adhesión «Se sumó» en `JiraDocument`), workers de envío (con la espera a la IA) y de retención diaria de cerrados, y chequeo de `/health` en Degraded, sólo con la conexión prendida. |
| [Infrastructure/Modules/Helpdesk/Persistence](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/AGENTS.md) | Tablas del pedido (`Origin`, `ProposalId`, `SearchText` con índice GIN `simple`, clasificación con opciones en `jsonb`), seguidores (`HelpdeskRequestFollowers`), capturas, comentarios, respuestas/adhesiones, consulta y configuración, locks del módulo (`helpdesk:settings`, `helpdesk:retention`, `helpdesk:requester:<id>`), repositorios y lectores sobre `Set<T>()`. |
| [Api/Modules/Helpdesk](../../src/ArquitecturaBase.Api/Modules/Helpdesk/AGENTS.md) | Convención que retira las rutas con la conexión apagada; rutas de pedidos, parecidos (`similar`), adhesiones (`joins`), permiso de video, topes, consulta, detalle/capturas por rangos, respuestas, borrado y configuración, con sus contratos y políticas de rate limit. |
| [Domain.UnitTests/Modules/Helpdesk](../../tests/ArquitecturaBase.Domain.UnitTests/Modules/Helpdesk/AGENTS.md) | Reglas puras: permisos, pedido (capturas, video, búsqueda normalizada, seguidores, adhesión, clasificación, reservas, cierre y borrado), conversación, respuestas, consulta y configuración. |
| [Application.UnitTests/Modules/Helpdesk](../../tests/ArquitecturaBase.Application.UnitTests/Modules/Helpdesk/AGENTS.md) | Permisos, capacidad, opciones, validadores y servicios del alta, parecidos, adhesión, video, topes, «Mis pedidos», detalle, consulta, respuestas, configuración, borrado, retención diaria, la capacidad y el pedido de la clasificación, y envío con Jira falso y la IA en memoria. |
| [ArchitectureTests/Modules/Helpdesk](../../tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/AGENTS.md) | Contribución de locks del módulo (`helpdesk:`) y del puerto de lectura de `helpdesk.classify@1`, y verificación de la guía para quitar Soporte. |
| [Api.IntegrationTests/Modules/Helpdesk](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/AGENTS.md) | Composición, persistencia y migración, endpoints (alta con video, parecidos, adhesión, permiso SAS, topes, lista, detalle con rangos 206, respuestas, borrado y configuración), cliente de Jira sin red, consulta, reservas, envío con dos hosts y con la clasificación de una IA simulada, retención diaria y `/health`. |
| [Api.IntegrationTests/TestFeatures/Modules/Helpdesk](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/Helpdesk/AGENTS.md) | Exportación al front de los dieciséis ejemplos HTTP de Soporte con procedencia, el Jira y la IA simulados y la captura de logs. |

Domain/Common, Results y ValueObjects siguen Domain. Application/Configuration y los subgrupos de modelos y validadores siguen su capa y área; las reglas técnicas de Json, Localization, RateLimiting y OpenApi están en Api. Templates, recursos de correo y persistencia de módulos siguen su adaptador o módulo. Los detalles de docs siguen docs/AGENTS.md.

No se crean pares en `bin`, `obj`, `node_modules`, `dist`, `artifacts`, archivos individuales ni carpetas vacías. Un subámbito nuevo se justifica por una responsabilidad o riesgo que el padre no explica suficientemente.

## Mantenimiento

Inicio asistente agrega las fuentes neutrales [Application/Channels/SystemQueries](../../src/ArquitecturaBase.Application/Channels/SystemQueries/AGENTS.md), sus [modelos](../../src/ArquitecturaBase.Application/Models/SystemQueries/AGENTS.md), [errores de Domain](../../src/ArquitecturaBase.Domain/SystemQueries/AGENTS.md) y el [ejecutor técnico por scope](../../src/ArquitecturaBase.Infrastructure/Assistant/AGENTS.md), mediante el puerto `Interfaces/Integrations/Assistant/IAssistantCapabilityExecutor`. Las capacidades del motor se aportan por `Interfaces/Channels/IAssistantCapabilitySource`; los contextos, requisitos y payloads neutrales viven en [Models/Assistant](../../src/ArquitecturaBase.Application/Models/Assistant/AGENTS.md). IClientCapabilitySource conserva sólo su inventario de capacidades del cliente. El módulo IA conserva sus servicios, cifrado, persistencia y [coordinación técnica](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Workers/AGENTS.md). La dependencia visual y el ciclo durable se fijan en [ADR0017](../decisions/0017-inicio-asistente-y-operaciones-durables.md); el motor neutral en [ADR0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md).

Cuando agregues un área, adaptador o cambio de responsabilidad, actualizá su guía y este mapa en el mismo desarrollo. Seguí la [receta de instrucciones por carpeta](../guides/instrucciones-por-carpeta.md). La enumeración es un punto de entrada, no un inventario de cada método.

Codex combina las guías desde la raíz hasta la carpeta en la que trabaja con un límite de 32 KiB y corta lo que sobra. Cada cadena se mantiene por debajo de 30 KB: la guía de un módulo es un índice corto y el detalle vive en la guía de la subcarpeta donde está el código ([receta](../guides/instrucciones-por-carpeta.md#tamaño-de-las-guías)). Una guía no es la bitácora de las etapas; los párrafos de actualización que siguen conservan la procedencia y no reemplazan a las guías.

Los dobles de proveedor, probes de transacción/falla de commit y escenarios durables viven en
[TestFeatures/Modules/ArtificialIntelligence](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/ArtificialIntelligence/AGENTS.md),
fuera de producción. Las pruebas E2E usan ambos adaptadores HTTP reales con handlers falsos y
lectores sobre PostgreSQL real; no sustituyen el proveedor con una llamada facturable.

Los [dobles tipados de Application](../../tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/ArtificialIntelligence/AGENTS.md) prueban capacidades, aceptación y normalización con puertos en memoria y FakeUnitOfWork, sin proveedor externo.

## Entrega transaccional

| Carpeta | Responsabilidad |
| --- | --- |
| [src/ArquitecturaBase.Domain/Delivery](../../src/ArquitecturaBase.Domain/Delivery/AGENTS.md) | Delivery: estado puro de entrega. |
| [src/ArquitecturaBase.Application/Services/Delivery](../../src/ArquitecturaBase.Application/Services/Delivery/AGENTS.md) | Delivery: reserva y finalización. |
| [src/ArquitecturaBase.Application/Models/Delivery](../../src/ArquitecturaBase.Application/Models/Delivery/AGENTS.md) | Delivery: respuesta interna. |
| [src/ArquitecturaBase.Infrastructure/Delivery](../../src/ArquitecturaBase.Infrastructure/Delivery/AGENTS.md) | Delivery: persistencia técnica y consumo. |

El panel de Inicio del 2026-10-05 amplía la lectura del módulo IA: ReadPolicy/ResponsePolicy autorizan títulos, ConversationTitlePolicy normaliza grafemas y AiAssistantReader proyecta sólo el primer turno. [Regla funcional](../features/inteligencia-artificial.md#panel-interno-e-identificación-del-historial--2026-10-05); árbol y capacidad pendiente en el [plan](../plans/2026-10-04-panel-conversaciones-inicio.md).

## Formularios: autoría y publicación durable (actualización 2026-10-10)

| Ámbito | Responsabilidad |
| --- | --- |
| [Domain/Modules/BusinessForms](../../src/ArquitecturaBase.Domain/Modules/BusinessForms/AGENTS.md) | Identidades, snapshots, campos/versiones/operaciones, registros/valores/recibos, activación CAS y aprobación de catálogos propuestos; entidades auditables. |
| [Application/Modules/BusinessForms](../../src/ArquitecturaBase.Application/Modules/BusinessForms/AGENTS.md) | Índice del módulo en Application: subcarpetas, frontera con WhatsApp/IA/Meta, UoW, permisos y enlaces a las reglas de formularios. |
| [Application/Modules/BusinessForms/Services](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/AGENTS.md) | Casos de uso y helpers por área: autoría, publicación, ciclo de vida, catálogos e importación, captura, planilla y navegación anclada, reglas y acciones, PDF, asistente y sugerencias, formularios que faltan e idiomas. El detalle por tema está en [formularios-servicios.md](../features/formularios-servicios.md). |
| [Application/Modules/BusinessForms/Channels](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Channels/AGENTS.md) | Adaptadores de puertos neutrales: selección, captura y lectura de registros, retiro de versiones, retención de PDF, permisos y capacidades del cliente y del asistente. |
| [Application/Modules/BusinessForms/Interfaces/Persistence](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Interfaces/Persistence/AGENTS.md) | Repositorios y lectores del módulo: lock de definiciones y su orden, lectura por lote, metadata de versiones y versiones sin uso. |
| [Infrastructure/Modules/BusinessForms](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/AGENTS.md) | Índice: persistencia, workers, PDF, Data Protection, importación XLSX/CSV, lectura de documentos y export XLSX; commits separados con los canales. |
| [Infrastructure/Modules/BusinessForms/Import](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Import/AGENTS.md) | Lectura acotada XLSX/CSV, preflight del ZIP y cachés de fórmulas, sin evaluar ni guardar archivos. |
| [Infrastructure/Modules/BusinessForms/Persistence](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/AGENTS.md) | Índice de la persistencia del módulo (también cubre `Seed`): locks `forms:` y su orden, FK compuestas y revisiones inmutables; el detalle por área va en sus subcarpetas y en [formularios-persistencia.md](../features/formularios-persistencia.md). |
| [Infrastructure/Modules/BusinessForms/Persistence/Configurations](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/AGENTS.md) | Esquema EF del módulo: tablas, índices, CHECK, claves únicas diferidas en SQL y columnas tipadas de catálogos y respuestas. |
| [Infrastructure/Modules/BusinessForms/Persistence/Readers](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/AGENTS.md) | Proyecciones sin seguimiento de la tabla, la planilla y su export, el tablero, la carga desde la app, la oferta, los pendientes y los historiales; filtros en SQL antes de ordenar y SQL fijo parametrizado. |
| [Infrastructure/Modules/BusinessForms/Persistence/Repositories](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Repositories/AGENTS.md) | Entidades seguidas para modificar, agregar o quitar filas y tomar los locks del módulo; nunca guardan. |
| [Infrastructure/Modules/BusinessForms/Workers](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/AGENTS.md) | Publicación, motor de acciones y purga de comprobantes: scopes separados, lease/fence en la fila y Uncertain solo por pedido explícito. |
| [Api/Modules/BusinessForms](../../src/ArquitecturaBase.Api/Modules/BusinessForms/AGENTS.md) | Índice del borde HTTP del módulo: lectura obligatoria, políticas de rate limit y lo que vale para controllers y contratos; el detalle por familia va en sus subcarpetas y en [formularios-borde-http.md](../features/formularios-borde-http.md). |
| [Api/Modules/BusinessForms/Controllers](../../src/ArquitecturaBase.Api/Modules/BusinessForms/Controllers/AGENTS.md) | Rutas, permisos, políticas y respuestas de borrador, publicación, vista previa, baja, eliminación y catálogos; las demás familias, en el detalle por tema. |
| [Api/Modules/BusinessForms/Contracts](../../src/ArquitecturaBase.Api/Modules/BusinessForms/Contracts/AGENTS.md) | Forma de los contratos de entrada y los mapeos que comparten varias rutas; la vista previa de destinatarios y la carga desde la app, con sus rutas. |
| [Application.UnitTests/Modules/BusinessForms](../../tests/ArquitecturaBase.Application.UnitTests/Modules/BusinessForms/AGENTS.md) | Validación, recursos y captura/lectura con dobles neutrales. El detalle por tema está en [formularios-pruebas-unitarias.md](../features/formularios-pruebas-unitarias.md). |
| [Api.IntegrationTests/Modules/BusinessForms](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms/AGENTS.md) | Persistencia/carreras/restore/publicación, catálogos Manual/Filters y captura tipada/idempotente con PostgreSQL/Redis reales. El detalle por tema está en [formularios-pruebas-de-integracion.md](../features/formularios-pruebas-de-integracion.md). |
| [ArchitectureTests/Modules/BusinessForms](../../tests/ArquitecturaBase.ArchitectureTests/Modules/BusinessForms/AGENTS.md) | Aportes precisos de locks y lectores de capacidades, sin relajar detectores. |
| [ArchitectureTests/Modules/WhatsApp](../../tests/ArquitecturaBase.ArchitectureTests/Modules/WhatsApp/AGENTS.md) | Convenciones de logging, límites, lector de capacidades y composición propios del módulo. |
| [TestFeatures/Modules/BusinessForms](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Modules/BusinessForms/AGENTS.md) | Protector con fallo técnico y canal listo ficticio; composición exclusiva para rollback/aceptación sin red; reglas del exportador conjunto. Lo que exige cada cohorte está en [formularios-pruebas-de-integracion.md](../features/formularios-pruebas-de-integracion.md#exportador-y-cohortes-http). |

Cada ámbito conserva CLAUDE.md que importa @AGENTS.md. Los valores puros se prueban bajo Domain.UnitTests. [Regla funcional](../features/formularios.md) y [resumen por etapa](../plans/formularios/README.md). El estado vigente del envío figura debajo; los recortes 2a/2b conservan su alcance histórico.

El incremento 2a de formularios (2026-10-10) agrega [Models/StructuredData](../../src/ArquitecturaBase.Application/Models/StructuredData/AGENTS.md), DTOs neutrales del chequeo; Interfaces/Channels aporta IStructuredFormChannel y WhatsApp su compilador/codec puro. BusinessForms coordina la lectura y la comparación de contenido guardado; no acepta ni publica. [TestFeatures/Channels](../../tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Channels/AGENTS.md) contiene sólo el doble de composición. Los ámbitos WhatsApp y BusinessForms existentes describen sus responsabilidades y pruebas nuevas.
Actualización 2b mínima (2026-10-10): los ámbitos BusinessForms existentes abarcan servicios separados de chequeo/aceptación/status, registros Field/Version/PublicationOperation, protección de ticket/manifiesto y persistencia propia. Conservan sus AGENTS/CLAUDE y fronteras de módulo; el transporte externo todavía no es parte de este corte.

Actualización 2b (2026-10-10): los ámbitos BusinessForms abarcan versiones/operaciones, Dispatch/Preview y worker separado por scopes; listado/facetas SQL y diff sellado. StructuredData y Channels tienen consumidores Accept/Status/Preview reales. Los ámbitos WhatsApp abarcan operaciones/bindings propios, provider/environment/protector, Dispatch/Status y worker Flows; TestFeatures contiene handler/proveedor simulado. Los AGENTS existentes consolidan la responsabilidad, sin nuevas referencias entre módulos ni envío/captura.

Mínimo2 de publicación: los ámbitos BusinessForms existentes proyectan activa/última operación y recuperación privada en detalle, estado real del listado conservando facetas de activa y preview con query culture es/en. Contracts del módulo incluye FormPreviewQuery; los tests de integración verifican revocación, recarga, idiomas y caducidad sin URL. La [política vigente de idiomas](../features/formularios.md#idioma-original-y-traducción-opcional--2026-10-19) exige sólo el original y publica culturas completas; activa/status las leen del manifiesto sellado. Los ámbitos de integración y TestFeatures verificaron tres versiones y captura histórica con PostgreSQL/Redis y exportaron dieciocho cuerpos HTTP; también aportan el preview opt-in I1–I3. Sin ámbitos ni dependencias nuevos.

La presentación inmutable de versiones, incluidas PublishedCultures desde perfiles verificados, vive en Domain/Modules/BusinessForms y sus columnas SQL en Infrastructure/Modules/BusinessForms/Persistence/Configurations. Su backfill desde manifiestos protegidos pertenece a Persistence/Seed del módulo, registrado por su InfrastructureRegistration y coordinado en cada arranque fuera de Testing por el puerto técnico IDatabaseSeedParticipant del seed del núcleo. Overview consulta esa presentación en SQL sin cargar esquemas ni abrir manifiestos. WhatsAppContact conserva LinkRevision en Domain del módulo para detectar cambios efectivos y ABA de vínculo.

- Selección de formularios estructurados: puerto IStructuredFormSource/Models.StructuredData en Application, fallback en Channels, adaptador BusinessForms.Channels y lector propio de versión activa sellada. Consumidor WhatsAppFormService en el módulo WhatsApp; identidad/revisión del destinatario resueltas por su lector, sin dependencia directa entre módulos.

Cierre del paso 3 (2026-10-11): los ámbitos WhatsApp existentes abarcan sesión de Flow, cola tipada, revalidación del envío y presentación histórica. TestFeatures/Modules/WhatsApp contiene el proveedor simulado y el host opcional para recorrer el SPA contra API/PostgreSQL/Redis reales; las credenciales de prueba sólo viven en Temp y se eliminan al cerrar. Los contratos HTTP exportados prueban la integración con el consumidor frontend. Este arnés no acredita publicación ni recepción física con Meta.

Recepción del mínimo 3 (2026-10-11): webhook protege nfm_reply y el worker valida token/sesión/LinkRevision antes del sink. El codec usa mapping sellado y puertos StructuredRecord conectan el canal opcional con registros/valores de BusinessForms. Tests HTTP conservan puertos neutrales; un test real de BusinessForms verifica captura/recibo/FK en PostgreSQL. WABA/PhoneNumberId se comprueba antes de cada efecto. El piloto físico del 2026-10-11 comprobó publicación, entrega y recepción numerada; alcance y pendientes en la fuente funcional.

Cierre de formularios: el contexto puro de envío vive en Models de WhatsApp; [los dobles propios de BusinessForms](../../tests/ArquitecturaBase.Application.UnitTests/TestFeatures/Modules/BusinessForms/AGENTS.md) permanecen dentro de su módulo de tests. Las reglas de dependencias y fronteras no agregan excepciones.

Catálogos Manual K1–K3 (2026-10-12): los ámbitos BusinessForms existentes incluyen los cinco contratos HTTP de lista, alta, detalle, edición y opciones; Application define el delta y los movimientos, Infrastructure conserva unicidad diferida y orden persistido, y los tests de integración verifican las rutas contra PostgreSQL/Redis reales. No se agrega un ámbito, permiso ni dependencia entre módulos.

K7 amplía los ámbitos existentes de StructuredData, BusinessForms y WhatsApp: preparación neutral por destinatario, oferta protegida en sesión/cola y referencias históricas con captura atómica. Sus AGENTS.md delimitan locks, privacidad y las pruebas HTTP exportadas; no se incorpora un módulo ni caché nuevo.

El arnés de composición de catálogos utiliza `TestFeatures/IStructuredFormPublicationDriver` bajo el AGENTS de TestFeatures: un puerto neutral de tests, implementado por el módulo dueño para avanzar su worker real por operación. No crea una dependencia de producción entre módulos ni activa workers sobre lotes compartidos.

Archivos privados (Etapa 2B): [puerto de contenido](../../src/ArquitecturaBase.Application/Interfaces/Integrations/Files/AGENTS.md) y [adaptador Azure Blob](../../src/ArquitecturaBase.Infrastructure/Files/AGENTS.md). El consumidor conserva permisos y metadatos; Azurite prueba almacenamiento sin credenciales reales.

[Domain/Files](../../src/ArquitecturaBase.Domain/Files/AGENTS.md) conserva metadatos auditables y errores neutrales; [Models/Files](../../src/ArquitecturaBase.Application/Models/Files/AGENTS.md) transporta filas y resultados privados. La referencia desde cada consumidor se confirma con esos metadatos, sin retención prestada de un canal.

- `Application/Services/Files`: limpieza neutral de blobs sin metadata ni referencia durable (`src/ArquitecturaBase.Application/Services/Files/AGENTS.md`).

- [Api.IntegrationTests/TestFeatures/Files](../../tests/ArquitecturaBase.Api.IntegrationTests/TestFeatures/Files/AGENTS.md): Azurite privado y arnés de bytes reales.

Etapa 3: los ámbitos BusinessForms de Application/Api/Infrastructure y sus tests incluyen planilla, facetas SQL, detalle y exportación XLSX. `Interfaces/Channels` y `Models/StructuredData` definen el origen neutral por lote; WhatsApp aporta su adaptador y lector. La descarga y los tests técnicos de ClosedXML pertenecen a Infrastructure/IntegrationTests. `TestFeatures` conserva sólo el capturador HTTP neutral y el runner de exportación.

Etapa 4, G1: los ámbitos BusinessForms existentes incluyen reglas con revisiones propias y permiso formrules.manage. Domain conserva el puntero independiente del borrador; Application valida condiciones/acciones e idioma original; Infrastructure guarda revisiones y pertenencia; Api expone actual, guardado, historial y opciones con el inventario y pruebas del módulo.

Etapa 4, G5: los ámbitos BusinessForms existentes amplían reglas con el motor único ActionRuns, reserva/efecto/confirmación por scopes y metadata de documentos privados. Los puertos neutrales de avisos permanecen en Interfaces/Channels y Models/StructuredData; WhatsApp aporta el canal y BusinessForms el renderizado PDF, sin segunda cola.

G3/G4 incorpora tareas y decisión de aprobación en las guías existentes de BusinessForms de Domain, Application, Infrastructure y Api; no crea otra cola ni un área del núcleo.

G2 agrega [renderizado PDF](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Pdf/AGENTS.md) y conserva copias pendientes mediante el puerto neutral de [Channels](../../src/ArquitecturaBase.Application/Interfaces/Channels/AGENTS.md), sin dependencias del núcleo hacia módulos.

G6 amplía los ámbitos WhatsApp existentes con el adaptador del canal neutral, salidas de texto/documento idempotentes por run/destinatario, transporte de medios y origen FormAction. Los tests HTTP y sus capturadores pertenecen al módulo; el exportador de BusinessForms agrupa seis cohortes con procedencia y hashes de una misma corrida, sin generar cuerpos ni declarar entrega física.

La lectura viva del historial reutiliza los ámbitos existentes de BusinessForms, WhatsApp, Channels y StructuredData. FormWorkflowReadPolicy consume observación neutral por lote; WhatsAppFormActionReader une sólo salidas y receipts locales. Las guías del dominio delimitan las dos fechas reales y las de integración la migración aditiva, sin ámbitos ni dependencias nuevos.

El puerto productivo IAssistantOperations vive en Interfaces/Channels y usa Models/Assistant; su ausencia se declara mediante los [errores neutrales de operaciones](../../src/ArquitecturaBase.Domain/Assistant/AGENTS.md). El adaptador IA reutiliza la aceptación y el worker del motor único; el dueño del canal conserva su autorización y llama fuera de transacciones ajenas.

Etapa 5, captura de procedencia: los ámbitos existentes de StructuredData, BusinessForms y sus pruebas conservan origen manual/asistente, propuesta y selecciones aceptadas, cambios y vínculos de sugerencia al confirmar la respuesta. Application valida y registra dentro del mismo límite; Domain sella el hecho una vez; Infrastructure guarda la referencia al origen y la evidencia, sin consultar luego la configuración de IA.

H4 amplía los ámbitos existentes de Channels, StructuredData y BusinessForms: capacidades readonly de metadata/propuesta Filters, aceptación neutral, evidencia original y aprobación humana. Api e IntegrationTests mantienen las dos decisiones HTTP y capturas del contrato; la creación y cada decisión usan una única UoW del dueño, sin un worker nuevo.

Etapa 5 amplía el ámbito WhatsApp de Domain con salidas Assistant sin operador y QuickReplies tipadas. La reserva y el comienzo del POST reutilizan las transiciones de la cola FormAction; las pruebas puras conservan aislamiento por origen y recuperación sin repetir un efecto incierto.

Etapa 5, s1–s4 amplía los ámbitos existentes de StructuredData y BusinessForms: selección readonly compartida, capacidades de lectura/propuesta observadas, preparación bajo el límite del canal y detalle con cadena confirmada y modo histórico. Los tests de integración y TestFeatures aportan la cohorte HTTP propia del detalle; no aparece otro motor, puerto ni cola.

[Calificación del asistente](../../harnesses/assistant-qualification/AGENTS.md): arnés manual fuera de la solución; casos ficticios de texto y audio por los servicios públicos y el worker real, conexión fuente de sólo lectura, archivos de evaluación WriteOnce y evidencia técnica cerrada. No habilita perfiles ni envía mensajes por sí solo.

H7 amplía los ámbitos existentes de BusinessForms, Channels y StructuredData: lectura combinada de candidatos/temas, Proposal observada, captura neutral con recibo estable y tablero privado bajo Manage. Domain conserva pedido/revisión/descarte; Infrastructure agrega índices y agregados SQL, sin vínculo de retención al canal. Api y sus TestFeatures aportan dos rutas y la cohorte HTTP propia, sin otra cola ni lectura extra del motor.

H6 amplía los ámbitos existentes de WhatsApp de Domain/Application/Infrastructure/Api y sus tests: audio nuevo, adquisición privada recuperable, normalización por IAssistantOperations, reproducción autorizada y retención fuente. Sus AGENTS.md conservan Media histórico y delimitan los GET sin efectos, la UoW y los escenarios HTTP/PG del cierre; no se incorpora un worker o motor nuevo.

El fixture técnico de formularios del arnés de calificación usa autoría, catálogos, sugerencias y captura reales en la base aislada. En la calificación de Etapa 5, sus preguntas bilingües y una opción Manual sin traducción forzaron el respaldo común según la regla de ese corte; la política posterior conserva el original individual del ítem. Las sesiones históricas selladas permiten al lector real observar la cadena. Las ofertas terminales no tienen receipt ni activo de Meta, por lo que no acreditan ni ejecutan publicación o entrega externa. Esta consolidación documental no repite ni amplía la calificación del proveedor.

WhatsApp Assistant terminales: `WhatsAppAssistantTerminalPolicy` delega H4/H7 por puertos neutrales fuera de la UoW del canal; los acuses son recursos fijos localizados y Manual no avisa automáticamente. Sus pruebas y el fixture exclusivos siguen las instrucciones de WhatsApp Application y Application.UnitTests.

La presentación privada de WhatsApp Assistant amplía los lectores y servicios existentes: metadata ligada a sesión, permiso/vencimiento, recibo compartido y origen histórico del sender. Sus fixtures y pruebas viven en los ámbitos WhatsApp actuales; no agrega rutas ni otra ejecución del modelo.

Captura de origen de WhatsApp: FlowReplyService y los métodos reply de FlowSessionVerifier validan la cabecera explícita y el contenido privado vigente antes del sink neutral. El lector transporta el operador real; los tests del área distinguen legado manual, Assistant y retención sin inventar un recibo nuevo.

La baja de formularios amplía los ámbitos existentes BusinessForms de Domain (estado y reactivación al activar otra versión), Application (caso de uso y metadata de lectura), Infrastructure (oferta compartida, facetas y auditoría por revisión), Api (deactivation) y sus pruebas. Lifecycle queda fuera del contrato de borrador/recuperación y de los manifiestos históricos; las guías locales precisan permisos y lecturas por lote.

Eliminar amplía Channels/Interfaces y Models/StructuredData con un puerto neutral de evidencia local del canal (vencimientos y respuestas pendientes), con fallback sin canal y lectura WhatsApp por lote incluso con transporte apagado. BusinessForms decide y guarda su borrado lógico; WhatsApp sólo aporta lecturas locales. El interceptor común sigue siendo dueño de IsDeleted/DeletedAtUtc/DeletedBy.

El retiro de versiones suma IStructuredFormRetirementSource en los ámbitos neutrales existentes. Sin BusinessForms devuelve cero versiones autorizadas; su adaptador usa un repositorio para el lock compartido y un lector para el lote, sin UoW propia. El canal reserva en su transacción con orden Definitions → flow y vuelve a comprobar la autoridad antes del efecto; nunca mantiene esa transacción durante Meta.
