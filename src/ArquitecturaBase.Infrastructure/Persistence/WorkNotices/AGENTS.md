# WorkNotices: los workers se enteran por un aviso

Despierta a los workers cuando se guarda su trabajo, sin que pregunten a la base
([ADR 0038](../../../../docs/decisions/0038-los-workers-esperan-un-aviso.md)). `WorkNotice` declara en la configuración de EF
qué trabajos avisa una tabla; `WorkNoticeInterceptor` emite `pg_notify` en la transacción que guarda; `WorkNoticeListener`
escucha con una conexión propia y despierta los `WorkWakeUp` de cada trabajo; `WorkLoop` es el bucle común de un worker, con
su alarma.

## Al modificar

- Una tabla de trabajo declara su aviso con `NotifiesWork`, mirando sólo lo que cambia para su worker, en general el estado y
  las horas: nunca el latido de una reserva ni la marca de «enviando». Mira columnas, no valores: si el estado también marca
  «enviando», mirá la hora del próximo intento.
- El aviso lleva sólo el nombre del trabajo, nunca datos. El trabajo se escribe por EF; el SQL crudo sólo lee, toma locks o
  avisa (`TransactionBoundaryTests`).
- Un worker hereda de `WorkLoop<T>` y declara sus trabajos y sus tablas (`IWorkListener`); `WorkListenerTests` los cruza con el
  modelo. Sin repasos periódicos: lo que vence más tarde va por la alarma de `NextDueAtUtcAsync`.
- Los reintentos usan la escala común de Domain (`RetrySchedule`). Probá con PostgreSQL de verdad: avisa al confirmar, no al
  deshacer, y vuelve a escuchar si se corta.

## Referencias

- [Plan y cortes](../../../../docs/plans/2026-11-27-produccion-por-cliente.md#los-workers-esperan-un-aviso-av-2026-12-06).
- [Pruebas](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Persistence).
