# LiveNotices: avisos en vivo post-commit por SSE

`LiveNoticesRegistration` registra las opciones `LiveNotices`, el despachador en memoria `LiveNoticeHub` (`ILiveNoticeHub`) y el outbox transaccional `LiveNoticeOutbox` (`ILiveNoticeOutbox`) para instalaciones single-replica ([ADR 0043](../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md)).

## Al modificar

- Se publica, refresca permisos o desconecta cuentas únicamente dentro de `IUnitOfWork.ExecuteInTransactionAsync` (`CurrentTransaction` abierta); `UnitOfWork` descarta lo acumulado en `RollbackAsync` y lo libera después de `CommitAsync`.
- Ningún aviso transporta datos personales ni payloads de negocio: solo `{ type, id }` (`Guid?`). Los logs registran únicamente `UserId`, conteos de conexiones y motivo de cierre.
- `LiveNoticeHub` mantiene hasta 5 conexiones por cuenta (desplazando a la más vieja con `event: replaced`), rechaza con `LiveNoticeErrors.TooManyConnections` (`429`) al superar `MaxConnectionsTotal` (el servicio lo pregunta con `CheckCapacity` antes de leer la cuenta), usa colas acotadas que colapsan en `event: resync` sin bloquear al publicador y cierra al vencer `exp` o en `ApplicationStopping`.
- Las señales de cambio que llegan por PostgreSQL se publican en el hub local de cada réplica. Tras recuperar la escucha, `ResyncConnected` indica a las pantallas activas que revisen sus propias operaciones, sin identificadores ajenos.
- Reanudar (M14): el hub recuerda los últimos avisos con su id y una época por proceso, y encola en orden de id bajo su lock, así una pestaña que vuelve con `Last-Event-ID` recibe lo que se perdió. Lo recordado se filtra con los permisos de ahora; un aviso nuevo que no pase por `Publish` o por la relectura de permisos no se puede reanudar. Releer permisos es una consulta para todos los conectados y avisa sólo a quien le cambiaron; a quien no pudo comparar, `system.permissions` le queda guardado para cuando reanude.

## Referencias

- [ADR 0043](../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) y [diseño de avisos en vivo](../../../docs/reviews/2026-12-08-antigravity-avisos-en-vivo.md).
- [Tests del hub y del endpoint SSE](../../../tests/ArquitecturaBase.Api.IntegrationTests/LiveNotices).
