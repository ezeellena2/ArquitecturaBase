# Jobs: Hangfire para los procesos por reloj

`JobsRegistration` registra Hangfire sobre el esquema `hangfire` de PostgreSQL ([ADR 0039](../../../docs/decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), MW6): limpiezas periódicas, catálogos externos y avisos horarios. Lo que se prende al guardar va en [`../Messaging/`](../Messaging/AGENTS.md) con Wolverine.

## Al modificar

- **Almacenamiento y logs por DI (`H2`):** `JobStorage` (`new PostgreSqlStorage(new NpgsqlConnectionFactory(...), ...)`) e `ILogProvider` (`ResilientHangfireLogProvider`, que mantiene una pila de fábricas vivas y retira sólo la del contenedor que se cierra) se registran antes de `AddHangfire`, y los filtros con un `IJobFilterProvider` propio del contenedor. Prohibido leer o escribir `JobStorage.Current`, `GlobalConfiguration.Configuration`, `GlobalJobFilters.Filters` o `RecurringJob.*` (`JobsBoundaryTests`): se pisan entre hosts de tests en paralelo.
- **Servidor mínimo (`H9`):** `QueuePollInterval` y `SchedulePollingInterval` van en 1 min, `WorkerCount = 1` y latido de 5 min. `Hangfire:RunServerInBackground` lo apaga por defecto en `ApiFactory`.
- **Registro al arrancar (AB-318, M2):** después de `ApplicationStarted`, el registrador quita obsoletos y actualiza por ID. Una falla transitoria se repite hasta completar, con esperas cancelables de 5, 15, 30 y 60 s y después cada `DistributedLockTimeout` (5 min). Un lock que nadie soltó (`DistributedLockTimeoutException`, el de un proceso que murió) espera ese plazo de una vez: antes no vence. Desde el arranque y mientras falte, `HangfireRegistrationHealthCheck` (`hangfire-registration`, sin el tag `live`, sólo donde corre el servidor) deja `/health` en Degraded. Una falla permanente se registra como error con el tipo de excepción y queda Degraded hasta el próximo arranque.
- **Vueltas ociosas (M1, AB-328):** un job sin nada que hacer no escribe en Information. Su servicio usa `OperationLog.RunRoundAsync` (inicio y fin en Debug) y escribe en Information sólo lo que hizo. `WolverineHealthTests` dispara cada recurrente en reposo y exige cero líneas.
- **Privacidad y errores (`H10`):** cada job implementa `IHangfireRecurringJob`, se suma con `TryAddEnumerable` desde su área o módulo, devuelve `Task` sin valor y recibe sólo `CancellationToken` (sin argumentos con datos personales). Toda vuelta pasa por `HangfireJobRunner`, y `SanitizedFailedStateFilter` con `HangfireJobExpirationFilter` impiden que `hangfire.state` guarde mensajes o pilas de excepciones de terceros.
- **Idempotencia:** dos corridas seguidas de cualquier job no duplican efectos ni rompen estado; cada paso abre su propio scope.
- **Configuración por instalación:** cada tarea declara el horario original y se registra con `ConfigurableHangfireJob<TJob>`. El registrador aplica la política de `SystemSettings` al arrancar y al recibir el aviso de configuración guardada. El mismo modo se comprueba al ejecutar. El catálogo toma los jobs de DI, incluidos los módulos instalados.

## Referencias

- [ADR 0039](../../../docs/decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) y el panel en [`Api/Hosting`](../../ArquitecturaBase.Api/Hosting/AGENTS.md).
- [Pruebas de jobs](../../../tests/ArquitecturaBase.Api.IntegrationTests/Jobs/HangfireJobsTests.cs).
