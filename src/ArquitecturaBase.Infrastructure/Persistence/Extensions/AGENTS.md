# Extensions: consultas y locks de PostgreSQL

Reúne paginado y orden, búsqueda, filtros y locks de transacción y de sesión. Son mecanismos técnicos que usan repositorios y lectores.

## Al modificar

- Una extensión se queda en Infrastructure; ningún `IQueryable` sale por un contrato de Application.
- El orden paginado tiene desempate único, deja lo vacío al final, ordena un enum por su declaración y desempata por el orden de siempre de la lista ([regla](../../../../docs/architecture/backend.md#presentación-general-y-precedencia-2026-09-30)). Reutilizá patrones de búsqueda para escapar comodines en vez de concatenar entrada.
- Las claves de advisory lock usan prefijos propios y orden determinista. Un prefijo nuevo se incorpora a sus pruebas y al inventario de límites.
- Los locks de negocio requieren transacción abierta antes de leer. Sólo mensajería y calendario usan locks de sesión en conexiones dedicadas sin pool (ADR 0050).

## Referencias

- [Locks y consultas](../../../../docs/architecture/backend.md).
- [Unicidad y prefijos de locks](../../../../docs/guides/agregar-un-area.md).
- [Pruebas de claves](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Persistence/AdvisoryLockKeysTests.cs).
