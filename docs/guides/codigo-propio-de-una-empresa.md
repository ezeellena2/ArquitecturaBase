# Código propio de una empresa

Lo que sólo tiene sentido para una empresa vive en un repositorio privado. Un armado aparte lo suma a la aplicación, y se prende sólo en
su instalación ([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md)). Acá está cómo se escribe y cómo se prende; cómo se arma y se
levanta, en la [herramienta](../../harnesses/private-build/README.md).

## Antes de escribirlo

- Si a otra empresa le sirve cambiando valores, va en la plantilla.
- Si es un valor, un texto o una marca, es configuración de la instalación.
- Si al módulo le falta un punto de extensión, se agrega primero en la plantilla, sin nombrar a nadie.

## Escribir el módulo

1. **Elegí su Id**, por ejemplo `Lighthouse`. Nombra sus carpetas, sus rutas y sus errores, se ve desde afuera y no se cambia: no dice qué
   empresa es. Lleva sólo letras.
2. **Un registro por cada capa que tenga** (Domain no lleva): `AddLighthouseApplication(services)`,
   `AddLighthouseInfrastructure(services, configuration)` y `AddLighthouseApi(services)`, en `Lighthouse<Capa>Registration`. El armado los
   llama por ese nombre.
3. **Sumá lo que necesite** con los puntos de extensión de cualquier módulo:

   | Qué | Cómo |
   |---|---|
   | Permisos | `IPermissionCatalogSource`, con sus nombres y descripciones ([receta](permiso-nuevo.md)) |
   | Un reporte | `IReportSource`: la pantalla, el Excel y el PDF los pone la plantilla ([receta](agregar-un-reporte.md)) |
   | Datos de un sistema de la empresa | `IExternalDataReader`, por una conexión de Bases externas ([reglas](../features/bases-externas.md#lecturas-de-un-módulo)) |
   | Textos | `Resources/*.resx` y `.en.resx` del módulo |
   | Errores | `<Entidad>Errors` en su Domain, con códigos que empiezan con el Id, y sus textos en `Resources/Errors.resx` y `Errors.en.resx` del módulo |
   | Trabajo por reloj o aviso | `IHangfireRecurringJob` y `AddNotification` o `AddDispatch`, como los demás módulos |
   | Rutas propias | Controllers en `Controllers/`, con `[HasPermission]` |
   | Su portada pública | `frontend/Landing.tsx`, con export default: la pantalla entera, con el botón a `/login` y el selector de idioma ([reglas](../../../ArquitecturaBaseFront/src/modules/AGENTS.md)) |

4. **Probalo como instalación**: cada prueba levanta la aplicación con `Installation:Id` y su módulo prendido. Las reglas de arquitectura y el
   aislamiento entre instalaciones ya las comprueba la plantilla sobre todo el paquete.

Todavía no puede tener tablas, que se hacen con el primer módulo que guarde datos
([CE-P3](../plans/2026-11-27-produccion-por-cliente.md#ce-p3--transacción-y-migraciones-por-módulo-privado-ab-379)), ni más pantallas propias
que la portada ([AB-380](https://ezequielellena0003.atlassian.net/browse/AB-380)). Los dos módulos inventados de
[`sample`](../../harnesses/private-build/sample/) son el ejemplo completo y el mínimo.

## Prenderlo en su instalación

Tienen que coincidir tres cosas:

| Qué | Quién lo dice | Dónde |
|---|---|---|
| El paquete lo trae | El armado | El manifiesto privado |
| La instalación lo tiene asignado | El operador | `installations`, en el manifiesto. Queda adentro del paquete: no se cambia desde la aplicación ni con una variable |
| La instalación lo prende | El despliegue | `Modules__<Id>__Enabled=true`. Viene apagado |

Un módulo que lee un sistema de la empresa necesita además **Bases externas**, que viene apagada
(`Modules__ExternalDatabases__Enabled=true`), y su conexión cargada en la aplicación.

La instalación sabe quién es por `Installation__Id`, que pone `provision-azure.sh` con su nombre corto.

- **Si no coinciden, no arranca.** Prender el módulo de otra empresa, o uno que el paquete no trae, corta el arranque con el motivo en el
  registro. La revisión anterior sigue atendiendo.
- **Apagado no existe**, tampoco para un administrador: sin rutas (404), OpenAPI, permisos, reportes, trabajos ni avisos.
- La aplicación pública no trae ninguno y funciona igual.
