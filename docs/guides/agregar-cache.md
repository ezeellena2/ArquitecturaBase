# Agregar una lectura cacheada

Antes de modificar un consumidor, leé las instrucciones de su área y de [Infrastructure/Caching](../../src/ArquitecturaBase.Infrastructure/Caching/AGENTS.md). Si agregás un adaptador de área, documentá clave, revisión, TTL, descarte y prueba de concurrencia con la [receta de instrucciones por carpeta](instrucciones-por-carpeta.md).

Redis es el único caché de datos compartidos ([ADR 0009](../decisions/0009-redis-como-unico-cache-de-datos.md)). Usá este patrón para cada área nueva, también dentro de un módulo opcional. Primero justificá la lectura que conviene cachear: el uso de Redis no obliga a cachear toda entidad o listado.

1. **Definí proyección, clave y TTL.** Usá DTOs o valores serializables con `System.Text.Json`, nunca entidades seguidas ni `IQueryable`. La clave lógica `RedisCacheKey` vive en Infrastructure e incluye todos los filtros, tenant y cultura que cambian el resultado. Termina en `:v<N>`, que se incrementa al cambiar el formato de esa proyección. No lleva secretos ni `{`/`}`. El adaptador agrega prefijo, `v1` de su envoltorio y un hash tag común a datos y lease, compatible con Redis Cluster.
2. **Leé desde un scope nuevo.** El lector usa `RedisCache.GetOrCreateInOwnScopeAsync<TReader,TState,TValue>`. La fábrica resuelve su dependencia en el scope del adaptador, con cultura invariable y sin contexto de la petición. El estado lleva identificadores y filtros, nunca contextos, entidades seguidas ni servicios del llamador. Debe respetar el token. No hay un `Set` público ni se escribe con `IConnectionMultiplexer` desde el área. Si la fábrica puede devolver la falla de un proveedor externo, pasá `keep`: lo que no acepta se devuelve sin guardar y el próximo fallo vuelve a leer, como en `ArcaRegistryCache`. Esa lectura atrapa `RedisCache.FillWaitTimeoutException` antes que `IsUnavailable`: devuelve lo que ya leyó su fábrica o «no disponible», sin volver a llamar al proveedor ni avisar de Redis.
3. **Definí el descarte.** Un servicio que escribe consume un puerto del área en `Application/Interfaces/Integrations/Caching`, como `ISystemSettingsCache`. Su adaptador delega en `RedisCache.RemoveAsync`. El servicio lo llama después de `ExecuteInTransactionAsync` y solo con un resultado confirmado. El lector no invalida.
4. **Elegí la coherencia.** El descarte elimina dato y lease atómicamente: una fábrica anterior puede devolver su lectura vieja, pero no publicarla después del descarte. Los datos de seguridad no se cachean: los permisos se leen de la base en cada pedido ([ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)). Si un dato cacheado no puede atrasarse, la clave lleva una revisión confirmada, para que una eliminación fallida después del commit no resucite lo viejo. Para datos que admiten atraso, documentá el TTL máximo durante una caída. Si el dato cambia por seed, invalidá también después de ese commit.
5. **Probalo con Redis real.** Usá dos hosts con conexiones independientes que compartan base y prefijo. Cubrí hit, TTL, descarte desde otra instancia, múltiples misses, rollback y fábrica tardía. Para revisiones, tanto agregado como revocación. Decidí también qué hace la lectura con Redis caído: si la operación puede seguir sin él, leé la base sin cachear cuando `RedisCache.IsUnavailable` reconoce la excepción, como `SystemSettingsReader`, y probalo con Redis apagado (`RedisFailureTests`). `CacheBoundaryTests` impide proveedores locales y escrituras directas fuera del adaptador; las invalidaciones funcionales las prueba tu área.
6. **Registrá y documentá.** El adaptador técnico se registra en el DI dueño; los repositorios y lectores, solo en `PersistenceRegistration`. Application y Domain no agregan Redis. Documentá claves, TTL e invalidaciones en las reglas del área. Corré build sin advertencias y todos los tests con Docker.

## Ejemplo existente

`SystemSettingsReader` comparte la instantánea de ajustes durante 300 segundos y usa una fábrica con su propio contexto.

```csharp
cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, SystemSettingsSnapshot>(
    SystemSettingsCache.SnapshotKey, 0, static (db, _, ct) => ReadSnapshotAsync(db, ct),
    TimeSpan.FromSeconds(300), cancellationToken);
```

`SystemSettingsService.UpdateSectionAsync` confirma primero y después llama a `ISystemSettingsCache.InvalidateAsync`.
El contexto del ejemplo lee una configuración singleton. Las consultas de negocio de cada área siguen detrás de sus lectores especializados.

## Configuración y fallas

AppHost entrega `ConnectionStrings:cache`. Fuera de Aspire configurá `ConnectionStrings__cache` como secreto. En Azure se usa el ingress TCP interno del entorno dedicado. Cualquier Redis externo a ese entorno usa red privada y `ssl=true`. El presupuesto de memoria y la política de expulsión están en la [guía de despliegue](despliegue.md#redis).

Cifrá en la aplicación las credenciales y los datos personales que formen parte del valor. Derivá de un secreto de la instalación las claves HMAC para identificadores personales. Probá la conducta de respaldo de cada consumidor con Redis real y una falla del proveedor para las lecturas que usan `keep`.

`Caching:KeyPrefix` coincide entre réplicas y difiere entre instalaciones y ambientes. Fuera de Development y Testing es obligatorio: sin él la Api no arranca. En esos dos se deriva de aplicación, ambiente y nombre de la base, y las pruebas derivan el suyo de la base de prueba.

`MaximumPayloadBytes` vale 64 KiB por defecto y tiene un máximo de 256 KiB. Una lectura puede fijar su propio `maxBytes` dentro de ese techo. Un resultado grande se devuelve sin guardar. Si una entrada existente supera el límite o no se puede interpretar, se devuelve la lectura de la fuente y la entrada permanece hasta su TTL. El adaptador registra hasta un aviso por minuto sin incluir el valor.

`LeaseSeconds` vale 15, `WaitSeconds` vale 30 y `RetryMilliseconds` vale 25. El intervalo entre intentos se duplica hasta cuatro veces su valor inicial y se ajusta al azar hasta un 20 %. Conexión y comandos tienen un plazo de 3 segundos. Un dueño que pierde su lease no publica ni libera la de otro. Mientras corre la fábrica, el dueño renueva su lease cada tercio de `LeaseSeconds`: una fuente más lenta que la lease no se vuelve a leer desde otro host (M12; decisión del titular del 2026-12-13, que reemplaza la de no renovarlas). Si el dueño muere, la lease vence a los 15 segundos de su última renovación y otro la toma, así que la fábrica debe ser de solo lectura. La espera total se cancela a los 30 segundos y la fábrica debe respetar esa cancelación; si la espera corta la fábrica, la lease queda hasta vencer, para que nadie repita enseguida una lectura que tardó tanto. Publicar lo que ya se leyó depende sólo de quien llama y del plazo de Redis, no de la espera. Si la espera vence con un llenado en curso, de otro host o el propio que ella corta, el adaptador lanza `FillWaitTimeoutException`: Redis respondió, no es una caída. `IsUnavailable` la incluye, así una lectura de la base sigue en la base; una de un proveedor externo la atrapa antes y responde «no disponible» sin volver a llamarlo, porque la fuente ya pudo recibir la llamada (M12). Una cancelación de la propia fuente sale tal cual, sin convertirse en «Redis no responde».

El mismo adaptador ofrece leases exclusivas para coordinación técnica entre hosts. No almacenan
una proyección ni usan los plazos de llenado anteriores: el consumidor define duración, renovación,
cancelación al perder propiedad y cooldown. WhatsApp usa una clave por HMAC del destinatario,
60 s de TTL y renovación cada 10 s. Si un fallo transitorio impide renovarla, vuelve a intentar cada 3 s mientras queden
más de 12 s del plazo confirmado. La espera de 6 s compartida entre acceso y salida se aplica al liberar un turno usado
para llamar a Meta. En modo Solo se conserva la coordinación del destinatario en memoria durante una caída y la
recuperación de Redis. Si Redis falla al liberar, el turno remoto vence por su TTL y se mantiene la espera local. Los locks y la persistencia de PostgreSQL conservan la reserva de cada envío.

Durante una caída la app sigue (N9, [ADR 0032](../decisions/0032-sin-redis-la-app-sigue.md)): el chequeo de Redis deja
`/health` en Degraded, que responde 200, y `/alive` continúa sano. Los ajustes se leen de la base sin cachear. Las
operaciones que necesitan Redis para su efecto conservan su manejo de fallas.

El descarte post-commit de ajustes y marca es incancelable. Si Redis falla, registra un Warning, devuelve el éxito de la
operación confirmada y el seed termina normalmente. La misma regla de expiración aplica mientras conviven las revisiones
que usan formatos distintos. Las claves anteriores duran hasta 60 segundos y `settings:snapshot:v1` hasta 300 segundos. Un
llenado en curso puede publicar lo que ya leyó durante el resto de su lease. Cada revisión descarta su propio formato y
los aciertos conservan el vencimiento.

Aspire agrega trazas del cliente y el meter `ArquitecturaBase.Caching`: `cache.hits`, `cache.misses`, `cache.factory.duration`, `cache.lease.wait.duration` y `cache.payload.size`. No llevan claves ni datos personales como etiquetas. Un miss que espera a otra instancia puede terminar como hit: los contadores describen ambas etapas.
