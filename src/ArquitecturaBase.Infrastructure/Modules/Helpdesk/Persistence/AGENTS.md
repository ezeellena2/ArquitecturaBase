# Persistence: el pedido de Soporte

Configuraciones EF y repositorio del módulo `Helpdesk`, sobre `Set<T>()` del contexto único: el contexto no tiene un `DbSet` del módulo, así que cada tabla fija su nombre con `ToTable`. Se registra siempre, aun con la conexión apagada: los pedidos guardados quedan en la base y se envían si se vuelve a prender. Rigen además las guías de [persistencia del núcleo](../../../Persistence/AGENTS.md).

- **`Configurations`:** `HelpdeskRequests`, con índices por (`RequesterUserId`, `CreatedAtUtc`) para «Mis pedidos» y por (`State`, `NextAttemptAtUtc`) para el worker, y `TicketKey` único cuando no es nulo, la última defensa contra dos pedidos con el mismo ticket. `HelpdeskRequestAttachments`, una captura por orden (CHECK de `Position` entre 0 y 4) que borra el pedido en cascada y no deja borrar el `StoredFile` que usa.
- **`Repositories`:** `HelpdeskRequestRepository` (`Add`, que exige la transacción, `GetAsync`, con las capturas, y `GetForDispatchAsync`, la reserva del envío con `FOR NO KEY UPDATE SKIP LOCKED` sin componer, que exige la transacción y no traba las capturas), detrás de `IHelpdeskRequestRepository` de Application.
- **`Readers`:** `HelpdeskRequestReader`, sin seguimiento. `FindAsync` da la fila como la ve quien pidió, con el tipo y el estado en el texto del contrato; la lee el alta mientras espera que el pedido deje de estar «Enviando». `ListAsync` es «Mis pedidos»: los de una persona o los de todos, la búsqueda con `ILIKE` escapado (`LikePatterns`) en los títulos, el tipo y el estado, y `ApplySort` con `Id` como desempate (por omisión `-createdAtUtc`): `ticketNumber` por el número entero con los que no tienen al final, `type` con la mejora antes que el problema, `state` en el orden declarado (Enviando, Recibido, No se pudo enviar) y `requesterName` sobre la copia de la fila. `ListDueIdsAsync` da al envío los pedidos sin recibir que, sin reserva, tienen su intento vencido o cuya reserva venció, el que espera hace más primero; `ListAttachmentFilesAsync`, las capturas en orden con la clave y el tipo de su `StoredFile`; `ExistsFailedAsync`, si hay algún pedido «No se pudo enviar», para `/health`.

## Al modificar

- `AsNoTracking` sólo en lectores; el repositorio devuelve el pedido seguido. Las reglas (largos, reserva, clave del ticket, esperas y estados) son de `HelpdeskRequest` en Domain: acá no se repiten.
- El tipo y el estado se guardan como texto: un valor nuevo se lee en un despliegue y se escribe en el siguiente ([convivencia](../../../../../docs/guides/migracion.md#convivencia-de-versiones)).
- La migración va en la cadena única (`Persistence/Migrations`), con la [guía de migraciones](../../../../../docs/guides/migracion.md).

## Referencias

- [Soporte](../../../../../docs/features/soporte.md#el-pedido) y el [ADR 0036](../../../../../docs/decisions/0036-soporte-como-modulo-opcional.md).
- [Pruebas de persistencia](../../../../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskRequestPersistenceTests.cs).
