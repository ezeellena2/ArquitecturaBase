# Formularios por WhatsApp: etapas

Estado al `2026-11-26`. Las reglas implementadas están en [formularios](../../features/formularios.md) y [WhatsApp](../../features/whatsapp.md); las pantallas, en el [diseño del front](../../../../ArquitecturaBaseFront/docs/design/formularios-whatsapp.md). Los próximos desarrollos conservan abajo su alcance y requieren sus decisiones y tableros antes de programarse.

| Etapa | Resumen | Estado |
| --- | --- | --- |
| 1 · Crear, publicar, mandar y recibir | [formularios](../../features/formularios.md#verificación-de-cierre--2026-10-11) | Cerrada el 2026-10-11 |
| 2 · Catálogos a mano y con filtros | [Reglas y cierre](../../features/formularios.md#catálogos-al-enviar-y-responder--k7-2026-10-12) | Cerrada el 2026-10-15, con el [piloto real con Meta](../../features/formularios.md#preparación-de-catálogos-cierre-del-review-k6k7--2026-10-15). El resumen se retiró el 2026-11-18 ([procedencia](../../history/README.md#barrido-documental-del-2026-11-18)) |
| 2B · Fotos y documentos | [Cierre y reglas implementadas](../../features/formularios.md#cierre-de-la-etapa-2b--2026-10-15) | Cerrada el 2026-10-15, con Meta y Azure privado reales |
| 3 · Planilla, detalle y exportar a Excel | [Reglas y cierre](../../features/formularios.md#planilla-detalle-y-excel--etapa-3) | Cerrada el 2026-10-16, con respuestas reales y apertura del XLSX en Excel |
| 4 · Reglas, aprobación, PDF y avisos | [Reglas y verificación local](../../features/formularios.md#verificación-de-la-etapa-4--2026-10-16) | Verificada localmente y en el [piloto total con Meta y Azure](../verificacion-y-produccion.md#formularios-piloto-total-con-proveedores-reales--2026-10-20), incluidos inglés completo y P24. |
| 5 · Asistente, sugerencias y audios | [Reglas y cierre local](../../features/formularios.md#cierre-local-de-la-etapa-5-y-del-review-de-la-etapa-4) | Implementada y verificada localmente con [calificación OpenAI](../../guides/configurar-ia.md#evidencia-para-habilitar-perfiles); [piloto físico completado con texto, audio, revisión Manual y continuación tras responder](../verificacion-y-produccion.md#formularios-piloto-total-con-proveedores-reales--2026-10-20). La regla de publicación vigente es [original obligatorio y traducción opcional](../../features/formularios.md#idioma-original-y-traducción-opcional--2026-10-19) |

## Programado después de la Etapa 5

Cada desarrollo tiene sus reglas en [formularios](../../features/formularios.md); sus planes se retiraron el 2026-11-26 ([procedencia](../../history/README.md#cierre-del-2026-11-26)) y lo que les queda a mano está en [verificación y producción](../verificacion-y-produccion.md#pruebas-a-mano-de-formularios-el-criterio):

- **La carga desde la app** ([reglas](../../features/formularios.md#carga-desde-la-app--etapa-1-2026-10-30)): las cinco etapas, del 2026-10-30 al 2026-11-05: cargar, lo propio de quien sólo carga, corregir y anular, listas dependientes y títulos de sección.
- **Carpetas** ([reglas](../../features/formularios.md#carpetas--cp1-a-a-cp5-a-2026-11-09)), **elegir primero por un campo** ([reglas](../../features/formularios.md#elegir-primero-por-un-campo--ld1-a-2026-11-07)), **el Excel en una hoja** ([reglas](../../features/formularios.md#el-bloque-de-renglones-en-la-lectura--rg4-a-2026-11-07)) y **formularios sólo en la app** ([reglas](../../features/formularios.md#formularios-sólo-en-la-app--sa1-a-a-sa5-2026-11-09)), del 2026-11-07 al 2026-11-11.
- **Grupos y remitos con líneas:** programados y probados de punta a punta el 2026-11-09 ([el bloque de renglones](../../features/formularios.md#el-bloque-de-renglones-al-armar-y-publicar--rg1-a-rg3-a-y-rg6-a-2026-11-04)).
- **Idioma original y traducción opcional** (I1–I3): [reglas](../../features/formularios.md#idioma-original-y-traducción-opcional--2026-10-19) y [cierre local](../../features/formularios.md#verificación-local-de-idioma-original-y-traducción-opcional--2026-10-19); el [piloto físico con Meta](../verificacion-y-produccion.md#formularios-idioma-original-y-traducción-opcional) cerró el 2026-10-20.
- **MF1, D2 como vista rápida y DC0/DC1:** [reglas vigentes](../../features/formularios.md#gestión-de-formularios-y-detalle-completo--2026-10-21); el [review 1–10](../../reviews/2026-10-21-code-review-menu-y-detalle.md#cierre-local) quedó corregido y el [piloto propio](../verificacion-y-produccion.md#formularios-menú-y-detalle-completo) sigue pendiente.
- **Catálogos E1 y E2:** carga de una vez, tipo de valor, elegir varias, campos extra, presentación y filtros por persona ([reglas](../../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23)). El review de E2 precede al [piloto único con Meta](../verificacion-y-produccion.md#formularios-piloto-único-con-meta-después-de-e2). Búsqueda en vivo y orígenes externos conservan su alcance en la [hoja de ruta](../2026-10-21-catalogos-con-origenes-externos.md), donde los catálogos `External` ya tienen su copia local; el asistente que arma catálogos está programado con [la IA arma formularios y catálogos](../../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04).
- **Dar de baja, reactivar, eliminar y deprecar en Meta:** [reglas](../../features/formularios.md#dar-de-baja-reactivar-y-eliminar--2026-10-21) y su [piloto después del code review](../verificacion-y-produccion.md#formularios-baja-reactivación-y-eliminación).
- **El borrador armado por la IA:** decidido el 2026-11-04, con «Armar con la IA» en cada tema; sus tres etapas (texto y audio, planillas y documentos) están programadas, con las reglas en [formularios](../../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04).

## Después de la Etapa 5

### Carga conversacional con resumen — decidida 2026-12-13

**Estado:** diseño decidido el 2026-12-13, con E1 programada y nada habilitado (AB-338). Sobre el lienzo
[Carga conversacional por WhatsApp](https://claude.ai/artifact/D41dC9rJ3qwLUCC4TFumKU) el usuario eligió lo recomendado en
CC-D1 a CC-D10 («Sí, las A»); las pantallas elegidas están en el
[diseño del front](../../../../ArquitecturaBaseFront/docs/design/carga-conversacional.md). Reemplaza a C2 y a PC3 de
[procesos cargados a mano](../2026-11-19-procesos-cargados-a-mano.md), y la regla 6 del ADR 0034 quedó
[enmendada](../../decisions/0034-acciones-del-asistente.md#enmienda-2026-12-13-la-carga-conversacional-de-formularios) para
esto. El «Reporte de incidencia» de los tableros representa cualquier formulario configurable; no es de un rubro. El mismo día
una revisión independiente dejó ocho hallazgos y cinco dudas. Se verificaron contra el código y los confirmados están abajo.
No cambian ninguna decisión: precisan cómo cumplirlas.

**Objetivo.** La persona elige o describe un formulario y completa sus preguntas conversando, sin abrir el formulario de
WhatsApp. El asistente dice qué falta y qué archivos admite, conserva lo que ya recibió, muestra un resumen y sólo registra la
respuesta cuando la persona confirma el último. Cancelar termina la carga, no la conversación. La modalidad se configura por
formulario; el formulario de WhatsApp y la conversación pueden convivir, y lo publicado no cambia solo.

**Recorrido.** «Se rompió la persiana del depósito» → si hay varios formularios posibles, elegir entre los publicados para
conversar que la persona puede completar → «Falta *Prioridad* y *Cuándo pasó*; podés sumar hasta 3 fotos y el comprobante» →
texto, audio, fotos o documentos, y tantas correcciones como haga falta → resumen con todas las preguntas y adjuntos →
«Confirmar», «Cambiar algo» o «Cancelar» → el número de la respuesta. Un PDF o una foto se adjuntan sin leerlos; si además
traen el dato de otra pregunta, el asistente pregunta si lo usa. Ante «cancelá, quería otra cosa» se cancela y se atiende el
pedido nuevo. Si la intención es dudosa, pregunta sin cancelar ni guardar. Empezar otro formulario pide descartar el que está a
medias.

**Lo que hay hoy** (relevado contra el código el 2026-12-13, y otra vez con la revisión independiente del mismo día):

- **Se reusa:** el resumen con botones y «Cambiar algo» de armar formularios (IA3-A) y del pedido al soporte, con «sólo valen
  los botones del último»; la transcripción de audios; la lectura de documentos; las copias privadas de fotos y documentos del
  chat; el emparejado de fotos con su pedido (diez minutos); la derivación; los topes del agente; los textos fijos por idioma, y
  la captura idempotente por recibo y huella (`IStructuredRecordSink`, que hoy sólo usa el Flow).
- **No existe:**
  - Un borrador de respuesta.
  - Un validador que diga qué pregunta falló: `FormRecordAnswerPolicy` devuelve `null` y la captura contesta
    `Forms.Record.InvalidResponse`, salvo CUIT, CBU, algunos archivos y opción inactiva.
  - Publicar por WhatsApp sin Flow: `AppOnly` es un sí o no y `FormOfferableVersionQuery.ChannelVersions` sólo lo resta. Hoy
    «sin perfiles del Flow» quiere decir `AppOnly`.
  - Lugar en el turno automático de WhatsApp: usa 15 de las 16 definiciones, y las 16 con una planilla o con soporte
    (`WhatsAppAssistantFileCatalogTests`).
  - Un origen «conversación» de la respuesta: el origen se arma al leer, por el recibo, y la fuente de WhatsApp sólo reconoce
    las sesiones del Flow (`WhatsAppStructuredRecordOriginSource`).
  - Validaciones de rango: un número no tiene mínimo ni máximo, ni una fecha rango. No inventarlas.
- **Los toques.** Los que piden crear (armar formularios y catálogos, «Revisar importación» y «Crear pedido») se atienden en
  orden aunque después llegue un texto, como en la regla 4
  ([AB-350](https://ezequielellena0003.atlassian.net/browse/AB-350), programado el 2026-12-13;
  [regla](../../features/whatsapp.md#ofrecimientos-automáticos--etapa-5)). Los demás sólo se atienden si son el último mensaje.
  Un mensaje nuevo cancela la interpretación en curso y el historial del modelo recorta cada mensaje a 500 caracteres.
- **Límites que pesan:**
  - Un texto admite hasta 10.000 caracteres (80 y 600 por defecto); un mensaje de WhatsApp, 4.096.
  - Una lectura de la IA de más de 16 KiB no se recorta: corta el turno (`AiAssistantExecutionService`).
  - La captura escribe los archivos en `responses/` antes de su transacción (`BusinessFormFileRecorder`). Lo que un rechazo deja
    sin registro lo borra el barrido de los archivos privados, después de un día (`PrivateFileCleanupService`).
  - La copia de un archivo del chat dura lo que la retención de su mensaje (`MessageRetentionDays`, desde 1 día), aunque la purga
    diaria todavía no haya corrido (`WhatsAppReceivedDocumentRetentionSource`).
  - La sesión del Flow sella su vencimiento al crearse, y un cambio del ajuste no la toca.

**Decisiones** (2026-12-13, la A en todas; no se vuelven a preguntar):

- **CC-D1 · Cómo se elige.** «Dónde se completa» queda como hoy y, con WhatsApp, suma «Por WhatsApp, se completa» con dos
  casillas, «En el formulario de WhatsApp» y «Conversando con el asistente»; al menos una. Descartada B, un selector de cuatro.
- **CC-D2 · Qué carga la conversación.** La tabla de abajo; suma condiciones, cálculos y catálogos a la primera entrega.
- **CC-D3 · Guardar desde el chat.** Enmienda de la regla 6 del ADR 0034, sólo para los formularios marcados «Conversando».
  Cierra PC3 y C2.
- **CC-D4 · Lo deducido.** Va con «revisá» en el resumen si sale de algo que la persona dijo («urgente» → Alta); si no hay de
  dónde deducirlo, se pregunta.
- **CC-D5 · Resumen largo.** Completo en mensajes de texto y los botones en un último mensaje corto. Descartada B, «Ver todo en
  la app».
- **CC-D6 · Cancelar y pedir otra cosa.** La cancelación la resuelve el servidor y el resto del mensaje se atiende en el mismo
  turno.
- **CC-D7 · Topes.** La carga gasta un ofrecimiento del día al empezar; sus mensajes no gastan las respuestas del día y tienen
  un tope propio de 20 interpretados, en «Límites» del agente. Al pasarlo, deriva con la carga a la vista.
- **CC-D8 · Vencimiento.** El plazo de la sesión del formulario de WhatsApp desde el último cambio: 24 horas por defecto,
  ajustable de 1 a 168 (`FlowSessionLifetimeHours`). Cada cambio sella el vencimiento con el ajuste de ese momento, como la
  sesión del Flow. Si se cambia el ajuste, el nuevo plazo rige desde el próximo cambio de cada carga. El aviso nombra el
  plazo sellado.
- **CC-D9 · Atención manual.** La carga queda en pausa: el operador la ve y puede descartarla, los toques sólo se marcan y, al
  volver a Asistente, sigue con el último resumen. El operador la ve en una franja arriba del hilo, como «Necesita una persona»
  (CC8-A, elegida el mismo día), con «Ver la carga» y, en atención manual, «Descartar la carga». Guardar por la persona es «cargar en nombre de otra persona», decidido para
  después.
- **CC-D10 · Otra versión publicada.** La carga pasa a la versión nueva: conserva las respuestas de las preguntas que siguen,
  pregunta lo nuevo y vuelve a mostrar el resumen.

**Qué carga la conversación** (CC-D2). Lo que no entra lo dice el editor al publicar; nunca se omite una pregunta ni se afloja
una validación.

| Pregunta o regla | Entrega | Cómo |
| --- | --- | --- |
| Texto corto y largo, número, fecha, sí o no | Primera | Por texto o audio; «ayer» y «el jueves» con la zona del negocio; «85 mil» |
| Opción propia o de catálogo (Manual, Filters, External) | Primera | Botones hasta 3, lista hasta 10 (título de 24), por palabras con más |
| CUIT o CBU, opción inicial | Primera | Las valida el servidor; la opción inicial va al resumen con «(por defecto)» |
| Condiciones y cálculos | Primera | Los resuelve el servidor; un cálculo no se pregunta y el resumen lo muestra |
| Títulos de sección | Primera | Agrupan el resumen |
| Foto de galería o cámara, documento | Primera | Del chat, con su mínimo y su máximo |
| Elegir varias | Segunda | Por palabras, con su mínimo y su máximo |
| Ubicación | Segunda | Compartida en el chat, como W1-A y W3 |
| Lista que depende de otra respuesta, elegir primero | Segunda | En dos pasos |
| Renglones | Con C1 | Varios ítems de un mensaje ([ADR 0037](../../decisions/0037-respuesta-propuesta-una-forma-un-validador.md)) |
| Foto sólo con la cámara | No | En el chat no se sabe de dónde salió una foto |

**Reglas para implementar:**

1. **Fuente y acceso.** La versión publicada para conversar, con sus nombres, ayudas, obligatoriedad, opciones, condiciones y
   reglas. No hay permisos por formulario: alcanzan `formrecords.create` y una cuenta vinculada y activa, con idioma es o en. Se
   comprueban al empezar, en cada cambio y al confirmar; no se infiere autorización de lo que dice la IA, y el texto de una
   revocación no dice qué cambió. Sin IA disponible o sin permiso, se explica la salida que hay.
2. **La carga en curso.** Una por conversación, en WhatsApp. Guarda:
   - la versión;
   - los valores propuestos por pregunta;
   - los mensajes con archivos;
   - la revisión con su recibo;
   - el vencimiento sellado;
   - el estado: en curso, en pausa, confirmando, confirmada, cancelada o vencida.

   Es la fuente de verdad, no el historial.
   - **Vencimiento y ventana.** Vence según CC-D8, y el aviso sale cuando la persona vuelve a escribir. La carga sólo contesta
     mensajes suyos, así que nunca escribe fuera de la ventana. Si una respuesta ya calculada no sale porque la ventana cerró,
     pasa lo de hoy: no sale ni se vuelve plantilla (`WhatsApp.Assistant.Unavailable`). La carga no depende de esa salida.
     Cuando la persona vuelve a escribir, sigue desde su estado con el último resumen.
   - **Al terminar.** Al confirmar, cancelar o vencer se vacían los valores. La fila queda sin ellos, tanto como la sesión del
     Flow, para que se pueda leer el origen.
   - **Otro formulario** pide descartar la carga y nunca mezcla datos. Una carga cancelada no es un rechazo del formulario.
   - **Archivos.** Son las copias del chat, de hasta 10 MiB y 10 páginas (el formulario admite 25 MiB), y siguen la retención
     del mensaje. Una carga no la extiende, porque la fija el administrador en Configuración.
     - Antes de mostrar un resumen y al confirmar, el servidor comprueba que cada archivo conserve su copia.
     - Si la retención ya borró uno, sale de la carga y se dice: «La foto de las 10:40 ya no está guardada. Mandala de nuevo
       si la querés sumar.». Si su pregunta era obligatoria, vuelve a faltar.
3. **Guía y precisión.** Pregunta lo que falta de a una pregunta. La IA propone y el servidor valida en el modo propuesta del
   ADR 0037, con el error en su pregunta e ítem; lo demás se conserva. Lo deducido sigue CC-D4. El resumen muestra todas las
   preguntas visibles, las vacías («—»), la opción inicial, lo calculado y los adjuntos, con «(cambió)» en lo que cambió.
   - **Resumen largo.** Si no entra en un mensaje con botones (1.024 caracteres), va completo en mensajes de texto de hasta
     4.096, partidos entre preguntas. Una respuesta que sola no entra sigue en el mensaje siguiente con «(sigue)», partida
     entre palabras y nunca dentro de un carácter compuesto. Los botones van en un último mensaje corto. Nunca se recorta.
   - **Archivos.** Un archivo se nombra por su hora o su nombre. Si «sacá la foto» puede ser más de una, pregunta cuál.
4. **Confirmar y cancelar.** «Confirmar», «Cambiar algo» y «Cancelar» del último resumen. El id del botón lleva la carga y su
   revisión, y uno viejo contesta «Ese resumen ya cambió. Usá los botones del último.».
   - **Sólo guarda el toque.** Guarda únicamente «Confirmar» de la última revisión. Un «sí, guardalo» por escrito vuelve a
     mostrar ese resumen con sus botones. La IA no tiene cómo confirmar: una capacidad sólo lee o propone
     (`AiAssistantCapabilityBoundaryTests`).
   - **Cancelar** vale con el botón o con palabras, y sigue CC-D6. Ante la duda se pregunta.
   - **El orden.** Como los toques que crean (AB-350), con una carga en curso la vuelta del contacto atiende sus mensajes
     pendientes en el orden de `InboundSequence`. Usa la cola (`whatsapp-inbound`, por contacto y en serie) y el lock del
     contacto que ya existen.
     - Un toque se resuelve y se marca antes del mensaje que le sigue. Por eso «Confirmar» seguido enseguida de un texto guarda
       primero y después atiende el texto, ya sin carga.
     - Un toque que llega mientras se interpreta un mensaje anterior espera esa interpretación. Si la carga cambió, es un botón
       viejo.
     - Ninguna transacción queda abierta mientras se espera a la IA: preparar, correr y completar van por separado, como hoy.
   - **Confirmar en pasos.** Es un coordinador de pasos (enmienda del
     [ADR 0001](../../decisions/0001-transaccion-explicita-por-caso-de-uso.md)), como la respuesta del Flow:
     1. Se comprueban acceso, vínculo, vigencia y archivos, y la carga pasa a «confirmando» con el recibo de su revisión.
     2. Formularios captura con ese recibo y vuelve a comprobar permiso y vigencia dentro de su transacción.
     3. La carga pasa a confirmada con el número, o vuelve a «en curso» con el motivo.

     Una propuesta sin problemas no es una respuesta completa: el modo propuesta no informa lo obligatorio que falta ni los
     ítems por debajo del mínimo, y deja lo calculado en las respuestas. Lo que se guarda pasa siempre por la captura
     (`Normalize`).

     Qué cubre:
     - Un mensaje que encuentra la carga «confirmando», después de un reinicio o de una falla, repite primero la captura con
       el mismo recibo, que devuelve el mismo resultado. Recién después se atiende.
     - Cancelar no le gana a un «Confirmar» ya tomado: contesta con el número y no promete anular. Un toque repetido devuelve
       el mismo número.
     - La captura escribe las copias antes de su transacción. Las que un rechazo deja sin registro las borra el barrido de
       hoy (`PrivateFileCleanupService`): no hace falta otro mecanismo.
5. **Cambio o falla.** Atención manual sigue CC-D9 y otra versión, CC-D10.
   - **No se guarda, y se dice,** si el formulario se dio de baja, pasó a «Sólo en la app» o dejó la conversación, o si cambió
     el vínculo o el permiso. Un envío del formulario de WhatsApp sí responde hasta su vencimiento después de una baja
     ([formularios](../../features/formularios.md)), pero la carga no tiene un envío sellado: comprueba la vigencia al
     confirmar.
   - **Un proveedor:** una lectura incierta sigue las garantías que ya existen para efectos externos.
   - **El operador** (CC8-A):
     - La franja sale con `whatsapp.read` y no muestra valores.
     - «Ver la carga» trae los valores sólo con `formrecords.read`, como una respuesta en el hilo
       (`WhatsAppChatQueryService`). Sin ese permiso no aparece.
     - «Descartar la carga» pide `whatsapp.send`, el permiso de pasar a atención manual (`WhatsAppChatModeService`), con
       revisión esperada (409).
     - Los permisos se leen en cada pedido. Si se revocan con el diálogo abierto, la próxima lectura vuelve sin valores y
       descartar devuelve 403.
6. **Registro ordinario.** Un puerto neutral hacia Formularios: se extiende `IStructuredRecordSink` o se suma uno, pero
   Formularios arma la oferta de catálogos al confirmar, como en la carga desde la app; comprueba que la versión siga ofrecible
   para conversar, porque el sink de hoy acepta cualquier versión publicada y no mira `AppOnly` ni la baja; y devuelve el error
   con su pregunta e ítem. Numeración, archivos, auditoría, reglas, aprobación y acciones son los de siempre, sin simular una
   respuesta de Meta.
   - **La captura es un modo propio.** Como en la carga desde la app, la oferta la arma Formularios y queda fuera de la huella.
     Así, un reintento con el mismo recibo devuelve el mismo número aunque un catálogo haya cambiado después de guardar.
   - **Un recibo por revisión.** Cada revisión sella el suyo (un `Guid`). Un rechazo guarda su recibo, así que después de un
     error el próximo resumen es otra revisión, con otro recibo.
   - **El origen.** El conversacional entra por `IStructuredRecordOriginSource`: la fuente de WhatsApp
     (`WhatsAppStructuredRecordOriginSource`) reconoce también el recibo de una carga confirmada. Planilla, detalle y Excel
     muestran la misma respuesta.
7. **El turno.** Con una carga en curso, el turno ofrece un juego propio y chico (leer la carga con su formulario, proponer
   cambios, la intención de confirmar, cancelar u otro pedido, y derivar) en lugar del catálogo general, dentro del tope de 16
   definiciones. Los topes siguen CC-D7.
   - **La lectura de la carga nunca pasa de 16 KiB,** porque una lectura mayor corta el turno.
     - El peor caso se mide al publicar, como el compilador del Flow mide el de su respuesta (`WhatsAppFlowCompiler`): la
       definición que lee la carga, sin los ítems de catálogo, más cada pregunta llena hasta su largo máximo. Se cuenta en bytes
       UTF-8 del JSON que arma el motor.
     - Si no entra, esa versión no se ofrece conversando y el editor nombra las preguntas que más pesan. Bajar un largo máximo
       la hace entrar.
     - Así ninguna carga se pierde por su tamaño.
   - **El pedido nuevo después de cancelar** lo atiende el turno general, no el juego de la carga. Una respuesta redactada pasa
     por los controles del ADR 0021 (`WhatsAppDraftedReplyPolicy`), y la carga sólo usa textos fijos.
8. **Configurar y publicar.** Lo de CC-D1.
   - **Los modos.** La versión sella sus modos de canal, en lugar de sumar otro sí o no junto a `AppOnly`. Las de hoy se leen
     como «sólo el formulario de WhatsApp» o «sólo en la app».
   - **Sólo conversación** no crea un Flow y publica al instante, sin Meta. «Enviar formulario», las plantillas y las
     sugerencias que mandan un Flow no la ofrecen.
   - **El aviso del editor** nombra las preguntas que no se cargan conversando y las que hacen que el formulario lleno no
     entre en la lectura (regla 7). Con el formulario de WhatsApp marcado es un aviso y la conversación no se ofrece para esa
     versión. Sin él, es un problema que apaga «Publicar».
   - **Hasta ofrecerla.** El contrato admite el modo desde E3, y la casilla oculta no alcanza para que nadie lo use.
     - Como `form-channels` (`FormClientCapabilitySource`), el servidor declara `form-conversation` sólo si hay registrado un
       canal que carga conversando. WhatsApp lo registra recién en E6; antes, sólo lo registran las pruebas.
     - Sin esa capacidad, guardar o publicar con la conversación es un error con su código, no un valor que se ignora.
   - **Quién lee las versiones.** Relevado el 2026-12-13. Con «Sólo en la app», `ListVersionsAsync` dio 500 por leer perfiles
     que no había. E3 confirma cada fila con una prueba.

     | Quién | Hoy | Con sólo conversación |
     | --- | --- | --- |
     | Enviar formulario y su selector (`FormSelectionReader.FindAsync` y `ListAsync`, `WhatsAppFormSendPolicy`), plantillas, sugerencias que mandan el Flow (`ListSuggestionTargetsAsync`, `FormSuggestionReader.FindOptionsAsync`), «Abrir formulario» del asistente, documentos y planillas que prellenan el Flow (`FormReceivedDocumentReader`, `FormDocumentProposalReader`) | `ChannelVersions` | Sólo versiones con formulario de WhatsApp |
     | Candidatos, lista, aclaración y prellenado del asistente (`ListAssistantAsync`, `FindAssistantAsync`, `ListChannelFormsAsync`, `HasEligibleAsync`) | `ChannelVersions` | Según los modos: conversar o «Abrir formulario» |
     | Formularios que faltan (`FormMissingRequestReader`, O55) y el «sólo en la app» de las sugerencias (`FormSuggestionReader`) | `AppOnly` | Sólo conversación no es «sólo en la app» |
     | Publicar: `FormPublicationChannelVerifier`, `FormPublicationAcceptanceService` (el replay mira `Profiles.Count == 0`; sin canales y sin lectura de documentos según `AppOnly`), `BusinessFormPublicationService` y `FormPublicationStatusService` | «Sin perfiles» o `AppOnly` es «sin WhatsApp» | Por los modos: sólo conversación publica sin canales, toma `PublishedCultures` y no sella lectura de documentos |
     | Despacho y bajas del Flow (`FormPublicationDispatchService`, `WhatsAppFlowDispatchService`, `WhatsAppFlowDeprecationService`, `FindBindingAsync`) | Versiones con perfil | Igual: una versión sin Flow no llega, y si llegara da `FormUnavailable`, no 500 |
     | Respuestas: `ListVersionsAsync` (lee `PublishedCultures` desde F27), planilla, detalle, cadena y aprobaciones; la vista previa da `NotAvailable` | Sin perfil | Igual |

**Mapa de implementación.** Las rutas parten de `src/ArquitecturaBase.Application/` salvo que digan otra cosa; se confirman en
cada etapa leyendo sus `AGENTS.md`, sin acoplar los módulos opcionales entre sí:

- **Formularios**, en `Modules/BusinessForms/`:
  - `Services/FormRecordAnswerPolicy.cs`: los modos del ADR 0037.
  - `Services/BusinessFormRecordRecorder.cs` y `BusinessFormFileRecorder.cs`: la captura, el recibo, la huella y las copias.
  - `Services/BusinessFormPublicationService.cs`, `FormPublicationAcceptanceService.cs` y `FormPublicationChannelVerifier.cs`:
    publicar.
  - `Channels/FormClientCapabilitySource.cs`: las capacidades que ve el front.
  - `Channels/BusinessFormAssistantCapabilitySource.cs` y `BusinessFormDocumentAssistantCapabilitySource.cs`.
  - En Infrastructure, `Modules/BusinessForms/Persistence/Readers/FormOfferableVersionQuery.cs` y los lectores de la tabla de la
    regla 8.
- **Núcleo:** `Interfaces/Channels/IStructuredRecordSink.cs` e `IStructuredRecordOriginSource.cs` (los puertos), y
  `Services/Files/PrivateFileCleanupService.cs` (el barrido).
- **WhatsApp**, en `Modules/WhatsApp/`:
  - `Services/WhatsAppFlowReplyService.cs`: la captura de hoy, un coordinador de pasos.
  - `Services/WhatsAppAssistantSupportService.cs` y la autoría: el resumen con «Cambiar algo».
  - `Services/WhatsAppAssistantDispatchService.cs` y `WhatsAppAssistantCapabilityPolicy.cs`: el turno.
  - `Services/WhatsAppChatQueryService.cs` y `WhatsAppChatModeService.cs`: el operador.
  - `Services/WhatsAppFlowCompiler.cs`: el peor caso que se mide al publicar.
  - `Channels/WhatsAppStructuredRecordOriginSource.cs` y `WhatsAppReceivedDocumentRetentionSource.cs`: el origen y las copias.
  - En Infrastructure, `Modules/WhatsApp/Persistence/Readers/WhatsAppAssistantReader.cs` (los toques) y
    `WhatsAppInfrastructureRegistration.cs` (la cola `whatsapp-inbound`).
- **IA**, en `Modules/ArtificialIntelligence/Services/`: `AiAssistantCapabilityCatalogPolicy.cs` (el tope de definiciones) y
  `AiAssistantExecutionService.cs` (el límite de lectura).
- Front, en `ArquitecturaBaseFront`: el editor de formularios, el diálogo de publicar, el chat del operador y sus contratos.

**Etapas y aceptación** (cada casilla con TDD donde hay lógica: test rojo, implementación, test verde; build y tests rápidos del
área, revisión del diff y resumen al cerrar). Cada etapa entra registrada y sin ofrecer (I4). E2 lee los modos y E3 los
escribe, un despliegue después. E3 y E4 tocan archivos distintos y pueden ir en paralelo después de E2. La correspondencia con
los cortes de la propuesta está en el tablero CC7; la revisión del 2026-12-13 pasó los modos de E3 a E2.

- [x] **E0 · Decidir y dibujar** (antes C0). Hecho el 2026-12-13: tableros CC1 a CC8, CC-D1 a CC-D10 y CC8-A, la enmienda del
  ADR 0034, el diseño del front y AB-338.
- [x] **E1 · Validar por pregunta** (nueva). Las etapas 1 y 2 de C1 (AB-152), que aplican el ADR 0037. Están en
  [procesos cargados a mano](../2026-11-19-procesos-cargados-a-mano.md), «Etapas de C1»:
  - los manejadores por tipo reemplazan a `FormScalarPrefillPolicy`;
  - `FormRecordAnswerPolicy` pasa a tener los modos captura y propuesta, con pregunta, ítem y código.

  La captura de hoy no cambia: pruebas de oro.

  **Hecha y revisada el 2026-12-13** (AB-153 y AB-154):
  - `FormAnswerTypeIndex` reúne un manejador por `FormQuestionType` (`Services/AnswerTypes`) y `FormProposabilityPolicy`
    (`Services/AnswerProposals`) es la única regla de qué se propone, con su motivo (`FormProposalErrors`);
  - `FormRecordAnswerPolicy.Check` devuelve cada problema con su pregunta, su ítem desde 0 y su código. En propuesta, lo
    obligatorio puede faltar y lo inválido queda afuera; los ítems que pasan el máximo se recortan y se informan.
- [x] **E2 · La carga en curso** (antes C2). Sin IA.
  - **Los modos sellados por versión, sólo para leer:** el dominio, la migración y la consulta de las versiones que se cargan
    conversando. Todavía no los escribe nadie: las pruebas siembran las versiones.
  - **La carga:** su revisión con su recibo, el vencimiento sellado, la pausa, la cancelación y la propiedad.
  - **Confirmar en pasos:** el puerto hacia Formularios con el modo de captura, la oferta, la vigencia y el origen.
  - **Los archivos:** las copias del chat y su comprobación.

  Pruebas:
  - validación, permisos y vigencia contra la versión sembrada;
  - confirmar contra cancelar y contra cambiar;
  - toques en orden, y «Confirmar» seguido de un texto;
  - repetición y reinicio en «confirmando»;
  - un archivo que la retención borró;
  - un catálogo que cambió durante el reintento.

  Integración con PostgreSQL: un solo registro con sus efectos, ninguno si se cancela, el origen leído y la purga de los
  valores.

  **Hecha y aprobada en la revisión adversarial del 2026-12-14** (AB-355 y AB-365), sin ofrecer: los modos que se leen, la
  captura conversando con su recibo, la carga en curso, confirmar en pasos con su reintento y su abandono a una persona, el
  orden de los toques, los archivos del chat y el origen. Lo vigente está en
  [WhatsApp](../../features/whatsapp.md#carga-conversacional--ab-338-e2-2026-12-13); lo que sigue, abajo.

  **Tramo de Formularios hecho el 2026-12-13** (AB-355), sin ofrecer.
  - La versión guarda `ChannelModes` (columna nullable; nulo es una versión anterior: formulario de WhatsApp, o sólo la app
    con `AppOnly`). `FormOfferableVersionQuery.ConversationVersions` es la consulta; nadie escribe el modo todavía.
  - `IStructuredRecordSink.CaptureConversationAsync`: Formularios arma la oferta, la huella no la lleva, la vigencia
    (`Forms.Record.ConversationUnavailable`) y el permiso se comprueban dentro del límite, y el rechazo vuelve con su pregunta
    e ítem. Queda con `EnteredInApp` en falso y su recibo; el origen lo lee el tramo de WhatsApp.
  - **Para E3:** `ChannelVersions` sigue restando sólo `AppOnly`; al escribir los modos, una versión de sólo conversación
    tiene que salir de ahí y de los demás consumidores de la tabla de la regla 8. E3 ajusta los lectores de esa tabla en el
    mismo despliegue en que suma el modo al contrato, y no sella el modo conversación cuando el chequeo de las reglas 7 y 8
    dice que no entra: `ConversationVersions` toma el modo sellado como «se puede ofrecer».
  - **Para el tramo de WhatsApp:** `ConversationUnavailable` cubre dos casos. Ante ese rechazo, WhatsApp relee la versión
    que hoy se conversa: si hay una, la carga pasa a ella (CC-D10); si no hay, no se guarda y se dice (regla 5).

  **Tramo de WhatsApp hecho el 2026-12-13 y aprobado el 2026-12-14** ([AB-365](https://ezequielellena0003.atlassian.net/browse/AB-365)),
  sin ofrecer.
  - La carga en curso (`WhatsAppConversationalLoads`, una por conversación): la versión, los valores por clave de pregunta, los
    archivos del chat con su pregunta y su tipo, la revisión con su recibo y el vencimiento sellado en cada cambio. Al confirmar,
    cancelar o vencer se vacían los valores; la retención diaria vence las que nadie retoma, sin escribirle a nadie.
  - Confirmar en pasos (`WhatsAppConversationalLoadService`, en `StepCoordinators`): toma el recibo, captura por el puerto y
    guarda el número o el motivo; una carga «confirmando» repite primero la captura. Los tres botones entran en el orden de
    AB-350, y uno viejo contesta el texto fijo. También la pausa de atención manual, el descarte del servidor, los archivos que
    borró la retención y el origen. Detalle en [WhatsApp](../../features/whatsapp.md#carga-conversacional--ab-338-e2-2026-12-13).
  - **CC-D10:** `IStructuredRecordSink.FindConversationMoveAsync` dice la versión que hoy se conversa y lo que sigue de la
    carga; lo implementa Formularios (AB-355).
  - **Para E4:** la carga guarda los valores por la clave de la pregunta, que es lo que toma la captura; la lectura de E3
    (`StructuredConversationQuestion`) trae el `FieldId`. Acordado al cerrar E3: la propuesta lleva el `FieldId`, como las
    demás herramientas del asistente, y E4 lo traduce a la clave.
  - **Revisión del 2026-12-14:** el reintento de «confirmando» manda los archivos sellados al tomar el recibo, así que el
    dueño contesta lo que guardó sin leer la copia; cinco fallas en 15 minutos pausan la carga y la pasan a una persona sin
    gastar el recibo, que ninguna revisión reemplaza (`ReceiptUncertain`: el próximo «Confirmar» lo repite); un rechazo gasta el
    resumen y sólo entonces E4 muestra otro con `Reissue`; si Formularios no puede tomarla ahora, el mismo resumen vuelve a
    probar; un archivo toma su tipo en la versión nueva, y el toque espera el turno anterior sin reemplazarlo.
  - **Para E6:** una composición con la captura real de Formularios, que una prueba de WhatsApp no puede escribir
    (`ModuleBoundaryTests`).
- [x] **E3 · Configurar y publicar** (antes C1). Escribe los modos, un despliegue después de E2:
  - el contrato, y la capacidad `form-conversation` con su error cuando falta;
  - la compatibilidad y el peor caso de la lectura, con sus textos;
  - publicar sin Meta;
  - los consumidores de la tabla de la regla 8, con una prueba por fila;
  - el editor y el diálogo del front, con sus contratos.

  La casilla queda oculta y la capacidad sin declarar hasta E6.

  **Hecha el 2026-12-13 y aprobada en la revisión adversarial del 2026-12-14** (AB-366). Lo que sigue vigente está en
  [formularios](../../features/formularios.md#los-modos-de-whatsapp-el-formulario-o-conversando--cc1-a-2026-12-13). Para las que
  siguen:
  - **Contrato de la lectura:** la arma sólo `FormConversationReadingPolicy` de Formularios, el mismo armador que la medida de
    publicar. E4 se la pide por el puerto hacia Formularios, con las respuestas de la carga (`StructuredConversationAnswer`), la
    contesta con el estado `read` y declara `OutputBytes` 16384. Cambiar la forma ajusta la medida con ella.
  - Los candidatos del asistente son los del formulario de WhatsApp; E4 suma la consulta y la propuesta de cargar conversando
    (`ConversationVersions`).
  - **Diálogo de baja (E4):** para una versión conversando, falta el renglón «las cargas en curso no se guardan»; es texto nuevo
    de un diálogo y va con su tablero.
  - E6 registra `IStructuredConversationChannel`.
- [x] **E4 · Conversar por texto** (antes C3). El juego de herramientas de la carga:
  - faltantes, resumen y resumen largo, también con una respuesta que no entra en un mensaje;
  - cambios y botones viejos;
  - «sí, guardalo» por escrito;
  - cancelar con palabras, con el pedido nuevo en el turno general;
  - otro formulario y atención manual;
  - la vista del operador (CC8) con sus permisos y su revocación;
  - los topes.

  **La vista del operador, programada el 2026-12-14** ([AB-367](https://ezequielellena0003.atlassian.net/browse/AB-367)), sin
  ofrecer y para revisión adversarial: la franja, «Ver la carga», «Descartar la carga», el toque en pausa y la respuesta guardada
  ([reglas](../../features/whatsapp.md#la-vista-del-operador-cc8-a-e4-ab-367)). El puerto de lectura es
  `IStructuredConversationSource`. La hora del resumen de un toque sólo se conoce para la revisión actual.

  Hoy cada problema estructural sale como `Forms.Record.InvalidResponse`. Para decir por qué no se tomó un dato («no es
  una opción», «no es una fecha»), E4 suma los códigos que use, en `FormRecordErrors`.

  Pruebas de respuestas ambiguas, fallas del motor, modo manual y continuidad con el asistente, sin que la IA confirme por la
  persona.

  **La conversación, primer corte del 2026-12-14** ([AB-368](https://ezequielellena0003.atlassian.net/browse/AB-368)), sin
  ofrecer:
  - Formularios: `IStructuredConversationProposalSource` aplica por `FieldId`, en el modo propuesta, lo que propone el asistente
    (una opción por id o por las palabras de su nombre, la opción con que empieza, condiciones y cálculos del servidor) y devuelve la
    lectura de E3, las respuestas por clave, las líneas del resumen y cada dato no tomado con su código. Los códigos por motivo
    están en `FormRecordErrors` (`NotAnOption`, `AmbiguousOption`, `NotADate`, `NotANumber`, `NotYesOrNo`, `TooLong`, `NotAsked` y
    `AnswerRequired`).
  - WhatsApp: `WhatsAppConversationalLoadTextPolicy`, los textos fijos de faltantes y del resumen, también el largo con «(sigue)».
    Todavía no los usa ningún turno.

  **La conversación, segundo corte del 2026-12-14** (AB-368), sin ofrecer y para la revisión adversarial del chat de diseño antes
  de E5. Las decisiones del titular de ese día están aplicadas: pedir otra cosa en el mismo mensaje, el resumen de hasta seis
  mensajes, la pregunta por tipo, «revisá» con las palabras tal cual y el tope de 20. Las reglas vigentes, en
  [WhatsApp](../../features/whatsapp.md#la-conversación-por-texto-e4-ab-368).
  - **El turno de la carga:** `whatsapp.form-load@1` (la lectura de E3, precargada, `OutputBytes` 16384) y
    `whatsapp.form-load.propose@1` (cambiar, guardar, cancelar, cancelar y pedir otra cosa, la duda, otro formulario y una persona),
    registradas sin ofrecerse (I4). Con una carga en curso el despacho sella ese juego chico en lugar del catálogo general y cuenta
    el interpretado en la carga (`InterpretedCount`, migración `AddConversationalLoadInterpretedCount`).
  - **Completar:** faltantes de a uno con texto fijo por tipo; el resumen con los botones de la revisión nueva, en hasta seis
    mensajes (`CreateLoadMessage`); «sí, guardalo» vuelve a mostrar el resumen (la misma revisión, o `Reissue` sólo después de un
    rechazo) y la IA nunca confirma; lo que no se tomó, con su motivo; «(revisá: dijiste «…»)» sólo con las palabras tal cual.
  - **Cancelar con palabras** cancela; con otro pedido, la misma referencia vuelve a interpretarse con el catálogo general en la
    vuelta siguiente, que despierta el cambio (`Reinterpret`, CC-D6). Ante la duda pregunta con el resumen; otro formulario pide cancelar primero.
  - **Topes:** 20 interpretados por carga (`MaxLoadInterpreted` en los límites del agente, 20 por defecto), y al pasarlo deriva con
    la carga en pausa; sus mensajes no gastan las respuestas del día. La vuelta de la atención manual sigue con el turno de la carga.
  - **Pruebas:** dominio y Application (`WhatsAppConversationalLoadTurnTests`, `WhatsAppConversationalLoadCapabilitySourceTests`),
    vistas en rojo con el turno desconectado del despacho; integración con PostgreSQL (`.Turn`): el turno real seguido del
    «Confirmar» real, «sí, guardalo» sin guardar, y cancelar con otro pedido.
  - **Falta de E4:**
    - Empezar una carga desde la propuesta de formulario de una versión conversando: Formularios suma `ConversationVersions` a los
      candidatos y a la propuesta, y WhatsApp la acepta gastando un ofrecimiento del día, sin otra definición en el turno general.
    - CC-D10 preguntando lo nuevo y mostrando el resumen después de la mudanza (hoy contesta el texto de E2).
    - Los textos del diseño para guardada, cancelada y vencida. «Listo: guardé *INC-000042*. La ves en la app: …» y «Queda por
      aprobar.» piden el número con su formato, el enlace y la aprobación, que `StructuredRecordCaptureResponse` no trae (sólo
      `Number`): hace falta decidir si el puerto los suma. Cancelada y vencida nombran el formulario, que hoy el toque no lee.
    - En el front, cuando haya tablero: el campo del tope en «Límites» y los textos de los motivos `loadInterpretedLimit` y
      `loadAskedPerson`, que hoy se ven como «Lo derivó el asistente».
  - **Parte 3, del 2026-12-14** (AB-368): corregido de la revisión `5ba95142f` (recibo incierto, cancelar sin prometer),
    `6cd6ce48c` (archivos preguntados, «(revisá)» contra lo escrito, «(cambió)» en lo deducido, escape y sangría, más de 4.096,
    más de seis mensajes deriva), `e180cbb79` (opción inicial con `Starting`, catálogos de más de 200, «No tomé» sólo de lo
    cambiado, lectura sin lo oculto, `NotStorable`), `cae2d6957` (la ráfaga con agente, el tope al volver de una persona) y
    `GetBySourceAsync` con el ordinal 0; diseño del front `b86ca4a6`. Hallazgo de AB-367 al cerrar: la guarda de salida
    (`WhatsAppOutgoingSendGuard.ValidateAssistantContentAsync`) no reconocía los botones de la carga (`FORM_CONVERSATION:` y
    `FORM_LOAD_ANSWER:`), así que ningún resumen ni pregunta con opciones salía a Meta; lo arregla AB-367 con su prueba que manda
    de verdad. **Queda para la parte 4** (la sesión se cerró por contexto
    y cupo): el toque `FORM_LOAD_ANSWER:` decodificado por el servidor sin el modelo (el id lleva pregunta y valor; el despacho
    devuelve el trabajo sin operación y lo completa como `CompleteConfiguredAsync`; uno viejo contesta como botón viejo), la nota
    de cancelación en el ordinal libre, y B1 a B3 (empezar desde la propuesta, CC-D10 con el resumen, los textos de guardada con
    número, enlace y aprobación, y los que nombran el formulario), con sus pruebas: un `FORM_LOAD_ANSWER:` viejo y el turno
    general completo después de `Reinterpret`. Para B1: candidatos y validación leen `FormSelectionReader.Assistant()`
    (`Sendable()`), que deja afuera una versión sólo conversando, y un ofrecimiento se cuenta en `CountOffersAsync` por la
    salida del Flow, así que una carga que empieza tiene que sumarse ahí; el turno general está en el tope de 16 definiciones.
  - **Parte 4, del 2026-12-14** (AB-368), sin ofrecer y para la revisión adversarial de las partes 3 y 4 juntas, antes de cerrar E4:
    - **El toque de una opción** lo decodifica el servidor, sin el modelo y sin contarlo entre los interpretados: el despacho
      devuelve el trabajo sin operación y lo completa por `CompleteConfiguredAsync`. El id sigue siendo
      `FORM_LOAD_ANSWER:{carga}:{revisión}:{lugar}`, el que valida la guarda de AB-367 (decisión del chat de diseño del 14/12).
      Alcanza con la revisión porque fija los valores y la versión (una mudanza es otra revisión): el servidor relee la primera
      pregunta que falta y toma la opción de ese lugar. Lo que la revisión no fija, una opción de catálogo apagada o reordenada,
      cambia el título de ese lugar, y se compara con el tocado. Otra revisión, una carga terminada u otro título contestan como
      botón viejo. `TryParseAnswer` entra con este commit; la guarda sigue siendo de AB-367.
    - **La nota de cancelación** toma el próximo lugar libre del mensaje (`CountActionsAsync`), y la respuesta general o la carga
      que empieza después van detrás (`taken` en `CreateAction` y `CreateLoadMessage`).
    - **B1:** los candidatos, el prellenado y la aclaración toman las versiones que se conversan (`Converses`). WhatsApp empieza la
      carga con los valores propuestos («Vamos a cargar *…*.»), aunque la versión tenga también formulario de WhatsApp, y vuelve
      al formulario de WhatsApp sólo si Formularios no la puede leer. La referencia queda con su formulario y `CountOffersAsync` la
      cuenta como el ofrecimiento del día, una sola vez aunque antes se haya preguntado cuál. El turno general sigue con sus 16
      definiciones.
    - **B2 (CC-D10):** después de la mudanza, «El formulario se actualizó…» con lo nuevo preguntado o el resumen de la revisión nueva.
    - **B3:** la captura conversando devuelve `StructuredRecordPresentation`: el número con su prefijo, la ruta de la app y si queda
      por aprobar, con el criterio de la carga desde la app. La guardada dice «Listo: guardé *INC-000042*. La ves en la app: …»
      (sin enlace si no hay dirección pública), y cancelada y vencida nombran el formulario, leído sin valores.
    - **Cerrada el 2026-12-15** (AB-368): resueltas las diez medias, las catorce bajas y los once casos de prueba de arriba, incluyendo `FORM_LOAD_ANSWER:{carga}:{revisión}:{pregunta}:{lugar}` coordinado con la guarda de salida, `ReviewFieldIds` y `DefaultFieldIds` persistidos en `ReviewJson` compatible hacia atrás, `CanCreateAsync` en inicio y cambios, separación `SendsChannelForm` / `Converses`, catálogos de más de 200 opciones con `ExactOptionRequired` y pruebas de dominio, Application e integración con PostgreSQL.
  - **Parte 5, cerrada el 2026-12-15: la revisión adversarial de las partes 3 y 4** (chat de diseño, 2026-12-14). No hubo hallazgos altos:
    la IA no guarda ni confirma, no hay bucles, se respeta I4 hasta E6 y la captura del Flow no cambió. Corregido todo lo de abajo:
    - **Orden.** E5 tiene su etapa 2 a medias en `WhatsAppConversationalLoadTurnPolicy`, el despacho, el lector y
      `WhatsAppConversationalLoadTextPolicy`. Primero va lo de Formularios y las pruebas; esos archivos se tocan recién cuando su
      commit (AB-376) esté en `git log`, y sobre ese `HEAD`.
    - **Medias:**
      1. `StartLoadAsync` sólo mira el cupo del día. Al empezar, aplicar también lo de `AcceptAsync` del automático: el
         formulario rechazado (`ExistsDeclinedAsync`), una oferta sin resolver (`ExistsUnresolvedOfferAsync`) y el bucle de una
         sugerencia (`CreatesAutomaticLoop`).
      2. Una sugerencia después de una captura (`SourceRecordId`) no empieza una carga: sigue mandando el Flow, como «Always».
         B1 es sólo para candidatos, prellenado y aclaración.
      3. Separar los usos de `FormSelectionReader.Assistant()`, que pasó a `Active()`: lo que manda un Flow (manual, «Probar»,
         «Abrir formulario») usa `Sendable()`; lo que conversa, `Converses` (regla 8).
      4. Preparar el candidato de una versión que se conversa sin el tope de 200 opciones del Flow
         (`FormCatalogOptionsPolicy`, `CatalogTooLarge`): la conversación pregunta por palabras.
      5. Comprobar `formrecords.create` al empezar (dentro de la transacción) y en cada cambio, el toque decodificado y el turno
         con el modelo, y contestar la salida que hay (regla 1). Hoy sólo pasa por `RevalidateAsync`.
      6. «(revisá)» persiste en la carga (`ReviewFieldIds`) hasta que la persona lo dice tal cual o lo cambia. Lo leen el resumen
         siguiente, «sí, guardalo», «Cambiar algo» y el resumen después de un rechazo. Hoy `Lines` marca sólo lo del turno y
         `Propose` borra `ReviewJson`; es el camino normal de B1.
      7. El literal de «(revisá)» se compara por palabras o números enteros, con mayúsculas y acentos normalizados, no por
         subcadena: hoy «No» pasa con «norte», «Sí» con «así» y «1» con «15».
      8. El toque de una opción puede caer en otra pregunta: una opción apagada de una obligatoria ya contestada la vuelve la
         primera que falta, o hay dos preguntas del mismo catálogo. Hay que sumar al id un hash corto del `fieldId` (sin pasar el
         largo de Meta), verificarlo y ajustar `TryParseAnswer`. Este formato cambia lo que espera la guarda de AB-367: hay que
         coordinarlo con esa sesión o tocar su guarda sobre el `HEAD` del momento.
      9. El toque `FORM_LOAD_ANSWER` no puede tapar el texto anterior. Con agente, «fue ayer» seguido del toque «Alta» deja el
         texto sin interpretar (regla de whatsapp.md: un toque no reemplaza una interpretación en curso).
      10. El botón viejo de una pregunta (`AnswerReplacedAsync`): con otro título, la pregunta vigente con sus botones; con el
          recibo incierto, el resumen sellado con su texto; en una carga terminada, su propio texto.
      11. **Pruebas que faltan:**
          - B1 con PostgreSQL y el despacho real: pasado el cupo; pregunta y después elección con un solo ofrecimiento; con una
            carga activa; `made == null` con los dos modos y con sólo conversación; formulario rechazado; sugerencia después de
            una captura; modo manual.
          - B3 con `PresentAsync` real, y el toque repetido después de guardar.
          - Cancelada y vencida con nombre por la ruta del toque.
          - Más de 200 opciones con acentos, contando las lecturas.
          - El toque sobre dos preguntas del mismo catálogo.
    - **Bajas, a arreglar también:**
      - La aprobación del toque repetido, con `FormEntryRecorder.State`.
      - Con otra carga activa, pedir descartarla en lugar de callar (`StartAsync` devuelve `Stale`).
      - Una respuesta de inicio que no entra: con los dos modos, «Abrir formulario» en lugar de derivar.
      - Sólo conversación con `made == null`: derivar (H5).
      - Después de una mudanza, limpiar `ConversationUnavailable` si la propuesta siguiente no cambia nada, y leer con la opción
        inicial para las preguntas nuevas.
      - No empezar sin un `IStructuredConversationChannel` registrado.
      - «(por defecto)» depende de que nadie la cambió, no del valor, y un valor inicial no lleva «(revisá)».
      - Con «unsure» y «otherForm», sin «Confirmar» mientras falten obligatorias: preguntar lo que falta.
      - Catálogos de más de 200 sin coincidencia exacta: el texto pide el nombre exacto.
      - Cortar la ráfaga en el último saliente encolado, no en el aceptado por Meta.
      - No partir la negrita al cortar la lista de faltantes.
      - Sangría también después de `\r`, U+2028 y U+2029, y en `heard`.
      - Un texto no guardable con `MaxLength` nulo da `NotStorable`, no `TooLong`.
      - `MinFiles` en `Missing` pasa a E5.
    - **Cómo se cierra:** TDD viendo el rojo, por el carril con lo afectado y `ArchitectureTests`, y commits con el índice
      privado.
  - **Revisión adversarial del segundo corte** (chat de diseño, 2026-12-14), lo que pidió: Alta: con el
    recibo incierto el resumen no muestra cambios («no cambio nada», texto fijo). Medias: `document` como archivo; «(por defecto)»
    mientras nadie la cambió, y vaciarla si es opcional; «(revisá)» en todo valor que no esté tal cual en lo escrito durante la
    carga, con el formato escapado y las líneas largas indentadas; la ráfaga con agente lee todos los mensajes sin atender; el
    tope se reinicia al volver de la atención manual; faltantes y «No tomé…» partidos en 4.096; `FORM_LOAD_ANSWER:` decodificado por
    el servidor (uno viejo contesta como botón viejo); cancelar con el recibo incierto no promete «no guardé nada»; catálogos de más
    de 200 opciones y acentos preguntan en vez de elegir; `GetBySourceAsync` con varios mensajes. Bajas: más de seis mensajes deriva
    con un log, la lectura sin lo oculto por `ShowWhen`, «Confirmar» sólo sin obligatorias faltando (también fotos), la nota de
    cancelación en el ordinal libre, «(cambió)» también en lo deducido, sin «No tomé» cuando el servidor sacó el valor, y un texto
    no guardable no es `TooLong`.

- [x] **E5 · Audio, fotos y documentos** (antes C4). Transcripción, emparejado de archivos con la carga, leer o sólo adjuntar,
  quitar y reemplazar, cupo y archivo ilegible. Pruebas de audio antes y después de una foto, varios mensajes, cancelar durante
  una lectura y una foto sin leer.


  **Programada el 2026-12-14** ([AB-376](https://ezequielellena0003.atlassian.net/browse/AB-376)), sin ofrecer y para la revisión
  adversarial del chat de diseño. Las reglas vigentes, en [WhatsApp](../../features/whatsapp.md#audio-fotos-y-documentos-e5-ab-376).
  - **Bajar y leer:** con una carga del mismo actor y vínculo, la foto o el documento se bajan enseguida y se leen sólo como sin la
    carga; adjuntar nunca lee. El ilegible es el rechazo de DOC4, una vez y con su motivo.
  - **Adjuntar:** foto a las preguntas de fotos (a una de documentos si no hay), PDF o Word sólo a documentos; con más de una pregunta,
    a cuál va; llena de uno, «¿Lo reemplazo?»; llena de varios, cuál saco o no la sumo; tope de diez por carga. Un archivo solo y sin
    leer lo atiende el servidor, sin el modelo y sin contar en el tope de 20.
  - **Lo que pregunta una revisión** queda en la carga (`PendingJson`, cifrado, migración `AddWhatsAppConversationalLoadPending`) y
    el toque `FORM_LOAD_ANSWER:` lo relee; la revisión siguiente lo olvida.
  - **Leer:** con un archivo leído, un valor que la persona no escribió se ofrece («¿Lo uso como …?») y sólo el sí lo toma.
  - **Quitar:** la intención `removeFile` (con `file`) de `whatsapp.form-load.propose@1`, por hora o nombre; si puede ser más de uno,
    pregunta cuál.
  - **El resumen** cuenta y nombra los archivos con «(cambió)» y una pregunta de archivos falta hasta su mínimo.
  - **Revisión adversarial corregida el 2026-12-15** (AB-376): escape de marcas con `U+200C` (aceptado por `IsVisibleBody` y aplicado también en `LoadFileRemoved` y `LoadDocumentGone`), descriptores cargados al tocar opciones y al mudar de versión, limpieza de `Pending` con avance de revisión al elegir «No» / «Dejar el anterior» / «No la sumo», atención en orden de `InboundSequence` de ráfagas de archivos de una carga activa, validación de copias retenidas antes del resumen y al responder un `Pending`, filtro de problemas/sin cambio y corte `> 1.024` en `AskUse`, degradación a `Stored` ante falla o cupo de lectura con copia ya guardada, cierre `EndForLink` en el despacho si cambió el vínculo, `Room` antes que `LoadFull` y completado por `removeFile` escrito, poda de preguntas ocultadas o excedentes tras `CC-D10`, numeración de títulos duplicados sin distinguir mayúsculas con corte por grafemas y horas `H:mm` sin cero inicial.
  - **Pendiente:**
    - Con un archivo leído y una pregunta sobre dónde va (a cuál, reemplazar o hacer lugar), lo que el archivo trae no se ofrece en
      ese turno; se puede decir por escrito después.
    - Un video o un sticker siguen como Media: no son fuente, así que la carga no dice que no los admite.
    - La lectura de la carga nombra las fotos por su archivo (`image.jpg`); la persona las nombra por su hora y el servidor la
      reconoce, pero el modelo no ve la hora.
- [ ] **E6 · Calificar, probar y ofrecer** (antes C5). Casos reales y adversos de extracción, ambigüedad, errores, cancelación y
  cambio de intención; integración con Meta y proveedor simulados; después, el piloto con WhatsApp, IA y almacenamiento reales
  (texto, audio, foto, obligatorios, corrección, cancelación y confirmación única). Recién ahí WhatsApp registra el canal que
  carga conversando, el servidor declara `form-conversation` y se muestra la casilla. Al
  terminar, el cierre de siempre: build sin advertencias, unitarios y arquitectura enteros, integración afectada y escenas del
  front afectadas; evidencia local, calificación del modelo y piloto real por separado; las reglas a `features` y a las
  premisas, y el plan retirado según la guía.
  - **Preparación offline cerrada el 2026-12-15** ([AB-375](https://ezequielellena0003.atlassian.net/browse/AB-375)), con `IStructuredConversationChannel` sin registrar en producción (I4):
    - **Arnés de calificación (`channel-form-load`):** 28 casos (21 en español, 7 en inglés) en `harnesses/assistant-qualification`, con `FormLoadOracle`, `FormLoadRunner` y 11 controles en `--self-test` (extracciones múltiples, fechas relativas, correcciones, deducción con `heard`, ambigüedad, cancelar, cancelar y pedir otra cosa, «sí, guardalo» e inyecciones para confirmar).
    - **Composición de punta a punta (`WhatsAppConversationalLoadCompositionTests`):** formulario sólo conversando creado y publicado por HTTP, webhook firmado, procesadores reales de entrada y salida, motor controlado, Meta simulado y captura real de Formularios: faltantes uno por vez y resumen con tres botones aceptados por la guarda de salida, corrección y botón viejo, confirmación única con enlace público (`IPublicOrigin`) y toque repetido, foto recibida por webhook adjuntada sin modelo y guardada en la respuesta, y cancelación por botón y con palabras.
  - **Guía del piloto vivo (falta el paso 2, con proveedores reales):**
    1. **Hecho el 2026-12-20:** `channel-form-load` en vivo con la conexión OpenAI local, 28/28 casos y 369/369 checks (`cc_form_load_20261220_08`). Antes se ajustó el oráculo (sello `connection@1`, deducción optativa, fecha imposible, `cancelAndAsk`, y lo que la persona escribe con nombres exactos de opciones vale, por decisión del titular); el detalle, en el [historial del arnés](../../../harnesses/assistant-qualification/README.md#historial-de-corridas). Para repetirla: `pwsh -NoProfile -File harnesses/assistant-qualification/run.ps1 -Live -CaseSet channel-form-load -RunId <runId> -OutputDirectory <dir>`.
    2. **En la instalación de un cliente con WhatsApp, por decisión del titular del 2026-12-21:** `dev` está apagado desde el 20/12. Con la versión del paso 3 publicada (ya trae registradas `whatsapp.form-load@1` y `whatsapp.form-load.propose@1` desde el paquete del 18/12, I4), probar con WhatsApp, OpenAI y Azure Blob reales: texto y audio con obligatorias, foto adjuntada, corrección antes de confirmar, botón de resumen viejo rechazado, cancelación sin guardar y confirmación única con enlace a la respuesta.
    3. **Hecho el 2026-12-21, antes del paso 2:** WhatsApp registra `WhatsAppConversationChannel` en `WhatsAppApplicationRegistration`, que enciende `form-conversation` y la casilla «Conversando con el asistente». Va antes del piloto porque la imagen que se prueba tiene que traerlo; enciende la carga sólo en la instalación a la que se le publica, y nada cambia hasta que alguien marca la casilla en un formulario. Las pruebas que miran el modo sin canal lo sacan del host (`WithoutConversationHost`).

**Dependencias abiertas:** el orden con C1, que comparte E1 (AB-152); la retención de las respuestas, todavía sin decidir (fila
«Formularios: retención de respuestas» del [índice](../README.md)), que no frena la purga de la carga; la calificación del
perfil de IA antes de ofrecer. Este plan no autoriza desplegar.

## Otros pendientes

Sin orden fijo; cada una necesita su tablero y su decisión antes de programarse:
- catálogo con una consulta (Query/K5), solo si una lista no puede armarse con filtros ([ADR 0019](../../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md));
- intercambio cifrado con Meta: búsqueda en vivo, listas dependientes y listas largas;
- las listas dependientes por WhatsApp sin intercambio, con el `update_data` de LD2-A, cuando las dos preguntas van en la misma pantalla («Para después» del diseño de [elegir primero por un campo](../../../../ArquitecturaBaseFront/docs/design/carga-desde-la-app.md#elegir-primero-por-un-campo-ld1-a-a-ld3-a--2026-11-07));
- importar respuestas desde un Excel (fuera de alcance de la carga desde la app);
- descargar todas las fotos juntas desde el detalle de una respuesta;
- llamar a otro formulario, extendiendo «Qué sugerir después» con «Se carga sola», «Preguntar siempre» en la app y fotos y documentos en «Datos que pasan»: planeado el 2026-11-12 como la etapa 1b de los [tickets en Jira](../integraciones/estudio-2026-10-22.md#g-tickets-en-jira-desde-formularios), sin programar y sin depender de Jira;
- copiar definiciones (pendiente en [planes](../README.md));
- la IA propone «Renglones» al armar (decidido el 2026-11-04): una `propose-form@3` con el bloque y sus preguntas `repeated`, validada como RG1-A y RG6-A, registrada un despliegue antes de ofrecerla, con la tarjeta, el resumen de WhatsApp y «Crear borrador» con el bloque. Hoy la IA arma esas columnas como preguntas sueltas. Falta el visto bueno para la corrida real ([I-1](../../reviews/2026-11-18-barrido-documental.md#i-1-la-ia-propone-renglones-propose-form3));
- qué tipos nuevos del editor propone la IA (la pregunta «Ubicación», los títulos de sección, elegir primero por un campo y los demás del barrido): sin decidir. Cada uno es una versión nueva con su calificación, que puede ir junto con Renglones ([I-4](../../reviews/2026-11-18-barrido-documental.md#i-4-lo-que-la-ia-no-propone-de-los-tipos-nuevos-del-editor));
- R3, heredado de la Etapa 1 y por confirmar con WhatsApp: que la tarjeta del chat muestre la versión y el idioma de la respuesta y una señal explícita de que el mensaje se purgó, sin inferirla de `Body=null`. Se cierra cuando el usuario confirma con el tablero R3 si sigue haciendo falta; si sí, el dato va en la lectura del chat, con su texto y su test;
- varios países y más idiomas.

Decididos para después, sin tablero: cargar en nombre de otra persona, ofrecer en la app «qué cargar después», borradores guardados y carga sin conexión.
