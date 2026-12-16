# Traspaso 20 · 04 · Soporte: los pedidos de las empresas al Jira del proveedor

## Traspaso 21 · Implementación del 16/12/2026

El [traspaso completo en ArquitecturaBaseMutitenant](../../../../ArquitecturaBaseMutitenant/docs/plans/2026-12-16-traspaso-soporte.md)
quedó vinculado desde su hoja de ruta y sus decisiones 304 y 305. Reemplaza el diseño de abajo como referencia para esa etapa.
El multitenant recibió la documentación y tiene pendiente adaptar y programar Soporte.

- **Siete fases en back y front.** [Soporte](../../features/soporte.md) y el [ADR 0036](../../decisions/0036-soporte-como-modulo-opcional.md)
  cubren el alta, la conversación, el video y el borrado, los parecidos y seguidores, la clasificación con IA, el reporte y la
  reapertura de fallas y los [pedidos por WhatsApp](../../features/soporte.md#pedidos-por-whatsapp-fase-7).
  Usar el [diseño final](../../../../ArquitecturaBaseFront/docs/design/soporte.md) y los
  [ejemplos exportados](../../../../ArquitecturaBaseFront/src/test/fixtures/helpdesk-http).
- **Mejoras posteriores.** Alta 202 sin esperar a Jira, sincronización en segundo plano por revisión, reproducción por
  rangos, lecturas indexadas de propios y seguidos, caché de ajustes y opciones, reanudación de pendientes al habilitar
  el módulo, orden de las confirmaciones de WhatsApp y credenciales de servicio por instalación. Para la mensajería,
  contrastar la versión que se tome con la [arquitectura vigente](../../architecture/backend.md) y la E10 del destino.
- **Diferencias con el diseño.** «Nuevo pedido» tiene pantalla propia. El chat de WhatsApp pide confirmación antes de crear.
  La app base no implementó el alta desde Inicio ni avisos automáticos por WhatsApp. En el multitenant, la 305 define
  el número de Plataforma para esos avisos y prevalece sobre la recomendación histórica de abajo.
- **Evidencia.** [Verificación y producción](../verificacion-y-produccion.md#soporte-lo-que-quedó-sin-ver-en-dev--2026-12-06)
  separa lo probado de la adhesión con dos cuentas, la falla «Sistema» y la grabación manual que quedaron pendientes.

## Antecedente del 29/11/2026

Al preparar el traspaso 20 era un diseño sin programar. Una persona de cualquier empresa le cuenta un problema o un pedido al soporte de
la app, desde una sección «Soporte» o desde el asistente. Cada pedido es un ticket en el Jira de quien provee la app, con
la etiqueta de su empresa.

**La fuente** es la sección G.0 del estudio de integraciones, que manda sobre G.1 a G.6 y se retiró el 2026-12-06
([procedencia](../../history/README.md#soporte-2026-12-06)). Los tableros están en el lienzo «Soporte», que es privado y
puede cambiar fuera de Git: lo que vale es lo que registra G.0. **Commits:** `8cfb6bbb`, `00ecb7a5`, `8d6991f3` y `7ae573aa`.

## 1. Qué cambió: un solo Jira, el del proveedor

Del 2026-10-22 al 28/11, el plan G diseñaba tickets en el Jira **de cada empresa**: la conexión en Configuración › Jira
(JT4) y un formulario «Crear ticket de Jira» armado desde la biblioteca (JT5). Con una instalación por empresa (PR1, en
[01](01-despliegue-en-azure.md)), el titular dijo que no quiere un Jira por empresa: Jira es **su soporte**, y quiere ver en
uno solo lo que le piden todas, separado por empresa.

| # | Decisión del titular (2026-11-29) | Reemplaza |
| --- | --- | --- |
| JT8 | Un solo Jira, el de quien provee la app, para todas las empresas. Cada instalación crea ahí sus tickets. Con el multitenant rige igual, por organización | — |
| JT9 | La conexión la fija el despliegue: el sitio, el proyecto, los tipos y la credencial son secretos de la instalación, como el resto de lo que configura la publicación en Azure. El cliente no la ve ni la cambia, y no hay «Configuración › Jira» | JT4 |
| JT10 | Cada ticket lleva la etiqueta `cliente-<nombre corto>`, con el nombre corto de PR1. Las épicas las asigna el soporte al ordenar su tablero, y no hay una épica por empresa | — |
| JT11 | El cliente no arma el pedido desde la biblioteca: viene con la instalación, atado al proyecto de soporte. Un problema va como «Error» y un pedido como «Tarea» | JT5 |
| JT12 | La persona se lo puede contar al asistente: el asistente prepara el pedido, la persona lo revisa y lo envía, y recibe el número del ticket. Por WhatsApp llega un resumen con «Revisar en la app» | Suma un disparador a JT1 |

## 2. Cómo se ve (tableros SO1 a SO7)

El titular aprobó SO1 a SO5 como la fase 1 y SO6 y SO7 como la fase 2.

- **SO1 · Mis pedidos.** «Soporte» va en el menú, arriba de Administración, con la lista de pedidos. Las columnas:
  - N°, el número del ticket;
  - Enviado;
  - Tipo;
  - Título;
  - Pidió, sólo con «De todos», para quien puede ver los de toda la empresa;
  - Estado.

  Los estados de la pantalla son con datos, cargando, sin pedidos, sin coincidencias, error y sin permiso. Un pedido recién
  enviado puede estar «Enviando», «Recibido» o «No enviado».
- **SO2 · Nuevo pedido.** Un diálogo con:
  - el tipo, «Problema» o «Pedido»;
  - el título;
  - «Qué pasó» o «Qué necesitás»;
  - las capturas, con «Adjuntar».

  Una línea en gris avisa que le llega al soporte de la app con su nombre, su correo, la pantalla y la versión. Los estados
  son completo, vacío, enviando, error al enviar y «Enviaste muchos pedidos seguidos» (429).
- **SO3 · Enviado.** El aviso dice el número del ticket. Si Jira tarda, dice «Pedido guardado» y la fila queda «Enviando»
  hasta que se completa sola.
- **SO4 · Desde el asistente.** La persona lo cuenta en el chat de Inicio. La tarjeta «Pedido al soporte», con «Revisar y
  enviar», abre el mismo diálogo con «Propuesta del asistente»: es la regla 1 del
  [ADR 0034](../../decisions/0034-acciones-del-asistente.md). Espera la primera etapa del motor de acciones de ese ADR.
- **SO5 · Celular (390 px).** La tabla se desplaza al costado dentro de su caja, y el diálogo ocupa la pantalla.
- **SO6 · El pedido y la respuesta** (fase 2). La página de un pedido, con sus datos y la conversación: sólo los
  comentarios públicos del soporte, y la respuesta de la persona, que vuelve al ticket como comentario.
- **SO7 · Los avisos** (fase 2):
  - el número de pedidos con novedades en «Soporte» y la marca «Respuesta nueva» en la fila, que se van al abrir el pedido;
  - un aviso si la persona tiene la app abierta en ese momento;
  - un mensaje de WhatsApp con «Ver el pedido», sólo dentro de la ventana de 24 horas. Fuera de ella hace falta una
    plantilla de Meta, que todavía no hay.

## 3. Lo que fija el diseño

- **Lo que llega a Jira:**
  - un «Error» o una «Tarea» en el proyecto de soporte que fija el despliegue;
  - la etiqueta `cliente-<nombre corto>` y una etiqueta propia del pedido;
  - arriba de la descripción, la empresa, quién lo pidió (nombre y correo), la pantalla, la versión y el `traceId` del
    último error.

  Nunca van teléfonos, códigos ni tokens.
- **Sin duplicados.** La etiqueta propia de cada pedido marca su ticket. Si el alta quedó incierta, el ticket se busca por
  esa etiqueta antes de reintentar. Es un efecto fuera del sistema, así que va con recuperación durable
  ([ADR 0018](../../decisions/0018-robustez-proporcional-al-efecto.md)).
- **La cuenta de Jira** es una cuenta de servicio por instalación: puede crear y comentar tickets y ver sólo los de su
  empresa. Así, una instalación comprometida no lee los pedidos de las otras.
- **«Reportar el problema».** En un error en pantalla, el botón abre «Nuevo pedido» con la pantalla y el `traceId`. Las
  fallas que pasan sin nadie mirando entran después, con origen «Sistema».
- **Reemplaza a la biblioteca.** El formulario «Crear ticket de Jira» de la biblioteca ya no va: con un solo proyecto y
  campos fijos, no hacen falta las preguntas armadas desde Jira, ni «Actualizar desde Jira», ni la acción de una regla.
- **No dispara al bot.** Los pedidos van a un proyecto de soporte, no a AB ([02](02-bot-de-desarrollo.md)), y el bot escucha
  sólo a AB.

**Para confirmar al diseñar:**
- si alcanza con un nivel de seguridad de tickets por empresa para que cada cuenta vea sólo lo suyo, y en qué plan de Jira;
- cómo vuelve la respuesta: un webhook por instalación filtrado por su etiqueta o una consulta periódica, y cuántos
  webhooks admite un sitio;
- si el proyecto de soporte es de Jira Software o de Service Management, que cambia cómo se marca lo que le llega a la
  persona.

## 4. Las fases

Cada fase pasa por su tablero antes de programarse.

1. **El pedido.** El ADR del módulo (dónde va, la conexión por despliegue y el pedido) y la sección con el alta del ticket y
   «Mis pedidos» (SO1 a SO3 y SO5). SO4 entra cuando esté la primera etapa del motor del ADR 0034.
2. **Ver la respuesta.** El detalle de un pedido con su estado y los comentarios públicos, la respuesta de la persona, y un
   aviso en la app y por WhatsApp cuando cambia el estado o llega una respuesta (SO6 y SO7).
3. **El video y «Grabar la pantalla».** Hoy un archivo sube hasta 25 MiB (`MaxFileSizeMiB` de Formularios) y ninguna
   pantalla acepta video. El video iría directo al Storage de la instalación con un permiso de un solo uso, sin pasar por la
   Api, con su tope en Configuración. «Grabar la pantalla» graba desde el navegador mientras la persona reproduce el
   problema. Falta confirmar el tope de adjuntos del sitio de Jira.
4. **Los pedidos parecidos.** Antes de enviar, se muestran los pedidos abiertos de la misma empresa que se parecen, con «A mí
   también me pasa», que suma un comentario en lugar de otro ticket. Nunca los de otra empresa.
5. **La clasificación con IA.** Al enviar, la IA de la instalación propone el área, la gravedad y etiquetas (`area-…`,
   `gravedad-…`) que sólo ve el soporte. Sin IA, o si no contesta, el ticket sale sin ellas. La alternativa es clasificar
   del lado de Jira, con su automatización.
6. **«Reportar el problema» y el cierre.** El botón en los errores. Al resolverse, la persona confirma «Se arregló» o «Sigue
   pasando», que lo reabre.

**Dónde está.** La fase 1 es el tercer piloto del bot (BD8): antes van la fecha del visor de fotos y una tarea del back.
Antes de pasarla al bot, su diseño se registra en `docs/design` del front (T8 del plan del bot).

## Para el multitenant

Cae en la tanda 5, en «Tickets en Jira y otras integraciones» (tu decisión 76). Lo que dejaban los traspasos anteriores
sobre tickets en Jira (la conexión de cada cliente y el formulario de la biblioteca) queda reemplazado por esto.

- **JT8 ya contempla tu modelo:** el mismo Jira del proveedor y la etiqueta de la organización en lugar de la del cliente.
  Si va al mismo proyecto que las instalaciones de ArquitecturaBase, es la pregunta 99 ([06](06-preguntas.md)).
- **La conexión es de la plataforma** (JT9): un secreto de tu despliegue que ninguna organización ve.
- **Ver sólo lo suyo cambia de lugar.** Acá lo cuida una cuenta de servicio por instalación. Allá hay una sola cuenta de la
  plataforma que ve todo, así que el aislamiento lo da tu Api:
  - cada pedido es una fila de la organización, bajo RLS, con la clave de su ticket;
  - «Mis pedidos» y su detalle leen esas filas y sus tickets, nunca una búsqueda libre en Jira.
- **El asistente.** JT12 sigue al ADR 0034: el asistente prepara y la persona confirma en el diálogo de siempre. Tus
  traspasos anteriores ya marcaron el choque con tu E25, donde el chat crea al pedirlo. Para un pedido al soporte, que sale
  de la plataforma hacia un sistema de afuera, vale lo de acá.
- **Los avisos por WhatsApp** salen del número de cada organización (tu E11), con la misma ventana de 24 horas.
- **Los límites** (el tope de pedidos seguidos, el tamaño de las capturas y el video de la fase 3) van en la Configuración
  de la plataforma, como manda acá la regla de no fijar reglas de negocio en el código.
