# Infrastructure: adaptadores técnicos

Implementa los puertos de Application: `Persistence` (PostgreSQL), `Messaging` (RabbitMQ y outbox), `LiveNotices` (hub y outbox SSE), `Jobs` (Hangfire por reloj), `Identity` y `Identity/OpenIddict`, `Caching` (Redis), `Emails`, `Phones`, `Security`, `Documents` (Excel y PDF) y `Settings` (seed).

## Al modificar

- Consultas EF de negocio detrás de repositorios o lectores; contexto directo solo en componentes técnicos autorizados.
- Cada adaptador registra lo suyo; persistencia del núcleo solo en `PersistenceRegistration` y cada módulo en su registro.
- Excepciones solo para fallas de infraestructura; las de negocio usan errores y resultados de Domain.
- Un singleton no captura servicios scoped: en caché, workers y tareas de fondo abrí un scope por operación.
- Verificá conducta técnica con integración real; `ArchitectureTests` comprueba las fronteras.

## Referencias

- [Reglas de ubicación y acceso](../../docs/architecture/backend.md).
- [Tests técnicos e integración](../../tests/ArquitecturaBase.Api.IntegrationTests).
