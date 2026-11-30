# Traspaso 20 · 05 · El estado al 29/11

Suma lo que cambió desde el [04 del 19](../2026-11-26-traspaso-multitenant/04-estado-al-26-11.md). Lo que no figura acá
sigue como lo dejó el 19. Está tomado de lo commiteado hasta la tarde del 29/11: backend `0e8def2c` y front `52b8a46b`.

## 1. El proyecto volvió a abrirse

El 19 decía que el proyecto quedaba cerrado y que lo que faltaba era a mano o con cuentas reales. Desde el 26/11 a la
noche, ArquitecturaBase está en producción:
- Azure dev publica con cada push a `main`;
- el primer cliente tiene su instalación desde el 27/11.

Con eso llegaron cuatro desarrollos nuevos:
- la producción por cliente, con el consumo de cada instalación ([01](01-despliegue-en-azure.md));
- el bot de desarrollo, con Jira como tablero de las tareas ([02](02-bot-de-desarrollo.md));
- la marca de cada empresa ([03](03-apariencia-y-marca.md));
- el diseño de Soporte ([04](04-soporte-y-jira.md)).

## 2. Dónde está cada repo

| Repo | `main` | En GitHub |
| --- | --- | --- |
| Backend | `0e8def2c` (29/11), 52 commits desde el 19 (`76bca76d..0e8def2c`; el primero, `e6c04e3f`, es el 19 mismo) | Hasta `0e8def2c`, que publicó en Azure dev en verde (corrida 46298675060). Este traspaso está en GitHub desde el 2026-11-29, en un push aparte |
| Front | `52b8a46b` (29/11), 16 commits desde el 19 (`45c5115f..52b8a46b`) | Hasta `1676fde7`. Faltan los dos de NB1-C (`be7e663b` y `52b8a46b`), que son sólo documentación |

El traspaso 19 quedó en GitHub con el push del backend del 29/11.

## 3. Cómo quedó cada desarrollo

| Desarrollo | Estado | Lo que falta |
| --- | --- | --- |
| Azure dev | Publicado desde el 26/11, con WhatsApp, el asistente y Google; achicado a 0,25 vCPU y 0,5 GiB | Probar el código por correo, la renovación de la sesión y un reinicio; un número propio para dev, que todavía usa el de la PC y no recibe mensajes; respaldar los PFX; OpenTelemetry; anotar el cupo de la Gmail |
| Producción por cliente (PR1 a PR11) | Programada y usada: el primer cliente, publicado el 27/11 y otra vez el 28/11 | Su dominio propio y su número de WhatsApp |
| Consumo (CO1-B, PR12 a PR16) | En dev y en el primer cliente | Los precios de `gpt-6.1-sol`, que carga el titular; mirar los días del borde del mes |
| Marca por empresa (ME1-A a ME10, MC3-D) | En dev y en el primer cliente, probada a mano en dev; NB1-C cargada en dev el 29/11 | El logo en el PDF de una respuesta; la migración que borra `EmailLogoUrl` |
| Tablero AB en Jira | En uso desde el 27/11, con la regla del `CLAUDE.md` | — |
| Bot de desarrollo (BD1 a BD11) | Programado, en GitHub y con Jira armado; las credenciales, completas. El piloto 1 (AB-88) se cerró el 29/11 y el revisor final (BD11) quedó programado esa noche, sin subir | La regla de `main` de los dos repos y el piloto 2; después, la fase 1 de Soporte |
| Soporte (JT8 a JT12) | Diseñado: fases 1 y 2 aprobadas con sus tableros | Todo: es el tercer piloto del bot |

## 4. Los arreglos sueltos

No cambian ninguna regla, pero explican fallas que podés ver allá.

- **Las claves de OpenIddict y el certificado de Data Protection, una vez por proceso, en los tests de integración**
  (`b68d9be5`). En «Testing», cada host generaba tres claves RSA: el 84 % de la CPU de levantarlo, en cientos de hosts por
  corrida. Además, cada host traía su certificado y no podía leer las claves que otro había guardado en la misma base: miles
  de excepciones. `ApiFactory` las genera una vez, y la integración entera con 8 hilos bajó de 22,1 a 14,5 minutos. No
  cambia código de producción.
- **Dos toques en «Crear» desde una propuesta** (`7b1b5341` y `e5e7b89c`). Se busca lo que ya creó la propuesta y después
  se mira si el nombre está en uso, antes del lock. Si el otro toque guardaba entre esas dos cosas, el segundo encontraba el
  nombre de ese mismo borrador o catálogo y daba 400 `NameTaken`. Falló así en la publicación del 27/11. Ahora, con el nombre
  en uso, busca otra vez lo que creó la propuesta y sólo rechaza si no hay nada. Vale para el borrador y para los catálogos
  Manual y de personas.
- **Un test de plan de consulta que dependía de los datos de los demás** (`37ecc019`). Con la tabla casi vacía, los dos
  índices costaban lo mismo, y en el runner el planificador elegía el otro. El `EXPLAIN` siembra antes, en la transacción
  que se deshace, un día de códigos.
- **Las cadenas de instrucciones, bajo 30 KB** (`6abcfbf1`). `InstructionChainSizeTests` falló con la línea de Jira del
  `CLAUDE.md`, que perdió una sección repetida. Por el mismo tope, la excepción de ramas del bot vive en su ADR y en
  `.github/bot/AGENTS.md`, no en la raíz.
- **En el front:**
  - después de «Agregar cruce», los tests esperan el foco del cruce nuevo, porque en un runner más rápido el foco llegaba
    entre el del test y su Enter (`cfed5db9`);
  - el arnés cierra los avisos (Sonner) y sus temporizadores al terminar cada test, porque uno disparaba con jsdom cerrado:
    «window is not defined», con todos los tests en verde (`562336dd`);
  - `formatMonth` escribe un mes con números, «11/2026», y conserva los dos dígitos en español (`23a185ed` y `f60dd9ff`);
  - `StatCard flush`, la celda de un marco que dibuja sus líneas (`f56ccde9`).

## 5. Lo que sigue abierto

Se anota como riesgo, sin armar etapas allá:
- lo que falta del despliegue ([01](01-despliegue-en-azure.md) §7);
- los pilotos del bot y lo que tienen que confirmar ([02](02-bot-de-desarrollo.md) §8);
- el logo en el PDF y la columna vieja ([03](03-apariencia-y-marca.md) §6);
- las seis fases de Soporte ([04](04-soporte-y-jira.md) §4).

Lo de a mano y con cuentas reales sigue en [verificación y producción](../verificacion-y-produccion.md).
