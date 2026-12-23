# Puertos de proveedores técnicos

Agrupa contratos de Identity, seguridad, correo, petición, teléfonos, documentos (`Documents`: el Excel y el PDF), descarte de caché y mensajería (el outbox de la unidad de trabajo, ADR 0039). Sus implementaciones viven en Api o Infrastructure según la responsabilidad.

## Al modificar

- Los puertos expresan lo que necesita un caso de uso; no exponer SDKs, Redis, `HttpContext` ni tipos de Identity.
- `Request` se implementa en Api/RequestContext; los demás adaptadores técnicos van en Infrastructure.
- Un caché se consume por el puerto de su área; el descarte se coordina después del commit. Los permisos se consultan por `IPermissionService`, que no tiene caché ni nada que invalidar.
- Los contratos de un canal opcional que debe desconocer el núcleo pertenecen a `Interfaces/Channels`.
- `Assistant/IAssistantCapabilityExecutor` pide una unidad técnica aislada por capacidad y versión exactas; Infrastructure abre el scope. No es un aportante opcional ni autoriza herramientas.

## Referencias

- [Puertos y límites entre capas](../../../../docs/architecture/backend.md).
- [Cómo agregar caché](../../../../docs/guides/agregar-cache.md).
- [Adaptadores de la petición](../../../ArquitecturaBase.Api/RequestContext/AGENTS.md).
