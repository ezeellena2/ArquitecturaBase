# LiveNotices: avisos en vivo post-commit por SSE

`LiveNoticesRegistration` registra las opciones `LiveNotices`, el despachador en memoria `LiveNoticeHub` (`ILiveNoticeHub`) y el outbox transaccional `LiveNoticeOutbox` (`ILiveNoticeOutbox`) para instalaciones single-replica ([ADR 0043](../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md)).

## Al modificar

- Se publica, refresca permisos o desconecta cuentas únicamente dentro de `IUnitOfWork.ExecuteInTransactionAsync` (`CurrentTransaction` abierta); `UnitOfWork` descarta lo acumulado en `RollbackAsync` y lo libera después de `CommitAsync`.
- Ningún aviso transporta datos personales ni payloads de negocio: solo `{ type, id }` (`Guid?`). Los logs registran únicamente `UserId`, conteos de conexiones y motivo de cierre.
- `LiveNoticeHub` mantiene hasta 5 conexiones por cuenta (desplazando a la más vieja con `event: replaced`), rechaza con `LiveNoticeErrors.TooManyConnections` (`429`) al superar `MaxConnectionsTotal`, usa colas acotadas que colapsan en `event: resync` sin bloquear al publicador y cierra al vencer `exp` o en `ApplicationStopping`.

## Referencias

- [ADR 0043](../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) y [diseño de avisos en vivo](../../../docs/reviews/2026-12-08-antigravity-avisos-en-vivo.md).
- [Tests del hub y del endpoint SSE](../../../tests/ArquitecturaBase.Api.IntegrationTests/LiveNotices).
