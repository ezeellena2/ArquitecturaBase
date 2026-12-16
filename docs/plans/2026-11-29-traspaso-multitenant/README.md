# Traspaso 20 al multitenant: Azure, el bot de desarrollo y la marca de cada empresa (2026-11-29)

Autor: una sesión de ArquitecturaBase, a pedido del usuario («documentar todo lo que hicimos, tanto el deploy a Azure como
todo lo relacionado al bot, y los últimos ajustes de la web con los colores»). Destino: ArquitecturaBaseMutitenant y su
front.

## Para qué es

> **Actualización del 16/12/2026.** Para Soporte, usar el [traspaso 21](04-soporte-y-jira.md#traspaso-21--implementación-del-16122026). El diseño de seis fases y las instrucciones del 29/11 se conservan como antecedente. El multitenant ya incorporó las decisiones 304 y 305.

El [traspaso 19](../2026-11-26-traspaso-multitenant/README.md) daba el proyecto por cerrado el 26/11. Esa misma noche
ArquitecturaBase salió a Azure, y en tres días llegaron la producción por cliente, la marca de cada empresa, un bot que
programa desde Jira y el diseño de un soporte para las empresas. Este traspaso trae todo eso.

- **El rango.** Backend `76bca76d..0e8def2c`: 52 commits, del 26 al 29/11, de los que el primero es el 19 mismo. Front
  `45c5115f..52b8a46b`: 16 commits. Los tests y la documentación que no cambian el comportamiento van sólo cuando te
  sirven.
- **Lo nuevo:**
  - el despliegue en Azure, con dev, la producción por cliente y el consumo de cada instalación (01);
  - el bot de desarrollo y Jira como tablero de las tareas (02);
  - la marca de cada empresa, los colores por pieza, el menú que se contrae y la marca de dev (03);
  - el soporte de la app en el Jira del proveedor, diseñado y sin programar (04).
- **El estado** al 29/11 (05) y **diez preguntas** nuevas, de la 90 a la 99 (06).
- **No es código para copiar** (tu decisión 18), y tus tableros son tuyos (tu decisión 108).

## Reglas para leerlo

1. **Va encima del 16, el 17, el 18 y el 19,** que todavía no incorporaste. Seguí las tandas del 15 y sumá cada archivo de
   este en la tanda que dice la tabla de abajo.
2. **Manda lo más nuevo.** Si este dice distinto que un traspaso anterior, vale este. Si choca con las fuentes que cita cada
   archivo (`docs/deploy/`, `docs/features/`, los ADR o `docs/design/` del front), valen esas.
3. **Lo que deja viejo:**
   - del 04 del 19, que el proyecto quedó cerrado y que el primer despliegue en Azure estaba pendiente: el 05 de este suma
     lo que cambió;
   - del 19 y de los anteriores, lo que digan sobre tickets en el Jira de cada empresa: lo reemplaza Soporte (04);
   - «Dónde está el multitenant» y el prompt del README del 19: los reemplazan los de este.
4. **Lo que quedó abierto** (05 §5) se anota como riesgo, sin armar etapas.

## Cómo leerlo

| Archivo | Qué cuenta | Tanda del 15 |
| --- | --- | --- |
| [01 · El despliegue en Azure](01-despliegue-en-azure.md) | Cómo quedó armada cada instalación, el script que la crea, la tubería de un push a dev, la producción por cliente (PR1 a PR11), lo que se configura afuera, el consumo (CO1-B) y lo que falta | 1 (arquitectura y despliegue), contra tu E10 |
| [02 · El bot de desarrollo y Jira](02-bot-de-desarrollo.md) | El tablero AB, el flujo con los tres frenos, las decisiones BD1 a BD11, cómo quedó armado, la seguridad, el costo y lo que falta | 1 (forma de trabajo) |
| [03 · La apariencia y la marca](03-apariencia-y-marca.md) | Un solo código, el logo, el ícono, el acento y la letra (ME1-A a ME8), los colores por pieza (ME10), el menú (MC3-D) y NB1-C | 1 (diseño para toda la app y el núcleo) |
| [04 · Soporte](04-soporte-y-jira.md) | Un solo Jira del proveedor (JT8 a JT12), la sección «Soporte» (SO1 a SO7) y sus seis fases | 5 (tickets en Jira, tu decisión 76) |
| [05 · El estado](05-estado-al-29-11.md) | Dónde está cada repo, cómo quedó cada desarrollo y los arreglos sueltos | — |
| [06 · Las preguntas](06-preguntas.md) | Las preguntas 90 a 99 | Cada una, en la suya |

Del 01 al 04, cada archivo termina con «Para el multitenant»: dónde cae en tu modelo y qué tenés que adaptar.

## Dónde está el multitenant

Visto desde acá el 29/11, tu `main` sigue en `b2334284` (20/11), igual que tu copia de GitHub, y tu front en `c5172e65`: no
cambió desde el 19. El 15 está adentro, con tus decisiones 224 a 259, y del 16 al 19 todavía no.

## Dónde leer

- **El despliegue:**
  - [`docs/deploy/README.md`](../../deploy/README.md), por dónde empezar;
  - [`azure-dev.md`](../../deploy/azure-dev.md) y [`azure-setup.md`](../../deploy/azure-setup.md);
  - [`produccion-por-cliente.md`](../../deploy/produccion-por-cliente.md);
  - [`despliegue.md`](../../guides/despliegue.md);
  - el plan [producción por cliente](../2026-11-27-produccion-por-cliente.md), con PR1 a PR16 y la marca.
- **El bot:** el [ADR 0035](../../decisions/0035-bot-de-desarrollo-en-github-actions.md) y la [guía](../../guides/bot-de-desarrollo.md); el plan se retiró el
  2026-12-02 ([procedencia](../../history/README.md#bot-de-desarrollo-2026-12-02)).
- **La marca:** [administración](../../features/administracion.md#marca-por-empresa-me-2026-11-27) y, en el front,
  `docs/design/marca-por-empresa.md` y `docs/design/consumo.md`.
- **Soporte:** la sección G.0 del estudio de integraciones, retirada el 2026-12-06
  ([procedencia](../../history/README.md#soporte-2026-12-06)).

## Antes de empezar

- **En la PC del usuario:** `C:\Users\ezequ\source\repos\ArquitecturaBase` y `C:\Users\ezequ\source\repos\ArquitecturaBaseFront`.
- **En otra PC:** en GitHub, `ezeellena2/ArquitecturaBase` y `ezeellena2/ArquitecturaBaseFront`, rama `main`.
  - El backend está en GitHub hasta `0e8def2c`, con el 19 adentro.
  - El front está hasta `1676fde7`: le faltan los dos commits de NB1-C, que son sólo documentación.
  - Este paquete está en GitHub desde el 2026-11-29.

## Prompt para el chat guía del multitenant: incorporar del 16 al 20

> **Desde el 2026-12-04,** los traspasos 15 a 18 que nombra este prompt ya no están en `main`: se leen con `git show 022f3686:<ruta>` ([procedencia](../../history/README.md#traspasos-2-a-18-al-multitenant-2026-12-04)).

Reemplaza al prompt del traspaso 19: con este se empieza por todo lo que el multitenant todavía no tomó.

```text
Vas a revisar e incorporar lo que ArquitecturaBase te pasó y todavía no tomaste: los traspasos 16, 17, 18, 19 y 20. Del 2
al 15 ya están en tu hoja de ruta (el 15 con tus decisiones 224 a 259). No se programa nada: se ajustan tu documentación (las
specs de cada etapa, la hoja de ruta con sus decisiones, tus reglas, tu forma de trabajo, tu E10 y tu runbook) y los
tableros del lienzo.

Dónde están: en ArquitecturaBase/docs/plans/, con el índice en docs/plans/README.md. En la PC del usuario,
C:\Users\ezequ\source\repos\ArquitecturaBase y C:\Users\ezequ\source\repos\ArquitecturaBaseFront; si no, en GitHub
(ezeellena2/ArquitecturaBase y ezeellena2/ArquitecturaBaseFront, rama main): traé los cambios antes de leer. En
ArquitecturaBase sólo se lee.

1. Leé primero los cinco README: los del 16, el 17, el 18, el 19 y el 20 (docs/plans/2026-11-21-traspaso-multitenant/,
   2026-11-22-traspaso-multitenant/, 2026-11-23-traspaso-multitenant/, 2026-11-26-traspaso-multitenant/ y
   2026-11-29-traspaso-multitenant/). Cada uno dice qué suma, en qué tanda del 15 cae cada archivo y qué deja viejo. El
   estado vigente es el 04 del 19 con lo que le suma el 05 del 20: reemplazan las secciones de estado de todos los
   anteriores. Usá las cinco tandas del 15 (docs/plans/2026-11-18-traspaso-multitenant/01-*.md) para ordenar el trabajo; el
   15 ya está incorporado y no se vuelve a revisar.
2. Reglas: manda lo más nuevo. Si un traspaso dice distinto que uno anterior, vale el más nuevo; si choca con las fuentes
   de ArquitecturaBase que cita (docs/deploy, docs/features, los ADR o docs/design de su front), valen esas. Para el diseño
   de catálogos y formularios, el 17 manda sobre lo repartido en los anteriores, con lo que el 18 y el 19 cuentan que se
   programó. Lo que figura sin programar, abierto o a mano se anota como riesgo, sin armar etapas.
3. Recorré las cinco tandas en orden. En cada una:
   a. armá una tabla con lo que traen para esa tanda los archivos del 16 al 20, dónde cae cada cosa en tus specs, tu hoja
      de ruta, tus reglas, tu E10 y tus tableros, y qué cambia. El 20 suma a la tanda 1 el despliegue en Azure, el bot de
      desarrollo y la marca de cada organización, y a la tanda 5, Soporte;
   b. mostrale al usuario el plan de cambios de la tanda y esperá su visto bueno;
   c. hacele las preguntas de esa tanda, de a una, con las opciones y la recomendada primero: las del 16 (69 a 73), el 17
      (74 a 78), el 18 (79 a 84), el 19 (85 a 89) y el 20 (90 a 99), con los cambios que cada traspaso anota a las
      anteriores (el 19 cambia la recomendada de la 83). Lo de ArquitecturaBase es lo más reciente que eligió el usuario:
      proponelo como recomendado salvo que tu modelo lo impida, y decí por qué. Lo que dependa de Azure, GitHub o Meta,
      verificalo en su documentación antes de preguntar. Lo que decida va como decisión nueva, con el número que siga a la
      última de tu hoja de ruta (hoy, la 259); lo ya decidido no se vuelve a preguntar;
   d. aplicá los cambios con commits chicos en español, en main, sin push salvo que el usuario lo pida;
   e. contale al usuario qué cambió y qué quedó pendiente, y esperá su visto bueno antes de la tanda siguiente.
4. No es código para copiar (tu decisión 18) y tus tableros son tuyos (tu decisión 108): lo que sirva se adapta a tu modelo
   de organizaciones, empresas y plataforma. El bot de desarrollo es una herramienta, no tu producto: si se arma allá lo
   decide la pregunta 95.

Empezá por los cinco README. Antes de cambiar nada, mostrale al usuario una tabla corta con los traspasos que vas a
incorporar, cómo se reparten en las cinco tandas y cuántas preguntas tiene cada tanda, y arrancá por la tanda 1 cuando te
dé el visto bueno.
```
