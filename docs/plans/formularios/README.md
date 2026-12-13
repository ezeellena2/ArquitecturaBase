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

**Estado:** diseño decidido el 2026-12-13, sin programar ni habilitar (AB-338). Sobre el lienzo
[Carga conversacional por WhatsApp](https://claude.ai/artifact/D41dC9rJ3qwLUCC4TFumKU) el usuario eligió lo recomendado en
CC-D1 a CC-D10 («Sí, las A»); las pantallas elegidas están en el
[diseño del front](../../../../ArquitecturaBaseFront/docs/design/carga-conversacional.md). Reemplaza a C2 y a PC3 de
[procesos cargados a mano](../2026-11-19-procesos-cargados-a-mano.md), y la regla 6 del ADR 0034 quedó
[enmendada](../../decisions/0034-acciones-del-asistente.md#enmienda-2026-12-13-la-carga-conversacional-de-formularios) para
esto. El «Reporte de incidencia» de los tableros representa cualquier formulario configurable; no es de un rubro.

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

**Lo que hay hoy** (relevado contra el código el 2026-12-13):

- **Se reusa:** el resumen con botones y «Cambiar algo» de armar formularios (IA3-A) y del pedido al soporte, con «sólo valen
  los botones del último»; la transcripción de audios; la lectura de documentos; las copias privadas de fotos y documentos del
  chat; el emparejado de fotos con su pedido (diez minutos); la derivación; los topes del agente; los textos fijos por idioma, y
  la captura idempotente por recibo y huella (`IStructuredRecordSink`, que hoy sólo usa el Flow).
- **No existe:** un borrador de respuesta; un validador que diga qué pregunta falló (`FormRecordAnswerPolicy` devuelve `null`
  y la captura contesta `Forms.Record.InvalidResponse`, salvo CUIT, CBU, archivos y opción inactiva); publicar por WhatsApp sin
  Flow (`AppOnly` es un sí o no y `FormOfferableVersionQuery.ChannelVersions` sólo lo resta); lugar en el turno automático de
  WhatsApp, que usa 15 de las 16 definiciones; un origen «conversación» de la respuesta. Un número no tiene mínimo ni máximo y
  una fecha no tiene rango: no inventar esas validaciones.
- **Hoy un toque sólo se atiende si es el último mensaje** del contacto (`WhatsAppAssistantReader`), un mensaje nuevo cancela
  la interpretación en curso y el historial del modelo recorta cada mensaje a 500 caracteres.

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
- **CC-D8 · Vencimiento.** 24 horas desde el último cambio, con el ajuste de la sesión del formulario de WhatsApp
  (`FlowSessionLifetimeHours`, de 1 a 168).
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
2. **La carga en curso.** Una por conversación, en WhatsApp: versión, valores propuestos por pregunta, mensajes con archivos,
   revisión y estado (en curso, en pausa, confirmada, cancelada o vencida). Es la fuente de verdad, no el historial. Vence según
   CC-D8 y el aviso sale cuando la persona vuelve a escribir: la carga sólo contesta mensajes suyos, así que nunca escribe
   fuera de la ventana. Al confirmar, cancelar o vencer se vacían los valores. Los archivos son las copias del chat (hasta 10 MiB
   y 10 páginas, menos que los 25 MiB del formulario) y siguen la retención del mensaje. Otro formulario pide descartar la
   carga y nunca mezcla datos. Una carga cancelada no es un rechazo del formulario.
3. **Guía y precisión.** Pregunta lo que falta de a una pregunta. La IA propone y el servidor valida en el modo propuesta del
   ADR 0037, con el error en su pregunta e ítem; lo demás se conserva. Lo deducido sigue CC-D4. El resumen muestra todas las
   preguntas visibles, las vacías («—»), la opción inicial, lo calculado y los adjuntos, con «(cambió)» en lo que cambió. Si no
   entra en un mensaje con botones (1.024 caracteres), va completo en mensajes de texto de hasta 4.096, partidos entre preguntas,
   y los botones en un último mensaje corto. Nunca se recorta. Un archivo se nombra por su hora o su nombre, y si «sacá la foto»
   puede ser más de una, pregunta cuál.
4. **Confirmar y cancelar.** «Confirmar», «Cambiar algo» y «Cancelar» del último resumen; el id del botón lleva la carga y su
   revisión, y uno viejo contesta «Ese resumen ya cambió. Usá los botones del último.». A diferencia de los toques de hoy, cada
   mensaje de una carga se procesa en orden bajo su lock: un «Confirmar» seguido de un texto no se pierde. El recibo es la carga
   con su revisión: un toque repetido o un reintento devuelven el mismo número. Cancelar vale con el botón o con palabras, y sigue
   CC-D6; ante la duda se pregunta. Si ganó «Confirmar», cancelar lo dice con el número y no promete anular.
5. **Cambio o falla.** Atención manual sigue CC-D9 y otra versión, CC-D10. Si el formulario se dio de baja, pasó a «Sólo en la
   app» o dejó la conversación, o cambió el vínculo o el permiso, no se guarda y se dice. Una lectura incierta de un proveedor
   sigue las garantías existentes para efectos externos.
6. **Registro ordinario.** Un puerto neutral hacia Formularios: se extiende `IStructuredRecordSink` o se suma uno, pero
   Formularios arma la oferta de catálogos al confirmar, como en la carga desde la app; comprueba que la versión siga ofrecible
   para conversar, porque el sink de hoy acepta cualquier versión publicada y no mira `AppOnly` ni la baja; y devuelve el error
   con su pregunta e ítem. Numeración, archivos, auditoría, reglas, aprobación y acciones son los de siempre, sin simular una
   respuesta de Meta. El origen conversacional entra por `IStructuredRecordOriginSource`, y planilla, detalle y Excel muestran
   la misma respuesta.
7. **El turno.** Con una carga en curso, el turno ofrece un juego propio y chico (leer la carga con su formulario, proponer
   cambios, la intención de confirmar, cancelar u otro pedido, y derivar) en lugar del catálogo general, dentro del tope de 16
   definiciones. El formulario con sus valores entra en una lectura de 16 KiB; uno que no entra no se ofrece conversando. Los
   topes siguen CC-D7.
8. **Configurar y publicar.** Lo de CC-D1. La versión sella sus modos de canal, en lugar de sumar otro sí o no junto a
   `AppOnly`. Sólo conversación no crea un Flow y publica al instante, sin Meta; «Enviar formulario», las plantillas y las
   sugerencias que mandan un Flow no la ofrecen. Se inventarían los consumidores de `ChannelVersions` y todo lo que lee los
   perfiles del Flow: con «Sólo en la app», `ListVersionsAsync` dio 500 por eso. El editor nombra las preguntas que no se cargan
   conversando: con el formulario de WhatsApp marcado es un aviso y la conversación no se ofrece para esa versión; sin él, un
   problema que apaga «Publicar».

**Mapa de implementación.** Las rutas parten de `src/ArquitecturaBase.Application/` salvo que digan otra cosa; se confirman en
cada etapa leyendo sus `AGENTS.md`, sin acoplar los módulos opcionales entre sí:

- Formularios: `Modules/BusinessForms/Services/FormRecordAnswerPolicy.cs` (los modos del ADR 0037),
  `BusinessFormRecordRecorder.cs` (captura y recibo), `BusinessFormPublicationService.cs` y `FormPublicationAcceptanceService.cs`,
  `Channels/BusinessFormAssistantCapabilitySource.cs` y `BusinessFormDocumentAssistantCapabilitySource.cs`, y
  `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormOfferableVersionQuery.cs`.
- Puertos del núcleo: `Interfaces/Channels/IStructuredRecordSink.cs` e `IStructuredRecordOriginSource.cs`.
- WhatsApp: `Modules/WhatsApp/Services/WhatsAppFlowReplyService.cs` (la captura de hoy), `WhatsAppAssistantSupportService.cs`
  y la autoría (el resumen con «Cambiar algo»), `WhatsAppAssistantDispatchService.cs` y `WhatsAppAssistantCapabilityPolicy.cs`
  (el turno), y `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppAssistantReader.cs` (los
  toques).
- IA: `Modules/ArtificialIntelligence/Services/AiAssistantCapabilityCatalogPolicy.cs` (el tope de definiciones).
- Front, en `ArquitecturaBaseFront`: el editor de formularios, el diálogo de publicar, el chat del operador y sus contratos.

**Etapas y aceptación** (cada casilla con TDD donde hay lógica: test rojo, implementación, test verde; build y tests rápidos del
área, revisión del diff y resumen al cerrar). Cada etapa entra registrada y sin ofrecer (I4); E3 y E4 tocan archivos distintos y
pueden ir en paralelo después de E2. La correspondencia con los cortes de la propuesta está en el tablero CC7.

- [x] **E0 · Decidir y dibujar** (antes C0). Hecho el 2026-12-13: tableros CC1 a CC8, CC-D1 a CC-D10 y CC8-A, la enmienda del
  ADR 0034, el diseño del front y AB-338.
- [ ] **E1 · Validar por pregunta** (nueva). Las etapas 1 y 2 del ADR 0037 (un manejador por tipo y el validador con dos modos,
  con pregunta, ítem y código), la misma base de C1 (AB-152). La captura de hoy no cambia: pruebas de oro.
- [ ] **E2 · La carga en curso** (antes C2). La carga, su revisión, vencimiento, pausa, cancelación y propiedad, sin IA; el
  puerto hacia Formularios con la oferta, la vigencia y el origen; los archivos desde las copias del chat. Pruebas de
  validación, permisos, confirmar contra cancelar y cambiar, toques en orden, repetición y reinicio; integración con PostgreSQL
  con un solo registro y sus efectos, ninguno si se cancela, y la purga de los valores.
- [ ] **E3 · Configurar y publicar** (antes C1). Los modos sellados por versión, la compatibilidad y sus textos, publicar sin
  Meta, el inventario de `ChannelVersions` y de los perfiles del Flow, la migración, el editor y el diálogo del front con sus
  contratos. La casilla queda oculta hasta E6.
- [ ] **E4 · Conversar por texto** (antes C3). El juego de herramientas de la carga, faltantes, resumen y resumen largo,
  cambios, botones viejos, cancelar con palabras y en el mismo turno, otro formulario, atención manual y la vista del operador
  (CC8), y los topes. Pruebas de respuestas ambiguas, fallas del motor, modo manual y continuidad con el asistente, sin que la IA
  confirme por la persona.
- [ ] **E5 · Audio, fotos y documentos** (antes C4). Transcripción, emparejado de archivos con la carga, leer o sólo adjuntar,
  quitar y reemplazar, cupo y archivo ilegible. Pruebas de audio antes y después de una foto, varios mensajes, cancelar durante
  una lectura y una foto sin leer.
- [ ] **E6 · Calificar, probar y ofrecer** (antes C5). Casos reales y adversos de extracción, ambigüedad, errores, cancelación y
  cambio de intención; integración con Meta y proveedor simulados; después, el piloto con WhatsApp, IA y almacenamiento reales
  (texto, audio, foto, obligatorios, corrección, cancelación y confirmación única). Recién ahí se muestra la casilla. Al
  terminar, el cierre de siempre: build sin advertencias, unitarios y arquitectura enteros, integración afectada y escenas del
  front afectadas; evidencia local, calificación del modelo y piloto real por separado; las reglas a `features` y a las
  premisas, y el plan retirado según la guía.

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
