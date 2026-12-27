# Api: composición y borde HTTP

`Program.cs` compone capas y ordena el pipeline. `Controllers` adapta casos de uso; `Contracts` define entradas HTTP; `RequestContext` adapta la petición; `Authentication` y `Authorization` conectan sesión y permisos.

## Al modificar

- Los controllers consumen interfaces de servicios de Application. Infrastructure solo se referencia desde `Program.cs` para registrar.
- `Json`, `Localization`, `RateLimiting` y `OpenApi` son componentes del borde: sus opciones comunes se registran en `DependencyInjection.cs`. MVC y HTTP comparten la configuración JSON. La compresión (Brotli o gzip, también por HTTPS) se registra ahí y va en el pipeline dentro de `UseExceptionHandler`.
- `ErrorHandling` traduce resultados y errores del framework; `Hosting` conserva el origen único, los headers y el fallback SPA. Leé su guía antes de cambiar el orden del pipeline.
- Un contrato nuevo preserva cuerpos, status, permisos, rate limit y esquemas OpenAPI; agregá la combinación verbo/ruta al inventario y sus pruebas.
- Los endpoints de OpenIddict y Aspire mantienen sus protocolos. Las rutas de negocio usan controllers MVC.

## Referencias

- [Borde HTTP y pipeline](../../docs/architecture/backend.md).
- [Inventario y contratos HTTP](../../tests/ArquitecturaBase.Api.IntegrationTests/Contracts).
- [Pruebas OpenAPI](../../tests/ArquitecturaBase.Api.IntegrationTests/OpenApiTests.cs).

El rechazo común del rate limiter siempre devuelve Retry-After y retryAfter de al menos un segundo, incluso si el límite de concurrencia no aporta metadata de espera. Mantener el mismo cuerpo ProblemDetails para todas las políticas. Un límite nuevo se suma como política: cada `PartitionedRateLimiter` propio trae un reloj que no para sin gente ([reposo](../../docs/architecture/backend.md#trabajo-en-reposo)).

Los límites de todos los pedidos (`RateLimiting/GlobalRequestLimits.cs`, N6 y EC-1: la ventana por IP de lo anónimo sin política propia, los pedidos a la vez y el tope del cuerpo en Kestrel) van después de `UseStatusCodePages` y **antes** de `UseRequestLocalization` y `UseAuthentication`, así una ráfaga sin `Accept-Language` no toca Redis ni PostgreSQL; sus valores y el porqué están en la [guía de despliegue](../../docs/guides/despliegue.md#límites-de-pedidos). Una ruta que sube archivos declara su tope con `[RequestSizeLimit]` y `[RequestFormLimits]`.
