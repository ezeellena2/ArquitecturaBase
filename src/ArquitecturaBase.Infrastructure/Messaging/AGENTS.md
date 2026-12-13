# Messaging: Wolverine y el outbox de la unidad de trabajo

`MessagingRegistration` arma Wolverine en modo Solo, con colas locales durables sobre el esquema `wolverine`. `MessageOutbox` implementa `IMessageOutbox`: junta lo publicado, lo guarda en la transacción de `UnitOfWork` antes del commit y lo libera al confirmar ([ADR 0039](../../../docs/decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md)).

## Al modificar

- Se publica sólo dentro de `IUnitOfWork.ExecuteInTransactionAsync`; fuera es un error. Con `OnAnyResult`, lo publicado sale aunque el resultado sea un fallo.
- No usar `IDbContextOutbox`, `AutoApplyTransactions`, `[Transactional]` ni `SaveChangesAndFlushMessagesAsync`: confirman por su cuenta o liberan una sola vez por scope (`MessagingBoundaryTests`).
- Un mensaje lleva sólo ids, enums o números. Un handler es un adaptador: una clase pública por mensaje que inyecta una interfaz de servicio y hace una sola llamada. Se suma con `ConfigureWolverine` e `IncludeType` desde el registro de su área, con `AlwaysUseServiceLocationFor` para su interfaz: la implementación es interna y Wolverine 6 no resuelve servicios del scope sin ese permiso.
- Lo que corre de a uno por clave, como la entrada de un contacto, va a colas particionadas (`PublishToPartitionedLocalMessaging` con `GroupBy`) con `ConfigureQueues(q => q.UseDurableInbox().Sequential())`: sin `Sequential`, cada cola corre en paralelo. Lo que espera poco espera en memoria; lo programado (`DelayedFor`) lo suelta la revisión de 30 s.
- Si vence un mensaje durable de un módulo apagado, `DisabledModuleMessageDeferral` usa el hook de Wolverine para conservarlo en la misma cola, estacionado en `ParkedUntil` (año 9999): ninguna revisión lo vuelve a tomar, así que no cuesta escrituras ni logs en reposo. Al arrancar, `DisabledModuleMessageRelease` (desde `DisabledModuleMessagesStartup`) vuelve a programar como vencidos los de módulos prendidos, por tipo y releyendo siempre la primera página (todos tienen la misma hora), con los mensajes programados de Wolverine y sin SQL propio (`TransactionBoundaryTests`). Sigue hasta que se procesan, aunque una revisión vieja con el módulo apagado los vuelva a estacionar, y reintenta una falla pasajera con `disabled-module-messages` en Degraded. El de un módulo que sigue apagado queda quieto (AB-345). La primera pasada deja tres líneas de Wolverine, una en Error («was rescheduled to queue»). La composición del host identifica el módulo por el tipo del mensaje. [ADR 0040](../../../docs/decisions/0040-modulos-habilitados-por-instalacion.md).
- La entrega es al menos una vez, y al arrancar, Solo retoma todo lo guardado: el servicio tolera repetirse con la reserva de su fila. Lo incierto termina bien en el handler y queda en nuestra fila; ninguna excepción de terceros sale con su texto: `SanitizedMessageFailures`, un middleware de todas las cadenas, la relanza como `SanitizedMessageException` con sólo su tipo (M4). Los servicios no sanean por su cuenta, así queda el tipo real; lo prueba `MessageHandlerFailureTests` con todos los `*Handler`.
- El código se genera en memoria (`TypeLoadMode.Dynamic`): `Auto` lo escribe en la carpeta de la Api y `Static` lo pide en el repositorio.
- Wolverine crea su esquema al arrancar, fuera de las migraciones. En los tests, el esquema de EF se crea antes de arrancar el host (`ApiFactory.CreateSchemaAsync`).
- `WolverineHealthCheck` (`wolverine`, sin el tag `live`) cachea 60 s su consulta a `wolverine.wolverine_dead_letters` y degrada `/health` (`Degraded`) si la cola de errores tiene mensajes o si el almacenamiento falla.

## Referencias

- [ADR 0039](../../../docs/decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) y la [revisión de Antigravity](../../../docs/reviews/2026-12-07-antigravity-mensajeria-wolverine.md).
- [Tests del outbox](../../../tests/ArquitecturaBase.Api.IntegrationTests/Messaging/MessageOutboxTests.cs).
