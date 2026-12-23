# ADR 0048: código propio de cada empresa dentro de la aplicación

## Estado

**Aceptada**, 2026-12-15, AB-283 y AB-291. El titular eligió «una sola app con una carpeta por empresa» el 07/12 y pidió retomar la definición el 15/12. La [comparación de alternativas](../reviews/2026-12-07-antigravity-codigo-por-empresa-comparacion.md#recomendación-para-este-caso-concreto) respalda esa opción. El armado y la composición por instalación están programados desde el 23/12/2026 ([guía](../guides/codigo-propio-de-una-empresa.md)); las tablas, las pantallas y la publicación, [pendientes](../plans/2026-11-27-produccion-por-cliente.md#etapas-de-implementación).

## Contexto

El [ADR 0040](0040-modulos-habilitados-por-instalacion.md) habilita módulos comunes por instalación. Hay reglas, pantallas e integraciones exclusivas que revelarían el negocio si entraran en los repositorios, pruebas o artefactos públicos. Cada instalación ya tiene su propia aplicación y base de datos.

## Decisión

La capacidad reutilizable va a la plantilla desde el primer pedido. Lo exclusivo vive en una carpeta por empresa de un único repositorio privado y se compone en un armado privado de la misma aplicación, con activación explícita sólo para la instalación autorizada.

## Consecuencias

- El núcleo y el front públicos compilan por sí solos. El armado privado fija los commits probados de ambos, incorpora módulos y pruebas en un espacio aislado y promueve por huella el paquete que pasó por dev, con aprobación del titular (PR3).
- El módulo comparte sesión y diseño. Sus textos, permisos, rutas, recursos de navegador, trabajos, datos y migraciones se aíslan. Apagado, tampoco se pueden descargar sus recursos por URL directa. La imagen contiene código privado y sólo puede quedar en infraestructura de confianza del operador.
- Cada módulo tiene su contexto, esquema e historial de migraciones en la base de la instalación. Participa en la misma transacción cuando una operación escribe en ambos contextos.
- La documentación para cada empresa tiene un origen privado delimitado, un sitio, una identidad visual y controles de lectura propios. La revisión interna y los secretos quedan fuera de la publicación.
- El armado privado consume recursos de CI. Antes de promover hay que verificar la aprobación efectiva, el aislamiento entre instalaciones y la recuperación. El pase a multitenant requiere otra decisión.

**Cómo se integra (23/12/2026, AB-377 y AB-378).** `Program` tiene un punto explícito y vacío; el armado privado agrega ahí los módulos de
su manifiesto, en una copia aparte, sin tocar un archivo público ni buscar nada por carpeta. La asignación de cada módulo a sus
instalaciones queda dentro del paquete y la instalación dice quién es con `Installation:Id`. Se eligió así, y no con otra variable de
entorno, porque prender el módulo de otra empresa tiene que fallar aunque quien despliega se equivoque de variable. Un desajuste corta el
arranque en lugar de ignorarse: la revisión anterior sigue atendiendo y el error se ve.

## Alternativas descartadas

- **Rama o copia por empresa.** Obliga a repartir cada corrección común entre variantes.
- **Núcleo público con carpetas de clientes.** Expone fuentes, historial y artefactos.
- **Servicio independiente por defecto.** Duplica despliegue, sesión e integración para una necesidad que cabe en la misma app. Revisar si una dependencia, el aislamiento exigido o la escala lo justifican.
- **Ocultar el menú.** Deja accesibles rutas y archivos y permite ejecutar trabajos ajenos.
