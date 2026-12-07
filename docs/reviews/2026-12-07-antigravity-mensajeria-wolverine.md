# Revisión independiente del ADR 0039 y el plan MW: Wolverine y Hangfire (AB-293)

**Fecha:** 2026-12-07  
**Papel:** revisor independiente en modo sólo lectura (sin tocar `src/`, `tests/` ni otros archivos de `docs/`, y sin commitear).  
**Tickets relacionados:** [AB-292](https://ezequielellena0003.atlassian.net/browse/AB-292) (épica/tarea padre) y [AB-293](https://ezequielellena0003.atlassian.net/browse/AB-293) (esta revisión).  
**Commits revisados en `main`:** `96951125` (ADR 0039 y sección MW del plan), `b2fc2ffb` (enlaces a tickets AB-293..AB-301) y árbol actual en `c3a71c87` (`ArquitecturaBaseMutitenant` en `b2334284`).

**Premisas fijas del titular (no se discuten):**
1. Lo que se prende solo al guardar va con **Wolverine 6.67** y su outbox transaccional.
2. Los jobs por reloj van con **Hangfire 1.8** (`Hangfire.PostgreSql` 1.21), por su panel gratuito.
3. La revisión periódica de Wolverine va **cada 30 s**.

**Fuentes e instrucciones leídas antes de revisar:**
- `AGENTS.md` (raíz de `ArquitecturaBase` y de `ArquitecturaBaseMutitenant`), `docs/AGENTS.md`, `docs/guides/programar-con-antigravity.md`, `docs/guides/validar-un-cambio.md`, `docs/guides/migracion.md` y `docs/guides/prefijo-de-backend.md`.
- `docs/architecture/premisas-de-la-plantilla.md`, `docs/architecture/backend.md` y `docs/architecture/mapa-de-instrucciones.md`.
- `src/ArquitecturaBase.Application/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Persistence/WorkNotices/AGENTS.md` y `src/ArquitecturaBase.Api/AGENTS.md`.
- ADR `0001`, `0015`, `0018`, `0038` y `0039`, y la sección MW de `docs/plans/2026-11-27-produccion-por-cliente.md`.

---

## Veredicto ejecutivo

La separación funcional entre **Wolverine 6.67** (mensajería reactiva con outbox transaccional en PostgreSQL) y **Hangfire 1.8** (jobs por reloj con panel operativo) **cierra arquitectónicamente** para las instalaciones por empresa de `ArquitecturaBase`, y la estructura en ocho cortes (**MW1 a MW8**) tiene el orden correcto de dependencias.

Sin embargo, al contrastar línea por línea el ADR 0039 y el plan MW contra la documentación oficial de las librerías y contra el código real y `ArchitectureTests` del repositorio, aparecen **6 hallazgos de gravedad Alta**, **6 de gravedad Media** y **2 de gravedad Baja** que conviene precisar o ajustar antes de programar MW1 para no romper las 32 colecciones de integración, las fronteras de módulos, la unidad de trabajo con múltiples pasos ni el salto al multitenant en MW8.

---

## 1. Validación de los nueve ejes pedidos en AB-293

### 1.1. El outbox dentro de `IUnitOfWork` (`IDbContextOutbox<ApplicationDbContext>` + `MapWolverineEnvelopeStorage`)

- **Qué confirma la documentación oficial de Wolverine 6.67:**
  - `modelBuilder.MapWolverineEnvelopeStorage()` (de `WolverineFx.EntityFrameworkCore`) mapea las entidades de inbox y outbox (`wolverine_incoming_envelopes` y `wolverine_outgoing_envelopes`) dentro del `DbContext` para que `dbContext.SaveChangesAsync()` las inserte en el mismo lote y transacción que las entidades del dominio, sin SQL separado.
  - **Paquete faltante en la lista de AB-293:** `WolverineFx.EntityFrameworkCore` por sí solo **no registra un `IMessageStore` relacional**. Aunque no se use el transporte de colas de PostgreSQL (`UsePostgresqlPersistenceAndTransport`), **sí hace falta agregar `WolverineFx.Postgresql` (`6.67.0`)** para llamar a `opts.PersistMessagesWithPostgresql(connectionString, "wolverine")`, que provee el almacén durable, Weasel, `DurabilityAgent` y `wolverine_dead_letters`.
- **Choque con nuestra `UnitOfWork`, savepoints, Identity y scopes (`UnitOfWork.cs:45-102`):**
  1. **`MultiFlushMode.OnlyOnce` y ausencia de `Rollback()` en `IDbContextOutbox<T>` (ver H1):** `IDbContextOutbox<T>` es `Scoped`, trae `MultiFlushMode.OnlyOnce` por defecto y no tiene método público `Clear()`/`Discard()`. En nuestro código hay **13 `StepCoordinators` declarados** (`ADR 0001`, enmienda del 2026-12-06) y **8 servicios** que abren su límite y llaman a un puerto neutral que abre un segundo límite **dentro del mismo scope DI**. Si `UnitOfWork` reutiliza la misma instancia scoped de `IDbContextOutbox<ApplicationDbContext>`, el segundo `FlushOutgoingMessagesAsync()` del mismo scope es **ignorado en silencio**; y si un primer límite encoló y revirtió (`RollbackAsync`), un segundo límite que confirme en ese mismo scope vaciaría en memoria el mensaje revertido del primero.
  2. **Autoguardado de Identity y savepoints (`UnitOfWork.cs:12-14, 52-60`):** `UserManager` y `RoleManager` llaman a `SaveChangesAsync()` adentro de la transacción abierta. Si un servicio encolara un envelope en el outbox *antes* de llamar a `UserManager`, ese autoguardado insertaría el envelope en un savepoint intermedio; si luego `UserManager` chocara con `23505` (revirtiendo sólo su savepoint, pero dejando el envelope `Added` en el `ChangeTracker`) y el servicio devolviera fallo con `CommitPolicy.OnAnyResult` (para persistir el intento fallido), `UnitOfWork` confirmaría el envelope en un caso fallido. Regla necesaria: encolar siempre al final del trabajo transaccional, después de las escrituras y validaciones que definen el éxito, y crear un contexto de outbox nuevo por cada llamada a `ExecuteInTransactionAsync`.
- **¿Qué pasa si la app se cae entre `CommitAsync` y `FlushOutgoingMessagesAsync`?**
  - **Si el proceso muere o se reinicia:** el envelope ya quedó confirmado en `wolverine.wolverine_incoming_envelopes` con `status = 'Incoming'`. Al volver a arrancar el contenedor en `DurabilityMode.Solo`, el `DurabilityAgent` recupera inmediatamente en el arranque los envelopes `Incoming` persistidos y los despacha (entrega *at-least-once*).
  - **Si el proceso NO se reinicia, pero `FlushOutgoingMessagesAsync` no corre o se cancela (ver H1):** si se pasara el `cancellationToken` del request HTTP (`RequestAborted`) a `FlushOutgoingMessagesAsync` y el cliente cerrara la conexión milisegundos después de `CommitAsync`: (a) si está dentro del `try` de `UnitOfWork`, entraría al `catch`, intentaría `RollbackAsync` de una transacción ya confirmada y devolvería 500; y (b) como el envelope local se grabó con `owner_id = AssignedNodeNumber` (`1`) y el nodo `1` sigue vivo, el barrido periódico de 30 s en `Solo` (`WHERE status = 'Incoming' AND owner_id = 0`) **no lo reclama** mientras el proceso no reinicie. Por eso el flush post-commit debe correr fuera del `try/catch` de rollback y con `CancellationToken.None`.

### 1.2. Modo `Solo` con colas locales durables y revisión cada 30 s

- **¿Qué consulta en reposo, exactamente?**
  - Con `opts.Durability.Mode = DurabilityMode.Solo`, `opts.Policies.UseDurableLocalQueues()`, `opts.Durability.ScheduledJobPollingTime = TimeSpan.FromSeconds(30)` y `opts.Durability.DurabilityMetricsEnabled = false`:
    - Wolverine **no crea el timer de barrido de nodos huérfanos** (`_orphanSweepTimer` no se instancia en `Solo` porque asume que no existen pares ni `wolverine_nodes`/`wolverine_node_assignments` activos).
    - Cada `30 s` (`ScheduledJobPollingTime`), el `DurabilityAgent` abre una conexión del pool y ejecuta las consultas livianas de mantenimiento local: promoción de mensajes programados vencidos (`status = 'Scheduled' AND execution_time <= @now` en `wolverine_incoming_envelopes`), conteo de mensajes entrantes sin dueño (`SELECT received_at, count(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming' AND owner_id = 0 GROUP BY received_at`) / salientes pendientes y purga periódica de envelopes `Handled` cuyo `keep_until` venció. Con índices propios y tablas vacías son unas pocas consultas rápidas cada 30 s (~0,07–0,1 consultas/s, frente a las ~13,5 transacciones/s con locks de hoy).
- **¿Qué pasa cuando, al publicar, la revisión nueva de Container Apps convive con la vieja? (ver H5):**
  - En Azure Container Apps, la revisión nueva (`rev-2`) arranca y pasa `/health` **antes** de que la plataforma drene y apague la revisión vieja (`rev-1`). Durante esos 15–60 s corren **dos procesos en `DurabilityMode.Solo` contra la misma base**, ambos creyendo ser el único nodo (`AssignedNodeNumber = 1`).
  - Al iniciar `rev-2`, su recuperación de arranque en modo `Solo` reclama los envelopes `Incoming` persistidos en `wolverine_incoming_envelopes` asumiendo que pertenecen a una ejecución previa caída, **incluidos los que `rev-1` acaba de confirmar y está ejecutando o esperando en memoria**. Además, las particiones secuenciales en memoria de `rev-1` y `rev-2` no se coordinan entre procesos, y si `rev-2` programa un tipo de mensaje nuevo que `rev-1` no conoce, un tick de 30 s de `rev-1` antes de apagarse lo movería a `wolverine_dead_letters`. Por eso es indispensable conservar las reservas/fences en nuestras tablas (ADR 0039 §5) y la lease de 6 s en Redis por destinatario de WhatsApp.

### 1.3. Mensajes sólo con ids frente al ADR 0015 (qué guardan en claro Wolverine y Hangfire)

- **Wolverine 6.67 guarda en claro (sin Data Protection):**
  - En `wolverine_incoming_envelopes` y `wolverine_outgoing_envelopes`: `id`, `message_type` (nombre CLR del mensaje), `destination` / `received_at` (URI de la cola, p. ej. `local://...`), `status`, `attempts`, timestamps y **`body` (`bytea` con el JSON UTF-8 del mensaje en claro)**.
  - En `wolverine_dead_letters`: todo lo anterior más `source`, **`exception_type`** y **`explanation` (texto del mensaje de la excepción y stack trace en claro)**.
- **Hangfire 1.8 + `Hangfire.PostgreSql` 1.21 guardan en claro:**
  - En `hangfire.job` y `hangfire.hash`: **`invocationdata`** (tipo y método C#) y **`arguments` (JSON en claro de todos los parámetros)**.
  - En `hangfire.state`: `reason` y **`data` (`jsonb` en claro con `ExceptionType`, `ExceptionMessage`, `ExceptionDetails` —`exception.ToString()` entero— cuando falla, y el valor serializado de retorno `Result` cuando termina con éxito)**.
- **Brecha detectada (ver H10):** aunque los mensajes lleven sólo `Guid` y los jobs no tengan parámetros, **cualquier excepción de cliente externo o librería** (`MailKit`, `HttpClient`, `JsonException`) que escape hacia Wolverine o Hangfire persistirá su `Exception.Message` en claro en PostgreSQL (pudiendo contener un email rechazado, teléfono o URL). Hace falta sanitizar las excepciones en el borde del handler/job para que nunca persistan `Message` crudo de terceros.

### 1.4. Los handlers como adaptadores (`TypeLoadMode.Static`, registro explícito, `TreatWarningsAsErrors`, tipos `internal` y `ArchitectureTests`)

- Verificamos `DisableConventionalDiscovery()` + `IncludeType<THandler>()` + `TypeLoadMode.Static` contra las reglas del repositorio y encontramos **cuatro colisiones directas que romperían el build o `ArchitectureTests` si no se contemplan en MW1 (ver H3)**:
  1. `ModuleBoundaryTests.cs:226-239` escanea todos los `.cs` de `src/` y falla con los archivos generados por Wolverine en `Internal/Generated/WolverineHandlers/*.cs` porque están fuera de `Modules/<M>/` y nombran tipos de todos los módulos opcionales (también rompe `HelpdeskRemovalGuideTests` y `FormRemovalGuideTests`).
  2. Si `ApplicationAssembly` queda por defecto en `ArquitecturaBase.Api`, el código generado en `Api` no puede ver colaboradores `internal` de `Infrastructure` (`WhatsAppHealth`, `EmailHealth`, `ArcaVoucherProcessor`, `AiAssistantCoordinator`) y cualquier referencia generada a EF Core rompe `ControllerServiceRepositoryTests.Api_does_not_access_entity_framework_directly` (`líneas 42-49`).
  3. Wolverine intenta por defecto hacer *constructor inlining* en C# generado; como nuestros `*Service`, `*Repository`, `*Reader` y `UnitOfWork` son `internal`, o bien no compila entre ensamblados o bien, si compila dentro de `Infrastructure`, **nombra `UnitOfWork` y repositorios concretos en el IL generado, rompiendo `TransactionBoundaryTests.Only_the_registration_names_the_concrete_unit_of_work` y `PersistenceRegistrationTests`**.
  4. `JasperFx.CodeGeneration` encabeza los archivos generados con `// <auto-generated/>`, pero `.editorconfig` (`líneas 15-18, 44, 84-86`) tiene `IDE0161`, `IDE0005` y `CA1848` como `warning` con `TreatWarningsAsErrors = true`: conviene declarar `[**/Internal/Generated/**/*.cs] generated_code = true` igual que en `[**/Migrations/*.cs]`. Además, `Program.cs` necesita `RunJasperFxCommands(args)` sin romper `dotnet ef migrations add` ni `efbundle` cuando no hay Postgres levantado.

### 1.5. El orden por chat con particiones por contacto y esperas de 6 s / ráfaga en memoria

- **¿Se mantiene el orden con reintentos? (ver H7):**
  - Con **`RetryWithCooldown` (reintento corto en memoria)**: **sí**, porque el slot secuencial reintenta el mismo envelope antes de leer el siguiente del `Channel`.
  - Con **`ScheduleRetry` (reintento largo programado en PostgreSQL) o al pasar a `wolverine_dead_letters`**: **no**, si cada mensaje saliente es un envelope independiente. Wolverine saca el Mensaje 1 del slot para reprogramarlo a futuro y procesa enseguida el Mensaje 2 del mismo contacto fuera de orden (y tampoco respeta la prioridad de respuestas sobre avisos `IsNotice`, `H31`).
- **¿Qué pasa con una partición trabada? (ver H7):**
  - Wolverine implementa `PartitionedSequentialMessaging` con un arreglo fijo de `N` colas locales secuenciales (`Hash(GroupId) % N`). No crea una cola por cada `ContactId`, sino que varios contactos comparten slot por hash. Si un handler duerme en memoria 6 s × varios mensajes (o espera ráfaga o un timeout HTTP), **bloquea también a cualquier otro contacto distinto que caiga en el mismo slot**, y si acumula más de 4 mensajes seguidos del mismo chat (4 × 6 s = 24 s) choca con los `25 s` de `HostOptions.ShutdownTimeout` (`Program.cs:35`).
  - La solución limpia (detallada en H7) es que el mensaje de Wolverine sea **«procesar contacto `ContactId`»** drenando desde nuestra tabla `WhatsAppOutgoingMessages` (que ya garantiza FIFO estricto, prioridad `IsNotice` y freno del chat ante `NextAttemptAtUtc`), con `64`–`128` slots locales y acotando la espera en memoria a un solo paso por mensaje.

### 1.6. La regla común de errores (reintentos, cola de errores, lo incierto y vigencia)

- **Lo incierto (ADR 0018):** nuestros servicios (`WhatsAppOutgoingBackgroundService`, `EmailBackgroundService`, `WhatsAppFlowBackgroundService`, `HelpdeskDispatchBackgroundService`, `ArcaVoucherProcessor`) ya distinguen con precisión `providerInvoked` / `OutcomeUncertain` antes vs. después del efecto externo. Para conservar esa garantía en Wolverine, **un resultado incierto nunca debe lanzar excepción al handler** (lo que dispararía `RetryWithCooldown`/`ScheduleRetry` de Wolverine y duplicaría el efecto en Meta, SMTP, Jira o ARCA): el servicio debe persistir `Uncertain` en su transacción de cierre y el handler debe terminar normalmente.
- **Vigencia (`plan:332`):** Wolverine tiene `DeliverWithin(TimeSpan)` (descarta un envelope si venció *antes* de empezar a ejecutarse), pero **no** reemplaza la vigencia del negocio a través de múltiples reintentos ni actualiza el estado de nuestras entidades (`UserInvitation`, `LoginCode`, `WhatsAppOutgoingMessage`) a `Expired`/`Failed`. Por eso `Domain/Common/RetrySchedule.cs` (agregado en AV1) debe **conservarse** (ver H13).
- **Cola de errores visible con permiso (`ADR 0039:50`):** hay una brecha en los cortes MW1–MW7 (ver H4): Hangfire muestra sus propios jobs, pero **ningún corte incluye el diseño de tablero, permiso, controller MVC y pantalla para `wolverine_dead_letters`**, y además hay que evitar que una excepción en Wolverine deje la fila de dominio en `Sending`/`Pending` o dispare un bucle infinito en `HelpdeskFailureLoggerProvider`.

### 1.7. Hangfire 1.8 con `Hangfire.PostgreSql` 1.21

- **Compatibilidad con .NET 10 y Npgsql 10 (`10.0.3`):**
  - `Hangfire.Core` / `Hangfire.AspNetCore` `1.8.x` y `Hangfire.PostgreSql` `1.21.1` soportan `.NET 10`; `Hangfire.PostgreSql` `1.21.1` declara `Npgsql >= 6.0.0` sin tope superior y sus tablas usan `timestamp`/`timestamptz` (no columnas `date` o `time` afectadas por el cambio a `DateOnly`/`TimeOnly` de Npgsql 10). La corrida efectiva en runtime con `Npgsql 10.0.3` + `postgres:18.3` queda marcada **«no verificado en ejecución»** hasta correr MW1 (ver sección 4).
- **Esquema y sondeo en reposo:**
  - Crea el esquema `hangfire` (~11 tablas) al inicializar `PostgreSqlStorage` cuando `PrepareSchemaIfNecessary = true`. Como se detalla en H2 y H9, hay que evitar que eso corra antes de `EnsureCreatedAsync` en `ApiFactory`, no usar `JobStorage.Current` estático entre hosts de tests, y configurar **`PostgreSqlStorageOptions.QueuePollInterval`** (por defecto **15 s**) además de `BackgroundJobServerOptions.SchedulePollingInterval` (1 min) y `WorkerCount = 1..2`.
- **El panel detrás de un permiso cuando el ingreso usa tokens (ver H9):**
  - Verificamos en `IdentityRegistration.cs:26-50`, `SignInService.cs:73` y `ConnectController.cs:33, 96` que el navegador **ya posee en el mismo origen la cookie `IdentityConstants.ApplicationScheme`** (`HttpOnly`, `Secure`, `SameSite=Lax`, con `SecurityStampValidator` en `TimeSpan.Zero`). No hace falta pasar tokens en query string: basta con autenticar esa cookie y consultar `IPermissionService`, **más** ajustar CSP (`script-src` inline de Hangfire sólo en `/hangfire`), `.RequireAuthorization(...)` para `GlobalRequestLimits`, `BackendPrefixes` y el proxy de Vite.

### 1.8. Los cortes MW1 a MW8: orden y suficiencia

- **El orden MW1 → MW7 → MW8 es correcto:** MW1 monta la infraestructura sin tocar workers; MW2 ataca el camino crítico de latencia y logs (WhatsApp + IA) midiendo antes y después con `WhatsAppAssistantLatencyIntegrationTests`; MW3 migra `QueuedDeliveries` (correo + acceso WhatsApp); MW4 migra Formularios y Flows; MW5 migra Soporte y ARCA; MW6 pasa las 8 rutinas por reloj a Hangfire con su panel; MW7 cierra con el test contra esperas fijas, `/health`, retiro de parches de log y medición en Azure; y MW8 lleva el modelo al multitenant.
- **¿Alcanzan tal como están escritos?** Alcanzan **si se incorporan las precisiones de los hallazgos H1 a H14** (en especial: `WolverineFx.Postgresql` y aislamiento de `ApiFactory`/generación estática en MW1; coordinación de 6 s con Acceso y reloj residual de retención de IA en MW2; purga de `QueuedDeliveries` en MW3/MW6; programación del vencimiento de sesiones en Retiro de Flows en MW4; exclusión de `Wolverine*`/`Hangfire*` en `HelpdeskFailureLoggerProvider` y despacho de `HelpdeskReply` + secuencia fiscal ARCA en MW5; los 5 ajustes de borde HTTP de `/hangfire` y definición sobre la pantalla de `wolverine_dead_letters` en MW6). Los tests concretos por corte se detallan en la sección 3.

### 1.9. El multitenant (MW8): ¿sirve el diseño con muchas empresas en una sola instalación?

- **No sin cuatro cambios estructurales respecto de MW1–MW7 (ver H6):**
  1. Pasar de `DurabilityMode.Solo` a **`DurabilityMode.Balanced`** y reemplazar el particionado sólo en memoria de un proceso por particionado global entre réplicas (`GlobalPartitioned` o reserva SQL por contacto + lease Redis), porque el multitenant corre con varias copias activas (`AGENTS.md` regla 12).
  2. Crear los esquemas `wolverine` y `hangfire` con **`mt_owner` en migraciones/bootstrap** (apagando `AutoProvision` y `PrepareSchemaIfNecessary` en runtime, porque `RuntimeRoleValidator` exige `mt_app` sin permisos DDL) y registrar los envelopes globales en `TenantIsolationModelValidator`.
  3. **Resolver el reparto justo (*noisy neighbor*) fuera del FIFO nativo de Wolverine**, que no reparte por `TenantId`: separar colas interactivas (`ingreso`, `chat`) de colas masivas (`difusiones`) y despachar las masivas con un mensaje «turno de organización» en round-robin (procesa lote chico `K` y se re-encola al final si le queda trabajo), entrando siempre a `ITenantScope.Enter(message.TenantId)` fuera de la transacción para cumplir RLS.
  4. Restringir el panel global de Hangfire exclusivamente a **operadores de Plataforma** (`PlatformPermissions`), nunca a usuarios de empresa.

---

## 2. Hallazgos detallados (ordenados por gravedad)

### H1 · `IDbContextOutbox<ApplicationDbContext>` ignora el segundo vaciado en un mismo scope (`MultiFlushMode.OnlyOnce`), no descarta en memoria al revertir y expone fallas post-commit

- **Dónde:** ADR 0039 §Decisión 2 (`líneas 33-38`); `src/ArquitecturaBase.Infrastructure/Persistence/UnitOfWork.cs:45-102`; `docs/decisions/0001-transaccion-explicita-por-caso-de-uso.md:43-88`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. `IDbContextOutbox<T>` es `Scoped` y su `MultiFlushMode` por defecto en Wolverine 6.67 es `OnlyOnce`. Cuando uno de los 13 `StepCoordinators` o de los 8 servicios que encadenan un puerto neutral ejecuta dos `ExecuteInTransactionAsync` exitosos dentro del mismo scope HTTP y ambos encolan un mensaje, el segundo `FlushOutgoingMessagesAsync()` se ignora en silencio. Como `EfCoreEnvelopeTransaction` grabó ese envelope local con `owner_id = 1` (`AssignedNodeNumber` en `Solo`) y el repaso de 30 s sólo levanta `status = 'Incoming' AND owner_id = 0`, el mensaje queda congelado en la tabla hasta que la Container App se reinicie.
  2. `IDbContextOutbox<T>` no tiene `Rollback()` ni `Clear()`. Si en un mismo scope una primera transacción encola un mensaje y devuelve `Result.Failure` (`CommitPolicy.OnSuccess`), `UnitOfWork` revierte PostgreSQL y limpia `ChangeTracker`, pero el envelope queda en la lista interna de `IDbContextOutbox`; si una segunda transacción en ese scope confirma y vacía el outbox, Wolverine despacha en memoria el mensaje cuya transacción fue revertida.
  3. Si se encola antes de un autoguardado de `UserManager` que falla por `23505` (savepoint) y el caso de uso confirma un fallo con `CommitPolicy.OnAnyResult` (`UnitOfWork.cs:52-60`), el envelope sigue en `ChangeTracker` y se confirma por error.
  4. Si `FlushOutgoingMessagesAsync` corre dentro del `try` de `UnitOfWork` con el `CancellationToken` del request HTTP y el cliente corta justo después de `transaction.CommitAsync`, `UnitOfWork` entra al `catch`, intenta `RollbackAsync` de una transacción ya confirmada y lanza 500.
- **Propuesta:** Instanciar en `UnitOfWork.ExecuteInTransactionAsync` una sesión/outbox **nueva por transacción** (`new DbContextOutbox<ApplicationDbContext>(runtime, dbContext)` desde `IWolverineRuntime`), descartando esa instancia si `!policy.Commits(result)` o si hay excepción; fijar como regla que sólo se encola después de las validaciones y escrituras que deciden el éxito; y ejecutar `FlushOutgoingMessagesAsync()` fuera del `try/catch` de rollback con `CancellationToken.None`, registrando un `Warning` si fallara sin convertir un commit exitoso en 500.

---

### H2 · Wolverine/Hangfire creando tablas al arrancar desactivan `EnsureCreatedAsync()` en `ApiFactory`, chocan con `MigrationsTests` y comparten `JobStorage.Current` estático entre las 32 colecciones

- **Dónde:** ADR 0039 §Consecuencias (`líneas 74-75`) y Plan MW1 (`líneas 342-347`); `tests/ArquitecturaBase.Api.IntegrationTests/Support/ApiFactory.cs:96-105`; `tests/ArquitecturaBase.Api.IntegrationTests/Persistence/MigrationsTests.cs:21-30`; `docs/architecture/backend.md:248`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. En `ApiFactory.InitializeAsync()` (`línea 101`), `ExecuteDbContextAsync(db => db.Database.EnsureCreatedAsync())` resuelve `Services`, lo que inicia todos los `IHostedService` **antes** de correr `EnsureCreatedAsync()`. Si Wolverine o Hangfire crean una sola tabla en `wolverine.*` o `hangfire.*` al iniciar el host, `NpgsqlDatabaseCreator.HasTablesAsync()` detecta tablas fuera de `pg_catalog`/`information_schema` y **`EnsureCreatedAsync()` no crea ninguna tabla del dominio**, rompiendo `SeedDatabaseAsync()` en las 32 colecciones de integración.
  2. `services.AddHangfire(cfg => cfg.UsePostgreSqlStorage(...))` escribe y lee el singleton estático de proceso `JobStorage.Current`. Con varias `ApiFactory` corriendo en paralelo contra contenedores distintos de PostgreSQL, una colección pisa el storage de otra.
  3. `MapWolverineEnvelopeStorage` suma `IncomingEnvelope` y `OutgoingEnvelope` al `ApplicationDbContext`. Si no coinciden explícitamente en el esquema `"wolverine"` con `PersistMessagesWithPostgresql` y no se resuelve su relación con `ApplicationDbContextModelSnapshot` (`ExcludeFromMigrations()` + creación controlada en `Testing`, o migración EF única), falla `MigrationsTests.Model_has_no_pending_changes` o faltan las tablas en `EnsureCreatedAsync`.
- **Propuesta:** Pasar explícitamente `"wolverine"` tanto a `PersistMessagesWithPostgresql(conn, "wolverine")` como a `MapWolverineEnvelopeStorage("wolverine")`; excluir los envelopes de migraciones EF (`ExcludeFromMigrations()`) asegurando que en `Testing` el esquema de EF (`EnsureCreatedAsync`) corra **antes** del aprovisionamiento de Wolverine/Hangfire; registrar `JobStorage` como instancia por contenedor DI (`new PostgreSqlStorage(...)`) sin apoyarse en `JobStorage.Current` estático; y mantener el servidor de Hangfire apagado por defecto en `ApiFactory` (`RunInBackground = false`), prendiéndolo sólo en los tests de jobs.

---

### H3 · `TypeLoadMode.Static` choca con `ModuleBoundaryTests`, `ControllerServiceRepositoryTests`, `PersistenceRegistrationTests`, `TransactionBoundaryTests`, `.editorconfig`, `dotnet ef` y las guías para quitar módulos

- **Dónde:** ADR 0039 §Decisión 4 (`líneas 40-46`) y Plan MW1 (`líneas 345-346`); `ModuleBoundaryTests.cs:226-239, 342-352`; `ControllerServiceRepositoryTests.cs:41-49`; `PersistenceRegistrationTests.cs:46-73`; `TransactionBoundaryTests.cs:202-223`; `HelpdeskRemovalGuideTests.cs:25-31`; `.editorconfig:15-18, 44, 84-86`; `Program.cs:136`; `docs/guides/migracion.md:5, 43`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. `dotnet run -- codegen write` escribe wrappers C# en `Internal/Generated/WolverineHandlers/*.cs` (fuera de `Modules/<M>/`) con los nombres completos de los handlers y servicios de todos los módulos opcionales (`WhatsApp`, `ArtificialIntelligence`, `BusinessForms`, `Arca`, `Helpdesk`). `ModuleBoundaryTests` escanea todos los `.cs` de `src/` y falla en el acto; también fallan `HelpdeskRemovalGuideTests` y `FormRemovalGuideTests`, y borrar `Modules/<M>` deja archivos generados huérfanos que no compilan.
  2. Si el ensamblado de aplicación de Wolverine es `Api`, cualquier tipo de EF Core referenciado por el código generado rompe `ControllerServiceRepositoryTests.Api_does_not_access_entity_framework_directly` (que revisa todo `ApiAssembly`), y ningún handler de `Infrastructure` puede inyectar piezas `internal` existentes (`WhatsAppHealth`, `IWhatsAppDispatchCoordinator`, `EmailHealth`, `EmailMetrics`, `ArcaVoucherProcessor`, `AiAssistantCoordinator`).
  3. El inlining por defecto de DI en Wolverine intenta emitir `new ServicioConcreto(new RepositorioConcreto(...), new UnitOfWork(...))` en los wrappers generados: choca con clases `internal` de `Application` y, en `Infrastructure`, rompe `TransactionBoundaryTests.Only_the_registration_names_the_concrete_unit_of_work` y `PersistenceRegistrationTests.Only_the_registration_names_a_concrete_repository_reader_or_seeder`.
  4. Con `TreatWarningsAsErrors = true`, cualquier estilo de código generado sin `[**/Internal/Generated/**/*.cs] generated_code = true` en `.editorconfig` rompe el build (`IDE0161`, `IDE0005`, `CA1848`); y `Program.cs` debe exponer `RunJasperFxCommands(args)` sin intentar conectarse a Postgres ni Redis durante `builder.Build()`, o rompe `dotnet ef migrations add` y `efbundle` sin Docker. *(Además, agregar `WolverineFx.Postgresql` `6.67.0` en `Directory.Packages.props`).*
- **Propuesta:** Ubicar la generación estática de Wolverine en `ArquitecturaBase.Infrastructure` (`opts.ApplicationAssembly`), desactivar el inlining de constructores hacia implementaciones internas (`AlwaysUseServiceLocationFor` / `ServiceLocationPolicy` resolviendo interfaces de servicio por `IServiceProvider`), marcar `[**/Internal/Generated/**/*.cs] generated_code = true` en `.editorconfig`, exceptuar de forma explícita y acotada `Internal/Generated/WolverineHandlers/` en `ModuleBoundaryTests` actualizando las cinco guías `docs/guides/quitar-*.md` (paso de regenerar/limpiar `Internal/Generated/`), y verificar en MW1 que `dotnet ef migrations has-pending-model-changes` siga corriendo sin Docker.

---

### H4 · Realimentación infinita con `HelpdeskFailureLoggerProvider` y brecha entre `wolverine_dead_letters`, estados finales de negocio y la pantalla prometida en el ADR 0039

- **Dónde:** ADR 0039 §Decisión 5 (`líneas 47-53`); Plan MW (`líneas 318-319, 326-333, 340-361`); `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/HelpdeskFailureLoggerProvider.cs:19-38, 43-59`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. `HelpdeskFailureLoggerProvider` convierte todo log `Error` o `Critical` en un pedido automático «Sistema» hacia Jira, ignorando sólo `.Modules.Helpdesk`, `Microsoft.EntityFrameworkCore*` y `Npgsql*`. Cuando el despacho de Soporte corra dentro de Wolverine (MW5), si Jira está caído y una excepción dispara los reintentos/dead-letter de Wolverine, Wolverine loguea `Error` bajo `Wolverine.*`: `HelpdeskFailureLoggerProvider` no lo filtra, crea un nuevo pedido «Sistema», que encola otro mensaje en Wolverine hacia el mismo Jira caído, formando un **bucle infinito de tickets y mensajes**.
  2. Nuestros servicios devuelven resultados tipados (`Result`, `EmailSendResult`, `WhatsAppSendResult`) sin lanzar excepciones. Si un handler lanza excepción para delegar reintentos a Wolverine y agota los intentos, el envelope termina en `wolverine_dead_letters` mientras la fila de dominio (`UserInvitation`, `WhatsAppOutgoingMessage`, `FormPublicationOperation`, `BusinessFormActionRun`, `HelpdeskRequest`, `ArcaVoucher`) **queda colgada en `Pending`/`Sending` sin estado final explícito**.
  3. El ADR 0039 (`línea 50`) establece que *«agotados los intentos, el mensaje va a la cola de errores, que se ve y se reintenta desde una pantalla con permiso»*, pero el panel de Hangfire (MW6) sólo ve jobs de Hangfire y **ningún corte MW1–MW7 incluye el tablero de diseño previo, el permiso, el controller MVC ni la pantalla del front para `wolverine_dead_letters`**.
- **Propuesta:** Filtrar `Wolverine*` y `Hangfire*` en `HelpdeskFailureLoggerProvider` (dejando los `Error` explícitos en los servicios dueños, donde `.Modules.Helpdesk` ya corta el ciclo); resolver los reintentos transitorios conocidos, la vigencia y el paso final a `Failed`/`Uncertain` dentro de los servicios de despacho con `RetrySchedule` + `ScheduleAsync` de Wolverine (para que todas las pantallas actuales sigan mostrando el estado real sin filas colgadas); y reservar `wolverine_dead_letters` para bugs/fallas imprevistas de infraestructura, definiendo antes de MW6 si tendrá pantalla propia (con tablero elegido antes) o aviso `Degraded` en `/health` más comando/endpoint de administración.

---

### H5 · Solapamiento de revisiones en Container Apps bajo `DurabilityMode.Solo` y pérdida del freno de 6 s de Meta entre Salida de WhatsApp (MW2) y Acceso por WhatsApp (MW3)

- **Dónde:** ADR 0039 §Decisión 1 (`líneas 29-30`), §Decisión 5 (`líneas 52-53`) y §Decisión 7 (`líneas 60-61`); Plan MW tabla filas 4 y 7 (`líneas 308, 311`) y MW2/MW3 (`líneas 348-350`); `WhatsAppOutgoingBackgroundService.cs:89`; `WhatsAppSenderBackgroundService.cs:69`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. Al desplegar una imagen en Container Apps, la revisión nueva arranca en `DurabilityMode.Solo` mientras la revisión vieja sigue viva hasta que cambia el tráfico y drena (`25 s`). Al arrancar, `Solo` recupera los envelopes `Incoming` de la base aunque la revisión vieja los esté ejecutando en memoria en ese instante.
  2. La tabla del plan (fila 4, `línea 308`) reemplaza «2 s; Redis cada 250 ms» por espera de 6 s en memoria en la partición del contacto. Si se elimina `WhatsAppDispatchCoordinator` (la lease de 6 s por número en Redis): (a) durante el solapamiento de despliegue, ambas revisiones pueden mandarle mensajes al mismo número en paralelo; y (b) el worker #7 (`Acceso por WhatsApp`, códigos e invitaciones, que manda desde el mismo número de la instalación pero no usa `ContactId` de chat) puede enviar un código 1 s después de un mensaje del chat al mismo teléfono, provocando el rechazo `131056` de Meta.
- **Propuesta:** Mantener obligatoriamente la reserva en base antes de llamar al proveedor (como fija el ADR 0039:52) **y** mantener la lease en Redis de `WhatsAppDispatchCoordinator` por teléfono canónico (en una sola réplica casi nunca contiende ni espera 250 ms, pero protege tanto el cruce Chat ↔ Acceso como el solapamiento entre revisión vieja y nueva). Para tipos de mensaje nuevos en futuros despliegues, respetar la convivencia de dos versiones (`ADR 0060`).

---

### H6 · En `ArquitecturaBaseMutitenant` (MW8) no aplican `DurabilityMode.Solo`, la creación de esquemas al arrancar, las particiones sólo en memoria ni el FIFO sin equidad por empresa

- **Dónde:** ADR 0039 §Consecuencias (`línea 78`) y Plan MW8 (`línea 361`); `ArquitecturaBaseMutitenant`: `AGENTS.md` reglas 4, 5 y 12, `RuntimeRoleValidator.cs:38-51`, `TenantIsolationModelValidator.cs:25-60`, `UnitOfWork.cs:48-50`.
- **Gravedad:** **Alta**.
- **Qué falla y escenario concreto:**
  1. `RuntimeRoleValidator` verifica al arrancar que la Api use `mt_app` sin `CREATE` ni propiedad sobre esquemas. Si Wolverine o Hangfire intentan crear `wolverine.*` o `hangfire.*` al iniciar la Api, el arranque falla por permisos PostgreSQL (`42501`).
  2. `TenantIsolationModelValidator` falla al construir `ApplicationDbContext` si `MapWolverineEnvelopeStorage` agrega `IncomingEnvelope` y `OutgoingEnvelope` fuera de la clasificación/lista blanca global.
  3. Con varias réplicas activas, `DurabilityMode.Solo` y las particiones locales en memoria no impiden que dos réplicas atiendan a la vez al mismo contacto de WhatsApp.
  4. Wolverine 6.67 procesa sus colas en FIFO: no trae round-robin ni cupo de concurrencia por `Envelope.TenantId`. Una empresa que dispare 5.000 mensajes de difusión atrasa los códigos de ingreso y respuestas de chat de todas las demás empresas.
  5. Sin request HTTP, `ITenantContext.TenantId` arranca vacío en handlers y jobs: con `FORCE ROW LEVEL SECURITY`, cualquier lectura o escritura sobre `tenant.*` falla o da vacío salvo que se valide la organización y se abra `ITenantScope.Enter(tenantId)` **antes** de `ExecuteInTransactionAsync`. Y el panel de Hangfire es global: un permiso de empresa expondría jobs de toda la plataforma.
- **Propuesta:** Definir en el alcance de MW8: (a) `DurabilityMode.Balanced` + particionado global entre nodos o coordinación en base/Redis por conversación; (b) creación de `wolverine` y `hangfire` por `mt_owner` en migraciones/bootstrap (`AutoProvision` y `PrepareSchemaIfNecessary = false` en `mt_app`) y alta de envelopes en `TenantIsolationModelValidator`; (c) colas separadas por criticidad (`interactiva` vs. `masiva`) y patrón de **token por organización en round-robin** para lotes/difusiones (cada ejecución procesa `K` envíos de esa empresa y re-encola su token al final si queda trabajo); (d) middleware/base de handler que abra `ITenantScope.Enter(message.TenantId)` fuera de la transacción; y (e) panel `/hangfire` autorizado sólo con `[HasPlatformPermission]`.

---

### H7 · Particiones de WhatsApp: `ScheduleRetry` altera el orden dentro del chat y dormir 6 s en memoria en un slot compartido frena a otros contactos

- **Dónde:** ADR 0039 §Decisión 5 (`líneas 48-49`) y §Decisión 7 (`líneas 60-61`); Plan MW2 (`líneas 305, 308, 348-349`); `WhatsAppConversationRepository.cs:62-105`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:**
  1. Si cada `WhatsAppOutgoingMessage` se publica como un envelope independiente con su propio `OutgoingId` y falla pasando a `ScheduleRetry(30s)`, Wolverine libera la partición secuencial y envía el mensaje siguiente del mismo chat antes que el primero, rompiendo el orden conversacional y la prioridad de respuestas sobre avisos (`IsNotice`, `H31`).
  2. `PartitionedSequentialMessaging` agrupa `ContactId` por hash en `N` slots fijos. Si `N` es chico (p. ej. 4 u 8) y un contacto encola 5 mensajes que duermen 6 s cada uno dentro del handler (30 s), otro contacto distinto asignado al mismo slot queda frenado 30 s, y en un despliegue el handler excede los `25 s` de `HostOptions.ShutdownTimeout`.
- **Propuesta:** Encolar un mensaje **`ProcessWhatsAppContactOutgoing(Guid ContactId)`** (señal por contacto) en una topología local particionada con suficientes slots (`64` o `128`), haciendo que el servicio siga eligiendo el próximo mensaje del contacto desde `WhatsAppOutgoingMessages` en SQL (donde `WhatsAppConversationRepository` ya respeta FIFO, `IsNotice` y frena ese chat —sin frenar el slot para otros contactos— cuando el primer mensaje espera `NextAttemptAtUtc`). Si faltan segundos del ritmo de 6 s para ese contacto, esperar un único tramo corto en memoria (cortando limpio con `ReturnUnsentAsync` si llega `stoppingToken` antes de llamar a Meta) y re-encolar el siguiente paso del contacto.

---

### H8 · El retiro de Flows (MW4, worker #13) no se dispara cuando la última sesión abierta vence por tiempo sin cambios en la base

- **Dónde:** Plan MW tabla fila 13 (`línea 317`) y MW4 (`línea 351`); `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowDeprecationService.cs:44-50`; `WhatsAppFlowReader.cs:26-31, 39-40`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:** Al publicar una versión nueva o dar de baja un formulario, el retiro del Flow anterior se frena si `ExistsOpenVersionWorkAsync` encuentra una `WhatsAppFlowSession` todavía vigente (`ExpiresAtUtc > nowUtc`). Si el destinatario nunca abre ni contesta ese Flow, al cumplirse `ExpiresAtUtc` no hay escritura sobre el formulario ni sobre la sesión: con el disparador «al cambiar el formulario o la sesión» del plan, nadie vuelve a encolar el retiro y el Flow queda activo en Meta sin retirarse nunca.
- **Propuesta:** Cuando `WhatsAppFlowDeprecationService.ReserveCoreAsync` encuentre trabajo abierto para la versión a retirar (o difiera la revisión), consultar el `MAX(ExpiresAtUtc)` de las sesiones abiertas de esa versión y programar en Wolverine (`ScheduleAsync`) un mensaje de retiro para ese instante.

---

### H9 · El panel de Hangfire en MW6 requiere cinco integraciones con el borde HTTP actual (cookie `ApplicationScheme`, CSP por ruta, `GlobalRequestLimits`, `BackendPrefixes`/Vite y `QueuePollInterval`)

- **Dónde:** ADR 0039 §Decisión 8 (`líneas 65-66`) y Plan MW6 (`líneas 353-354`); `IdentityRegistration.cs:26-50`; `SignInService.cs:73`; `ConnectController.cs:33, 96`; `SecurityHeadersExtensions.cs:48-59`; `GlobalRequestLimits.cs:99-123`; `SpaExtensions.cs:16-17`; `docs/guides/prefijo-de-backend.md`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:**
  1. *Autenticación:* el esquema por defecto de la Api es Bearer (`OpenIddictValidation`), que el navegador no manda al navegar a `/hangfire`. Pero el ingreso del SPA **ya deja en el mismo origen la cookie `IdentityConstants.ApplicationScheme`** (`HttpOnly; Secure; SameSite=Lax`, validada contra `SecurityStamp` en cada request con `ValidationInterval = TimeSpan.Zero`). Si no se autentica explícitamente ese esquema en la política del panel, da 401; y usar tokens en la URL rompería la seguridad del proyecto.
  2. *CSP:* `UseSecurityHeaders()` impone `script-src 'self'` globalmente. Hangfire 1.8 inserta un `<script>` inline con `hangfire.config`, que el navegador bloquea, dejando el panel sin JS ni acciones POST.
  3. *Rate limit anónimo:* `UseGlobalRequestLimits()` corre antes de `UseAuthentication` y trata como anónimo todo endpoint sin `IAuthorizeData`. Sin `.RequireAuthorization(...)` sobre `MapHangfireDashboard`, el panel y su `/hangfire/stats` caen en la cuota anónima por IP y reciben `429`.
  4. *SPA y Vite:* sin `"/hangfire"` en `BackendPrefixes` (`SpaExtensions.cs`), `SpaHostingTests` y `vite.config.ts` (`../ArquitecturaBaseFront`), en desarrollo Vite devuelve el SPA y en producción las subrutas inexistentes devuelven `index.html`.
  5. *Sondeo de `Hangfire.PostgreSql`:* `PostgreSqlStorageOptions.QueuePollInterval` es **15 s** por defecto (independiente de `SchedulePollingInterval = 1 min`), y `DashboardOptions.StatsPollingInterval` es **2 s**.
- **Propuesta:** Autorizar `MapHangfireDashboard("/hangfire", ...).RequireAuthorization(HangfirePolicy)` autenticando `IdentityConstants.ApplicationScheme` + `IPermissionService` (siguiendo `docs/guides/permiso-nuevo.md` si se crea un permiso nuevo, o reusando `settings.manage`); permitir `'unsafe-inline'` en `script-src` dentro de `SecurityHeadersExtensions` **sólo** para `/hangfire`; completar los pasos 1–3 de `prefijo-de-backend.md`; y configurar `QueuePollInterval = TimeSpan.FromSeconds(30..60)` y `StatsPollingInterval = 10_000..30_000`.

---

### H10 · `wolverine_dead_letters` y `hangfire.state` persisten textos de excepción en claro, y `PersonalDataRetentionTests` no cubre tablas en minúsculas ni esquemas externos

- **Dónde:** ADR 0039 §Decisión 3 (`líneas 39-40`) y §Decisión 8 (`línea 67`); Plan MW1 (`línea 346`); `tests/ArquitecturaBase.Api.IntegrationTests/Persistence/PersonalDataRetentionTests.cs:26-90`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:**
  1. Si un handler de Wolverine o un job de Hangfire deja escapar una excepción de transporte/terceros (`SmtpCommandException`, `HttpRequestException`, `FormatException`), Wolverine graba `explanation` en claro en `wolverine_dead_letters` y Hangfire graba `ExceptionMessage` + `ExceptionDetails` en claro en `hangfire.state.data` (y también cualquier valor devuelto por `Task<T>`), pudiendo filtrar correos, números o URLs en una copia de PostgreSQL.
  2. `PersonalDataRetentionTests` busca pistas en PascalCase con `StringComparison.Ordinal` (`"Destination"`, `"Address"`). Como `MapWolverineEnvelopeStorage` mapea columnas en snake_case minúscula (`destination`), el detector actual no las marca como tablas con datos personales y, si alguien las agrega manualmente al diccionario `Retention`, falla la línea 71 (`Assert.Empty(Retention.Keys.Except(personal.Keys))`).
- **Propuesta:** Envolver handlers y jobs para traducir cualquier excepción no controlada que escape a una excepción técnica sanitizada (`tipo` + `código`, sin `Message` crudo de terceros) y exigir que los jobs de Hangfire devuelvan `Task` sin valor; configurar retención automática en Wolverine (`KeepUntil` / expiración de dead-letters) y Hangfire (`JobExpirationTimeout`); hacer un test específico de propiedad/retención para las tablas de Wolverine/Hangfire en MW1; y en el test de arquitectura de mensajes de MW1 permitir sólo `Guid`/`Guid?`, enums y primitivos numéricos (prohibiendo `string` libre).

---

### H11 · Inyectar un puerto nuevo de outbox en servicios de `Application` rompe `ServiceDependencyLimitTests` en 78 clases que ya tienen 8 dependencias

- **Dónde:** ADR 0039 §Decisión 2 (`línea 34`); `tests/ArquitecturaBase.ArchitectureTests/ServiceDependencyLimitTests.cs:15-51`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:** Relevado `src/ArquitecturaBase.Application`, hay **78 clases en `Services`** (núcleo y módulos) que ya tienen exactamente **8 parámetros de constructor**, el máximo estricto sin excepciones de `ServiceDependencyLimitTests` (entre ellas `WhatsAppChatService`, `WhatsAppFormSendService`, `WhatsAppAssistantAutomaticPolicy`, `WhatsAppAssistantDispatchService`, `AiAssistantSubmissionPolicy`, `AiAssistantDispatchService`, `BusinessFormRecordRecorder`, `FormApprovalService`, `FormPublicationAcceptanceService`, `FormPublicationDispatchService`, `FormActionDispatchService`, `FormLifecycleService`, `HelpdeskDispatchService`, `HelpdeskReplyDispatchService` y `UserAdministrationService`). Sumarles un noveno parámetro `IMessageOutbox` rompe `ArchitectureTests`.
- **Propuesta:** Hacer que el encolado en Wolverine ocurra **dentro del repositorio o `DurableMessageStore` de `Infrastructure`** que ya agrega o reprograma la fila de trabajo durable en `ApplicationDbContext` (no está sujeto al límite de `Application.Services` y, además, impide que un llamador guarde trabajo pendiente olvidándose de encolar el mensaje). Usar el puerto de `Application` únicamente donde reemplaza 1-a-1 un `*Signal` existente (como `IHelpdeskDispatchSignal` en `HelpdeskRequestService`) o en servicios con margen de dependencias.

---

### H12 · Detalles de migración en MW2–MW5: reloj de 1 s residual en retención de IA, purga de `QueuedDeliveries`, esperas entre módulos, contador en memoria de relectura y orden por secuencia en ARCA

- **Dónde:** Plan MW tabla filas 3, 6–10, 12, 14, 16 (`líneas 307, 310-320`) y cortes MW2–MW6 (`líneas 348-354`); `AiAssistantRetentionBackgroundService.cs:25-54`; `DeliveryQueueService.cs:17-19`; `FormDocumentRereadBackgroundService.cs:28-31`; `HelpdeskDispatchBackgroundService.cs:44-50, 101`; `ArcaVoucherBackgroundService.cs:23-30`.
- **Gravedad:** **Media**.
- **Qué falla y escenario concreto:**
  1. `AiAssistantRetentionBackgroundService` queda partido entre MW2 (cierre de turnos vencidos) y MW6 (purga horaria), pero hoy su bucle despierta cada **`WorkerPollingSeconds` (1 s)** y además consulta `FindWorkloadAsync` cada **30 s**. Si en MW2 sólo se le quita `ReconcileExpiredBatchAsync`, seguirá girando cada 1 s hasta MW6; y los gauges SQL por timer (`AiAssistantRetentionBackgroundService`, `WhatsAppOutgoingBackgroundService.ObserveWorkloadAsync` cada 60 s y `ArcaVoucherProcessor.ObserveAsync`) seguirían golpeando la base si se dejan en timers.
  2. `DeliveryQueueService` hoy purga `QueuedDeliveries` vencidos al sondear cada 0,5 s; al pasar a Wolverine en MW3, una instalación sin envíos nuevos retendría filas vencidas más de 24 h salvo que MW6 las purgue por reloj.
  3. `FormPublication` ↔ `WhatsAppFlow`, `FormAction` ↔ `WhatsAppOutgoing`, `FormDocumentReread` ↔ `IA` y `HelpdeskDispatch` ↔ `IA` cruzan fronteras de módulos opcionales (`ModuleBoundaryTests` prohíbe que un módulo nombre mensajes de otro). Además, `FormDocumentRereadBackgroundService` guarda `throws` (`MaxThrows = 3`) en un `ConcurrentDictionary` en memoria que en un handler scoped desaparece en cada ejecución; `HelpdeskDispatchBackgroundService` despacha **dos entidades** (`HelpdeskRequest` y `HelpdeskReply`); y `ArcaVoucherBackgroundService` exige **una secuencia fiscal por vez** (`ADR 0028`) seguida de `ProcessDuePdfsAsync`.
- **Propuesta:** En MW2 pasar el intervalo residual de `AiAssistantRetentionBackgroundService` a 60 min hasta MW6 y alimentar los gauges de carga al despachar (sin timers en reposo); en MW6 incluir la purga de `QueuedDeliveries` vencidos; en MW4 y MW5 despertar entre módulos mediante puertos neutrales de `Application/Interfaces/Channels` o `ScheduleAsync` explícito, persistir o delegar a `Envelope.Attempts` el tope `MaxThrows = 3` de `FormDocumentReread`, cubrir `HelpdeskRequest` y `HelpdeskReply` en MW5, y particionar/drenar `ArcaVoucher` por secuencia fiscal encadenando el paso de PDF tras confirmar el CAE.

---

### H13 · Conservar `RetrySchedule` y la regla `Raw_sql_only_reads_locks_or_notifies` al retirar AV1 en MW1

- **Dónde:** Plan MW1 (`línea 341`); commit `6e05bbdf` (`Domain/Common/RetrySchedule.cs`, `TransactionBoundaryTests.cs:346-370`).
- **Gravedad:** **Baja**.
- **Qué falla y escenario concreto:** Si «sacar la pieza de AV1» se aplica revirtiendo `6e05bbdf` entero, se pierden `RetrySchedule` (que ya resuelve con tests unitarios la escala exponencial, el límite de intentos y la vigencia `Validity` pedida por el plan MW en `línea 332`) y `TransactionBoundaryTests.Raw_sql_only_reads_locks_or_notifies` (que protege contra escrituras en SQL crudo en nuestro código sin afectar el SQL interno de los paquetes NuGet de Wolverine y Hangfire).
- **Propuesta:** Retirar en MW1 únicamente `Infrastructure/Persistence/WorkNotices/*`, sus tres clases de tests en `Api.IntegrationTests/Persistence` y `WorkListenerTests.cs`, conservando `RetrySchedule` (con comentario actualizado al ADR 0039) y la regla de SQL crudo en `TransactionBoundaryTests`.

---

### H14 · Impacto de `/health` cada 10 s y del job de catálogos externos cada 5 min sobre la medición de tarifa quieta en MW7

- **Dónde:** ADR 0039 §Consecuencias (`líneas 72-73`) y Plan MW6/MW7 (`líneas 315, 357, 360`); `docs/deploy/provision-azure.sh:245`; `src/ArquitecturaBase.ServiceDefaults/CachedHealthCheckService.cs:14`.
- **Gravedad:** **Baja**.
- **Qué falla y escenario concreto:** En Azure Container Apps el probe `Readiness` llama a `GET /health` cada **10 s** y `CachedHealthCheckService` cachea sólo **2 s**, ejecutando hoy `SELECT 1` en Postgres, `PING` en Redis y `HelpdeskHealthCheck` seis veces por minuto. Si el chequeo de salud que agrega MW7 suma consultas SQL sin caché sobre `wolverine.*` y `hangfire.*`, o si el job de `Catálogos externos` en Hangfire corre cada 5 min haciendo trabajo innecesario en instalaciones sin catálogos externos, pueden empujar el CPU o `RxBytes` por encima del umbral de tarifa quieta (`< 0,01 vCPU` y `< 1.000 B/s`).
- **Propuesta:** Que el health check de MW7 verifique estado en memoria del runtime/servidor o cachee su consulta ≥ 60 s, que el job de catálogos externos salga en una consulta `EXISTS` liviana cuando no haya catálogos vencidos, y que MW7 mida las cuatro métricas por minuto de Container Apps (`Requests`, `CpuPercentage`, `RxBytes`, `Replicas`). *(Nota para MW7: el test de arquitectura contra esperas fijas no debe marcar `HelpdeskRequestService.WaitForTicketAsync`, que espera hasta 5 s dentro de un `POST` activo y nunca corre en reposo, ni los dos workers en memoria #15 y #18 que esperan en `ChannelReader.ReadAllAsync`).*

---

## 3. Qué tests necesita cada corte (MW1 a MW8) para probar que nada se pierde ni se duplica

Además de `dotnet build` sin advertencias y `Domain.UnitTests`, `Application.UnitTests` y `ArchitectureTests` enteros en cada corte:

| Corte | Tests indispensables contra pérdida y duplicación |
|---|---|
| **MW1** (`AB-294`) | **Arquitectura:** (1) ningún handler usa middleware transaccional de Wolverine ni `SaveChangesAndFlushMessagesAsync`; (2) inventario explícito 1-a-1 de handlers en `Infrastructure` que inyectan sólo una interfaz de servicio (sin `DbContext` ni repositorios); (3) records de mensaje sólo con ids (`Guid`/enums/enteros, sin `string` libre ni PII); (4) `ModuleBoundaryTests`, `ControllerServiceRepositoryTests` y `PersistenceRegistrationTests` verdes con `TypeLoadMode.Static`.<br>**Integración (PostgreSQL real):** (1) commit en `IUnitOfWork` procesa el mensaje en el acto (< 1 s, sin esperar el ciclo de 30 s); (2) rollback (`Result.Failure` con `OnSuccess` y excepción) **no** guarda envelope ni despacha en memoria, tampoco si luego corre una segunda `ExecuteInTransactionAsync` exitosa en el **mismo scope**; (3) dos `ExecuteInTransactionAsync` exitosas seguidas en el **mismo scope** vacían **ambos** mensajes (cubre `MultiFlushMode`); (4) envelope insertado en `wolverine_incoming_envelopes` antes de levantar un segundo host (simulando caída entre `CommitAsync` y `FlushOutgoingMessagesAsync`) se recupera al arrancar sin duplicar; (5) mensaje `ScheduleAsync` sale al cumplirse su hora; (6) `MigrationsTests` y dos `ApiFactory` en paralelo con Hangfire registrado sin pisarse `JobStorage`. |
| **MW2** (`AB-295`) | **Integración WhatsApp + IA:** (1) webhook entrante → asistente → respuesta saliente sin avanzar relojes de sondeo, comparando `WhatsAppAssistantLatencyIntegrationTests` antes y después; (2) **orden por chat:** tres mensajes al mismo contacto salen en orden FIFO estricto con 6 s entre ellos y respuestas antes que `IsNotice`, sin bloquear mensajes de un segundo contacto en paralelo, **también cuando el primer mensaje falla transitoriamente y espera reintento de 30 s**; (3) **no duplicar lo incierto:** timeout/corte durante POST a Meta o durante un paso de proveedor LLM deja `Uncertain` / reconcilia fence y hace **exactamente 1 intento**; (4) concurrencia máxima de 4 turnos de IA simultáneos y cierre exacto de turno vencido programado; (5) coexistencia sin `131056` con un envío de `WhatsAppSenderBackgroundService` al mismo teléfono. |
| **MW3** (`AB-296`) | **Integración Correo + Acceso WhatsApp:** (1) código de ingreso e invitación salen al confirmar la transacción, y un rollback no envía nada; (2) falla SMTP transitoria (`4xx` / conexión) reprograma con `RetrySchedule` sin duplicar; falla `5xx` cierra definitivo; corte durante el cuerpo SMTP marca invitación `Uncertain` y **nunca reenvía**; (3) **vigencia:** código de ingreso cuyo reintento cae después de su `ExpiresAtUtc` se descarta como vencido y **no sale tarde**; (4) apagado del host antes del cuerpo devuelve a pendiente y el nuevo arranque lo envía una sola vez. |
| **MW4** (`AB-297`) | **Integración Formularios + Flows:** (1) captura/aprobación ejecuta cadena de acciones con `DependsOnRunId` en orden (`GeneratePdf` con reconciliación `WriteOnce` sin duplicar blob, `SendCopy` encolando un solo correo, `NotifyAuthor`/`NotifyRole` encolando un solo WhatsApp por destinatario); (2) publicación de formulario atraviesa `BusinessForms` → `WhatsAppFlow` (`Create` → `Upload` → `Publish`) sin acoplar módulos y sin repetir un `Create` incierto en Meta (inspecciona antes de crear); (3) **retiro de Flow:** se retira al cambiar el formulario, al completarse la última sesión abierta **y también al vencer por reloj (`ExpiresAtUtc`) una sesión que nadie respondió**; (4) `FormDocumentReread` excluye un documento que lanza 3 veces seguidas sin trabar el resto de la propuesta. |
| **MW5** (`AB-298`) | **Integración Soporte + ARCA:** (1) alta de pedido y de respuesta/adhesión crean un solo issue/comentario en Jira (con búsqueda por clave/marcador ante intento incierto, cero duplicados con dos hosts/reintentos) y esperan clasificación de IA sin sondeo fijo; (2) **anti-realimentación:** Jira caído (`500`/timeout) durante el handler de Wolverine **no genera ningún pedido «Sistema»** en `HelpdeskFailureLoggerProvider`; (3) emisión de comprobantes ARCA mantiene numeración secuencial estricta por punto de venta/tipo, concilia con ARCA antes de reenviar un intento incierto y genera el PDF inmediatamente después del CAE; (4) `HelpdeskFailure` (#15) y `ArcaCompanyRobot` (#18, clave fiscal sólo en memoria) siguen operando en memoria sin pasar por tablas de Wolverine ni Hangfire. |
| **MW6** (`AB-299`) | **Integración Hangfire + Panel:** (1) cada uno de los 8 jobs recurrentes corre registrado sin parámetros con PII, es idempotente si corre dos veces seguidas, purga también `QueuedDeliveries` vencidos y sanitiza excepciones en `hangfire.state`; (2) **panel `/hangfire`:** `401` sin sesión, `403` con usuario autenticado sin el permiso, `200` con cookie `IdentityConstants.ApplicationScheme` y permiso (e invalidación inmediata al revocar sesión / cambiar `SecurityStamp`), CSP válida que permite cargar los scripts del panel sin abrir `'unsafe-inline'` en el resto de la app, no cae en `index.html` (`SpaHostingTests`) y no recibe `429` de `GlobalRequestLimits`. |
| **MW7** (`AB-300`) | **Arquitectura, Salud y Operación:** (1) test de arquitectura que prohíbe `BackgroundService` propios con bucles de `Task.Delay` / `PeriodicTimer` de sondeo (con casos de control positivo y negativo, permitiendo únicamente los dos lectores de `Channel` en memoria #15 y #18); (2) `/health` en `Healthy` normal y `Degraded` ante falla de mensajería/cola sin degradar `/alive`; (3) test de privacidad de logs en `Information` verificando 0 líneas por vuelta ociosa tras quitar el parche `Warning` de las 4 categorías; (4) verificación en Azure dev de las 4 métricas por minuto de Container Apps (`Requests`, `CpuPercentage`, `RxBytes`, `Replicas`) y volumen en Log Analytics. |
| **MW8** (`AB-301`) | **Integración Multitenant (varias réplicas + RLS):** (1) arranque limpio bajo rol `mt_app` (sin DDL en runtime) y `TenantIsolationModelValidator` en verde; (2) **aislamiento RLS:** un handler de la Organización A nunca lee ni modifica filas de la Organización B, y falla cerrado si la organización está suspendida; (3) **dos réplicas activas (`DurabilityMode.Balanced`):** mensajes simultáneos del mismo chat de WhatsApp en dos hosts salen en orden, sin duplicarse y respetando los 6 s; (4) **reparto justo (*noisy neighbor*):** mientras la Organización A tiene 1.000 mensajes de difusión en cola, un código de ingreso y una respuesta de chat de la Organización B salen en segundos sin esperar detrás del lote de A; (5) `/hangfire` accesible sólo para un operador de Plataforma (`403`/`404` para `TenantAdmin` B2B y `Consumer` B2C). |

---

## 4. Lo no verificado

De acuerdo con las reglas de AB-293, queda marcado explícitamente como **«no verificado»** lo que no puede comprobarse en una revisión estática de sólo lectura sin instalar paquetes ni tocar Azure:

1. **Comportamiento en ejecución de `Hangfire.PostgreSql 1.21.1` sobre `Npgsql 10.0.3` y `PostgreSQL 18.3` («no verificado» en runtime):** se verificó en metadatos públicos del paquete que `Hangfire.PostgreSql 1.21.1` exige `Npgsql >= 6.0.0` sin cota superior y que su DDL usa `timestamp`/`timestamptz` (no `date`/`time`), pero sin editar `Directory.Packages.props` ni ejecutar el contenedor con el binario cargado no se verificó que sus consultas internas con `Dapper` / `Dapper.AOT` no emitan advertencias o errores de mapeo bajo `.NET 10` + `Npgsql 10.0.3`. Se valida en el primer test con Testcontainers de MW1.
2. **Sobrecarga por defecto sin parámetro de esquema y marca `ExcludeFromMigrations` en el IL exacto de `WolverineFx.EntityFrameworkCore 6.67.0` («no verificado» a nivel de binario):** la documentación oficial muestra el uso de `MapWolverineEnvelopeStorage("wolverine")` y `ExcludeFromMigrations()`, pero al no estar descargado el paquete `6.67.0` en el entorno local no se inspeccionó por reflexión qué esquema asigna la sobrecarga sin argumentos ni los nombres exactos de propiedad/columna expuestos a `ApplicationDbContext.Model`. Pasar `"wolverine"` explícitamente en ambos lados y comprobarlo con `MigrationsTests` en MW1 cierra este punto.
3. **Paso efectivo de la Container App a tarifa quieta en Azure (`< 0,01 vCPU` y `< 1.000 B/s`) con Wolverine cada 30 s, Hangfire cada 60 s y el probe `Readiness` de `/health` cada 10 s («no verificado»):** depende de la telemetría real del hipervisor y red interna de Azure Container Apps; sólo puede confirmarse en Azure dev durante MW7 con las cuatro métricas por minuto de la plataforma.

---

## Referencias oficiales consultadas

- **Wolverine (`WolverineFx` / `WolverineFx.EntityFrameworkCore` / `WolverineFx.Postgresql` 6.67):**
  - Integración transaccional con EF Core, `IDbContextOutbox<T>`, `MapWolverineEnvelopeStorage` y `MultiFlushMode`: <https://wolverinefx.net/guide/durability/efcore.html>
  - Persistencia en PostgreSQL, `DurabilityMode.Solo` / `Balanced` y `ScheduledJobPollingTime`: <https://wolverinefx.net/guide/durability/postgresql.html> y <https://wolverinefx.net/guide/durability/managing.html>
  - Colas locales durables y mensajería secuencial particionada (`PartitionedSequentialMessaging` / `GlobalPartitioned`): <https://wolverinefx.net/guide/messaging/transports/local.html> y <https://wolverinefx.net/guide/messaging/partitioning.html>
  - Políticas de errores (`RetryWithCooldown`, `ScheduleRetry`, `IDeadLetters` / `wolverine_dead_letters`): <https://wolverinefx.net/guide/handlers/error-handling.html> y <https://wolverinefx.net/guide/durability/dead-letters.html>
  - Generación de código estática (`TypeLoadMode.Static`, `DisableConventionalDiscovery`, `ServiceLocationPolicy`, `RunJasperFxCommands`): <https://wolverinefx.net/guide/codegen.html> y <https://wolverinefx.net/guide/handlers/discovery.html>
  - Código fuente y release 6.67 / migración Npgsql 11 en v7: <https://github.com/JasperFx/wolverine>
- **Hangfire 1.8 y `Hangfire.PostgreSql` 1.21:**
  - Configuración ASP.NET Core, `BackgroundJobServerOptions` (`SchedulePollingInterval`, `HeartbeatInterval`, `WorkerCount`) y autorización del Dashboard (`IDashboardAsyncAuthorizationFilter`): <https://docs.hangfire.io/en/latest/configuration/using-dashboard.html> y <https://docs.hangfire.io/en/latest/background-processing/configuring-degree-of-parallelism.html>
  - `Hangfire.PostgreSql` 1.21 (`PostgreSqlStorageOptions`, `QueuePollInterval`, `PrepareSchemaIfNecessary`, dependencias Npgsql): <https://github.com/hangfire-postgres/Hangfire.PostgreSql> y <https://www.nuget.org/packages/Hangfire.PostgreSql/1.21.1>
- **Npgsql 10 y Azure Container Apps:**
  - Notas de versión Npgsql 10.0: <https://www.npgsql.org/doc/release-notes/10.0.html>
  - Facturación activa vs. tarifa quieta en Azure Container Apps: <https://learn.microsoft.com/azure/container-apps/billing>

---

## Veredicto de Claude (2026-12-07, con MW1)

Cada hallazgo se verificó contra el código de Wolverine 6.67.1 (etiqueta `V6.67.1` de su repositorio) y contra el nuestro.
Lo aplicado entró con MW1 ([AB-294](https://ezequielellena0003.atlassian.net/browse/AB-294)) y quedó en la
[enmienda del ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md). Lo de los cortes siguientes está
en [el plan](../plans/2026-11-27-produccion-por-cliente.md#lo-que-dejó-la-revisión-de-antigravity).

| Hallazgo | Veredicto | Qué se hizo o dónde queda |
|---|---|---|
| H1 | Confirmado, y vale también para `MessageContext`: `beginFlushAsync` ignora el segundo vaciado (`OnlyOnce`), y `ClearAllAsync` deshace la transacción en la que se enlistó, que es la nuestra. | Aplicado. El outbox junta lo publicado y lo guarda justo antes del commit, con un contexto nuevo por unidad de trabajo; lo libera fuera del `try` y lo descarta sin tocar la transacción. Tests: dos unidades en un scope (en rojo y después en verde), lo deshecho y lo que lanza en el mismo scope, y la caída. |
| H2 | Confirmado `EnsureCreated`. Lo de `MigrationsTests` y `ExcludeFromMigrations` no aplica: EF no mapea los envelopes, y se sacó `WolverineFx.EntityFrameworkCore`. | `ApiFactory.CreateSchemaAsync` crea el esquema antes del host; lo usan el arnés, `RedisSeedTests` e `InitialAdminSignInTests`. `JobStorage.Current` pasa a MW6 con Hangfire. |
| H3 | Confirmado: con `Auto`, la primera corrida escribió el código en `src/ArquitecturaBase.Api/Internal/Generated`, nombrando un tipo de los tests, y el build siguiente no compilaba. `WolverineFx.Postgresql` ya estaba. | `TypeLoadMode.Dynamic`: en memoria, sin escribir nada (verificado). `Static` se revisa en MW2. |
| H4 | Confirmado: el proveedor ignoraba sólo Soporte, EF Core y Npgsql. | Aplicado en MW1: ignora `Wolverine*`, `JasperFx*` y `Hangfire*`, con su test. El titular decidió que la cola de errores no tenga pantalla por ahora: `/health` avisa si tiene algo. Que ninguna fila quede colgada es la regla de errores de MW2 a MW5. |
| H5 | Confirmado: al arrancar, Solo llama a `ReleaseAllOwnershipAsync()` y retoma todo, también lo que la revisión vieja tiene en memoria. | MW1 lo deja escrito (ADR, punto 5, y `Messaging/AGENTS.md`): los handlers toleran repetirse y la reserva de la fila sigue. La lease de Redis por teléfono es de MW2. El titular decidió no cubrir la convivencia: es muy improbable. |
| H6 | Para MW8. No se verificó contra el multitenant en esta pasada. | En el plan, MW8. |
| H7 | Para MW2. Es diseño: una señal por contacto que drena nuestra tabla. | El titular eligió el aviso por contacto. |
| H8 | Para MW4. | En el plan. |
| H9 | Para MW6. | En el plan. |
| H10 | Confirmado en parte: la cola de errores guarda la excepción en claro. `PersonalDataRetentionTests` no aplica hoy, porque EF no mapea esas tablas. | Aplicado: la cola de errores vence (`DeadLetterQueueExpirationEnabled`, 10 días) y `MessagingBoundaryTests` exige mensajes con sólo ids, enums y números. Que ningún handler deje escapar el texto de terceros es la regla de MW2 a MW5. |
| H11 | Confirmado el límite de 8 dependencias. El número de servicios en el tope no se verificó. | Para MW2: el encolado reemplaza un `*Signal` o va en el repositorio que agrega la fila. |
| H12 | Para MW2 a MW6. | En el plan. |
| H13 | Descartado: `RetrySchedule` se borró en `2aee227b` porque nadie lo usa y los reintentos largos se programan en Wolverine. La regla del SQL crudo sigue. | Si un corte lo necesita, se recupera de `6e05bbdf`. |
| H14 | Para MW7. | En el plan. |

**Lo que agregó la verificación:**
- `DurabilityMetricsEnabled` viene en `true` y consulta la base para contar mensajes: se apagó.
- En Solo, lo guardado y no liberado queda a nombre del nodo 1 y la revisión de 30 s no lo toca: lo retoma el próximo
  arranque. Lo prueba `A_message_saved_but_not_released_before_a_crash_is_handled_after_a_restart`, con un host nuevo.

**Lo no verificado del informe:**
1. Hangfire sobre Npgsql 10 queda para MW6.
2. `MapWolverineEnvelopeStorage` no aplica.
3. La tarifa quieta se mide en MW7.
