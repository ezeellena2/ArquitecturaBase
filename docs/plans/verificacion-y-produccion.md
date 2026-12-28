# Verificaciones y preparación de producción pendientes

Estado: **abierto**. Reconciliado el 2026-10-02 con el código, la documentación y las revisiones locales; lo del núcleo y lo
que quedó fuera de los arreglos de Formularios, otra vez el 2026-11-18. El 2026-11-26, al cerrar el proyecto sin los pasos a
mano, sumó lo que les quedaba a los planes retirados: ARCA real, las pruebas a mano de Formularios, del front y de IA.
El 2026-12-06, al retirar el plan de Soporte, sumó lo que le quedó sin ver en dev.
Conserva información pendiente de los planes retirados; no autoriza un despliegue ni nuevas
funciones. Las pruebas automáticas y capturas con datos simulados no cierran los recorridos
manuales con proveedores reales. La [procedencia](../history/README.md) permite consultar los originales.

## Verificación manual con la aplicación real

La [revisión funcional del 2026-10-01](../reviews/2026-10-01-revision-funcional.md) y su
[consolidado](../reviews/2026-10-01/resultados.json) acreditan recorridos con SPA/API reales
en HTTPS y PostgreSQL/Redis aislados: correo local, OIDC, perfil, usuarios, roles, permisos,
configuración y recuperación HTTP. P2/P3 se corrigieron con regresiones posteriores.
No fue una prueba de Google/SMTP/Meta externos ni del refactor de WhatsApp del día siguiente.
La [validación del 2026-10-02](../reviews/2026-10-02-separacion-acceso-whatsapp-validacion.md)
acredita el refactor con Meta simulado; no reemplaza la prueba con teléfono.

- [ ] Refactor acceso/atención del 2026-10-02: recepción con/sin cuenta sin efectos de identidad,
  respuesta manual, código en Manual y nueva invitación + WANT_TO_ENTER histórico → `/login` →
  código. Comprobar payload real de la plantilla y receipts con el titular del teléfono.
  Usar [la guía local](../guides/whatsapp-en-local.md#probar-acceso-y-atención-separados--2026-10-02).
  Los tests automáticos con Meta simulado no cierran esta prueba. Desde el 2026-12-26 va en AB-24, la única pasada con el
  celular, y suma desvincular el número desde Mi perfil, lo que quedaba de AB-23.

- [x] **Cerrada el 2026-12-26 (AB-23).** Los recorridos con proveedores externos: en las dos instalaciones de producción se
  usaron de verdad el ingreso con Google, el código por correo, el código por WhatsApp y vincular un número (registros de
  Azure de 29 días, leídos el 2026-12-25). La invitación por WhatsApp y desvincular el número siguen arriba, en AB-24.
- [x] **Cerrada el 2026-12-26 (AB-42).** El arranque real con una base nueva: el 2026-12-06 la segunda instalación de producción
  aplicó las 157 migraciones, corrió el seed y entró su administrador inicial. La base habitual no se tocó.
- [x] Completar en roles los caminos de salida con cambios (migas, menú, Atrás y recarga) y los escenarios
  responsive/teclado: en la prueba integral, con RO3-D, las migas, el menú lateral, Atrás, el teclado y 390/320 px el
  2026-11-19, y la recarga con el aviso del navegador el 2026-11-24.
  Alta/edición, Admin protegido, User inmutable, rol inexistente, rechazos de permisos y
  Cancelar/volver tienen evidencia con API real en la revisión del 2026-10-01.

- [x] **Cerrada el 2026-12-26 (AB-45): lo cubren las pruebas automáticas.** El nombre y el remitente de Apariencia salen en cada
  correo (`EmailDeliveryTests`); el «Aviso de vencimiento» de ARCA acepta de 1 a 365 días y no tiene lápiz para quien sólo mira
  (`ArcaSettingsPage.test.tsx`).

Si se inicia Aspire, terminar con `aspire stop`. No enviar mensajes de prueba a terceros sin
la autorización correspondiente al recorrido.

## Formularios: piloto de aprobación y PDF

- [x] Repetir con Meta la visita, aprobación por otra cuenta y PDF con foto: el 2026-10-18 se abrieron en el celular el PDF inglés con traducción completa y el PDF español al faltar una traducción usada; los avisos respetaron el mismo idioma y las acciones quedaron en Hecho.

El [recorrido real en español con foto](../features/formularios.md#piloto-de-aprobación-y-pdf--2026-10-17) quedó verificado el 2026-10-17 con Meta y Azure privado reales. El [piloto del 2026-10-18](../features/formularios.md#piloto-del-asistente-y-audios--2026-10-18) agrega la evidencia física en inglés y del respaldo al español del PDF y los avisos. Chrome conserva el alcance local de visor y descarga del [cierre](../features/formularios.md#cierre-local-de-la-etapa-5-y-del-review-de-la-etapa-4); Edge no se recorrió.

## Formularios: piloto del asistente y audios

El 2026-10-18 se republicó **Registrar visita**, versión 2, con `flow-static-7.3-r8`, «Cuándo lo ofrece el asistente» y foto obligatoria. Se usaron Aspire con túnel, Meta, OpenAI y Azure privado reales; el [resultado](../features/formularios.md#piloto-del-asistente-y-audios--2026-10-18) conserva versiones y límites.

- [x] Texto y audio: formulario prellenado confirmado por la persona, foto guardada, motivo visible y transcripción completa en español en el chat (`VISITA-000002/000003`).
- [x] Pedido sin formulario: aviso recibido y tema agrupado en Formularios que faltan, sin datos personales; sugerencia manual revisada y enviada por la persona (`VISITA-000004`).
- [x] Sugerencia tras confirmar una respuesta: el 2026-10-20 se confirmó `VISITA-000012` → `PRB1010-000002`, con «Preguntar siempre», revisión Manual y ambos datos mapeados conservados. Ver el [piloto total](#formularios-piloto-total-con-proveedores-reales--2026-10-20).
- [x] Cuenta en inglés y traducción completa: formulario, avisos y PDF con foto en inglés (`VISITA-000005`).
- [x] Respaldo de todo el recorrido al idioma original: la repetición física del 2026-10-20 cerró P24 con faltantes separados de aviso y PDF (`VISITA-000011/000012`), incluida la apertura y el formulario. Conserva como antecedente el fallo del 2026-10-18: con sólo el nombre inglés del PDF vacío, avisos y PDF salían en español, pero formulario y apertura seguían en inglés (`VISITA-000006`). Ver el [piloto de idioma original y traducción opcional](#formularios-idioma-original-y-traducción-opcional).

La [calificación OpenAI y su reevaluación de canales](../guides/configurar-ia.md#evidencia-para-habilitar-perfiles) son evidencia separada. No se corrigió código durante el piloto. Se restauraron el idioma español de la cuenta, el título inglés del PDF y el modo original Manual; Aspire y el túnel se apagaron con `aspire stop`.

## Formularios: idioma original y traducción opcional

La [revisión local del cierre](../reviews/2026-10-19-code-review-cierre-formularios.md) incorpora regresiones y un recorrido de navegador con proveedores controlados.
La verificación completa y los contratos HTTP exportados quedan registrados allí; este trabajo no acredita un piloto físico con Meta ni una nueva calificación LLM.

Piloto físico del 2026-10-20 con Meta y la misma cuenta configurada en inglés:

- [x] Original español solo, versión 3: apertura, formulario, avisos y PDF con foto en español (`VISITA-000007`).
- [x] Inglés completo, versión 4: apertura, formulario, avisos y PDF con foto en inglés (`VISITA-000010`).
- [x] P24 con versión 4 completa: faltó sólo el inglés del aviso de recepción, reglas r3 (`VISITA-000011`); después se restauraron los avisos, reglas r4, y faltó sólo el título inglés del PDF, diseño r5 (`VISITA-000012`). En ambos casos apertura, formulario, avisos y PDF con foto salieron enteros en español y se abrieron en el celular.
- [x] Sin inglés en texto/detalle del ítem «Seguimiento», catálogo r2: conservó «Seguimiento» / «Seguimiento de una visita»; formulario, avisos y PDF con foto mantuvieron el inglés (`VISITA-000013`, diseño PDF completo r6).

Registrar las versiones y resultados reales. Conservar las sesiones, bindings, perfiles, presentaciones y copias fijas anteriores; restaurar los idiomas y el modo de conversación utilizados para la prueba y terminar con `aspire stop`. No requiere repetir la calificación OpenAI.

## Formularios: piloto total con proveedores reales — 2026-10-20

Se usaron Aspire con túnel, Meta, OpenAI y Azure Blob privado reales, sobre backend `a7cea3f2` y front `44e464b`. El titular recorrió Chrome y el celular; la preparación y el contraste de estados se hicieron por la API autenticada porque falló el control del navegador. No se cambió código de producto ni se repitió la calificación de IA.

| Recorrido | Resultado comprobado |
| --- | --- |
| Configuración y publicación | Registrar visita v3, sólo español, con catálogo Manual, foto y documento PDF obligatorios; recepción con aviso y aprobación por rol, aprobación con PDF que incluye fotos y envío al autor. V4 agregó el inglés completo. |
| Texto en Asistente | `VISITA-000007`: lugar y tipo prellenados, foto y documento enviados, aviso «Recibimos…» recibido y motivo del envío visible. |
| Aprobación y PDF | Otra cuenta con permiso de decidir aprobó la visita; el titular recibió y abrió el PDF con la foto. `VISITA-000007` a `000013` quedaron aprobadas con las cuatro acciones en Hecho. |
| Planilla y D2 | Confirmados panel lateral, catálogo/documento, Fotos, PDF, motivo, momentos y actividad; ↑/↓, filtro Aprobada y Excel abierto con sólo las aprobadas. |
| Audio | `VISITA-000008`: transcripción visible en el chat, formulario prellenado confirmado con foto y documento; aprobación y PDF generados. |
| Formulario inexistente | Aviso recibido y pedido visible en Formularios que faltan; «Préstamo de herramientas» agrupó el nuevo pedido y pasó de 1 a 2. |
| Qué sugerir después | `VISITA-000012` → `PRB1010-000002`: revisión y envío de Bilingual form test v3, apertura y confirmación en el celular; «Central workshop» y «VISITA-000012» quedaron mapeados sin cambios y la cadena conserva ambas respuestas. Se probó «Preguntar siempre» en Manual. |
| Revisión Manual | `VISITA-000009`: sugerencia del asistente revisada por el operador con «Revisar y enviar»; abrió prellenada y se confirmó con foto y documento. |
| Idioma | Original solo, traducción completa, los dos faltantes P24 por separado y excepción individual del catálogo comprobados en el celular, como se detalla arriba. |

- [x] Error de apertura Manual sin prellenado corregido después del piloto, el 2026-10-20. Los dos envíos fallidos v3/es se conservaron como antecedente; la reproducción y el arreglo sobre la misma v5 están registrados abajo.

El primer intento de continuación apuntó al destino v2 anterior y fue rechazado como NotRepresentable antes de crear una salida. Se republicó el mismo contenido de Bilingual form test como v3 con `flow-static-7.3-r8`; el recorrido nuevo sí terminó en `PRB1010-000002`, sin modificar propuestas anteriores.

Cierre verificado: el contenido original de Registrar visita se restauró y publicó como v5 es/en; reglas originales en r4, diseño PDF original de dos preguntas en r7 y sugerencias vacías en r2. Bilingual form test conserva su contenido original, publicado como v3. Se restauraron las traducciones del catálogo nuevo y se lo desactivó (r3), conservando respuestas, archivos, versiones y copias PDF históricas. Cuenta de nuevo en español y chat en su modo original Manual. Se eliminó la sesión temporal de preparación y se ejecutó `aspire stop`: Api y front dejaron de escuchar; PostgreSQL persistente se conservó. Sin push.

### Corrección de apertura Manual — 2026-10-20

Se reprodujo en el Android del titular con Registrar visita v5/es, sólo lugar y foto: el envío Manual vacío fue aceptado por Meta pero falló al abrir; otro envío de esa misma publicación con el lugar prellenado abrió. El transporte mandaba el objeto vacío `prefill_FORM:{}`. Se agregó primero la regresión del despacho Manual y de una propuesta sin campos incluidos; después se omitieron los mapas sin valores, conservando los mapas parciales y poblados. El envío Manual nuevo de la misma v5 abrió vacío en Android, sin republicar ni cambiar JSON, hash, binding o codec. No se completaron ni enviaron respuestas durante esta comparación.

Se conservaron definición v5, cuenta en español y chat en Manual. La sesión temporal de preparación se eliminó y se terminó con `aspire stop`. Las capacidades, esquemas e instrucciones de IA no cambiaron; no se repitió su calificación.

Verificación final: regresiones del despacho en rojo antes del arreglo; 649 tests rápidos de WhatsApp y 6 del transporte en verde. `dotnet test` completo con PostgreSQL y Redis en Docker: 4.911 aprobados, sin omitidos. `dotnet build ArquitecturaBase.slnx`: cero advertencias y errores. Corrección en `4dc36cba`, en main y sin push.

## Formularios: menú y detalle completo

El [review 1–10](../reviews/2026-10-21-code-review-menu-y-detalle.md#cierre-local) quedó corregido y verificado localmente: Docker **5.389/5.389**, front **2.689/2.689**, visual **623/623**, builds limpios y recorrido es/en a 390/320. El piloto propio sigue pendiente; no se usó Meta durante el desarrollo. Las reglas y el alcance vigente se consolidan en [formularios](../features/formularios.md#gestión-de-formularios-y-detalle-completo--2026-10-21).

Los recorridos pendientes de MF1, D2/DC1, la cuenta que sólo decide y los contactos simultáneos se reúnen en el [piloto único posterior a E2](#formularios-piloto-único-con-meta-después-de-e2). La evidencia local anterior se conserva; no acredita esa comprobación física.

## Propuesta heredada por confirmar

Descartada el 2026-12-25 (AB-116): no se listan dispositivos ni se cierran sesiones de a una. Si alguien pierde el celular, un
administrador desactiva su cuenta, que revoca todas las sesiones, y al reactivarla la persona vuelve a entrar.

## Adopción visual y mensajes

- [x] **Cerrada el 2026-12-25 (AB-84).** [Unificación transversal de mensajes](../../../ArquitecturaBaseFront/docs/plans/2026-09-30-unificacion-mensajes.md):
  la recuperación de un resultado incierto en los flujos de código y de redirects se descartó, porque sólo pasa si se corta
  la conexión en ese momento, y la pantalla avisa y deja reintentar. El emisor en todos los consumidores, el límite de imports de
  Sonner, la espera de un 429 y la cancelación en el clasificador, el adaptador sin props y su montaje único ya están
  (2026-10-03); no se vuelven a abrir.
- [x] **Cerrada el 2026-12-26 (AB-85): no cambia la app.** Era pasar a la biblioteca y al lienzo general los tableros de pantallas
  ya programadas. Se quedan donde están, congelados en `docs/design` del front y en los lienzos de su
  [mapa](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md). Una pantalla nueva se sigue dibujando antes de
  programarse.
- [x] **Cerrada el 2026-12-26 (AB-36): no cambia la app.** «Ordenar por» se ve y se usa bien con las piezas de menú de antes. Si
  se toca esa lista, ahí mismo se pasa a `Picker` ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#ordenar-por-columnas--2026-11-22)).
- [x] **Cerrada el 2026-12-26 (AB-86): no cambia la app.** Eran los dibujos en celular y de estados de pantallas ya programadas.
  Cómo se ven hoy lo guardan las capturas de sus escenas.
- [x] **Cerrada el 2026-12-26 (AB-87): a la vista no cambia nada.** Con el dedo, los íconos de una fila responden en todo el alto
  de la fila, con 44 de ancho en las puntas, y la flecha de volver, en 44 × 44
  ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#responsive-y-accesibilidad-mínimos)). Los demás botones
  compactos, de 30 y 26 px, quedan como están: superan los 24 × 24 que pide WCAG 2.2 AA. No se hizo una auditoría completa de
  accesibilidad.
- [x] **Cerrada el 2026-12-25 (AB-110).** En el alta, los roles empiezan vacíos y la invitación, sin marcar; la verificación de los
  medios y el formato visible del número ya se muestran. Selección masiva, marca y pantallas nuevas requieren su propio contrato
  y elección.

### Pruebas a mano del front: el criterio

El 2026-12-26 se cerraron las ocho: cada una se comparó con las pruebas y las escenas que corren en cada subida. Donde ninguna
prueba llega, está dicho.

- [x] **Las acciones de un encabezado** (AB-76, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#íconos-y-acciones)): «Desconectar» dentro de «Acciones de la
  conexión», en rojo y con confirmación, y el foco que vuelve al ⋮ (`ArcaSettingsPage.test.tsx`).
- [x] **Diálogos con la lista de chequeo** (AB-77, [regla](../../../ArquitecturaBaseFront/docs/design/dialogos-con-la-lista-de-chequeo.md#cómo-quedó-2026-11-11)):
  los cuatro, en los dos idiomas y a 390 y 320 px (`ResponseExportDialog.test.tsx`, `FormDeactivationDialog.test.tsx`,
  `FormDeletionDialog.test.tsx`, `formLanguages.spec.ts` y `formLifecycle.spec.ts`). Sin prueba queda a dónde vuelve el foco al
  cerrar «Exportar».
- [x] **El motivo de lo apagado** (AB-78, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#el-motivo-de-lo-apagado--2026-11-09)): el toque en la casilla y en la (i), y el
  teclado (`disabledReasons.spec.ts`), y lo que lee un lector de pantalla (`DisabledReason.test.tsx`). Nadie lo escuchó con el
  Narrador.
- [x] **Un dato por columna** (AB-79, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#un-dato-por-columna--2026-11-09)): el catálogo, la planilla, Usuarios, Datos de las
  personas y Descartados (`CatalogItemsTable.test.tsx`, `FormResponsesPage.rows.test.tsx`, `ResponseValue.test.tsx`,
  `UsersPage.test.tsx`, `PersonDataPage.test.tsx` y `MissingFormsPage.test.tsx`).
- [x] **Una sola pieza para elegir** (AB-80, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#elegir-de-una-lista)): a pantalla completa, con la tilde de la elegida y
  «Listo (2)» (`pickers.spec.ts`, `Picker.test.tsx` y `EntryCatalogField.test.tsx`), con un celular simulado.
- [x] **Información del negocio** (AB-81, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#información-del-negocio)): «del día siguiente», los días que se pisan y el ancho a
  390 y 320 px (`BusinessInformationPage.test.tsx` y `business-information.spec.ts`).
- [x] **La falta de permiso** (AB-82, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#la-falta-de-permiso--2026-11-24)): la pantalla a 1440, 390 y 320 px y la dirección
  escrita a mano, que no cambia (`forbidden.spec.ts` y `ProtectedRoute.test.tsx`).
- [x] **Tarjetas del chat** (AB-83, [regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#tarjetas-con-datos-del-chat-y-datos-de-etiqueta-y-valor--2026-11-25)):
  las dos propuestas, el pie «Primeras 3 de N filas» y «Enviar un formulario» (`FormsProposalCard.test.tsx`,
  `assistantSpreadsheets.spec.ts` y `WhatsAppForms.test.tsx`). Las fuentes al pie se sacaron el 2026-12-17 (`f7c80313`).

## Despliegue y operación

- [x] Primer despliegue real (2026-11-26): el push del backend publicó Azure dev con `deploy.yml` (corrida 45922520503);
  `/health` sano, el issuer público y el ingreso con Google como administrador ([Azure dev](../deploy/azure-dev.md#comprobaciones-todavía-externas)).
- [x] El disparador del front (2026-11-26): variable `DEV_DEPLOY_ENABLED` y secret `BACKEND_WORKFLOW_TOKEN`, un PAT que
  vence el 2027-11-26 ([etapa 5](../deploy/azure-dev.md#etapa-5-permitir-que-un-push-del-front-solicite-la-publicación)).
- [x] **Cerrada el 2026-12-26 (AB-20).** WhatsApp en Azure dev: ese ambiente está apagado desde el 2026-12-20. En producción los
  mensajes reales llegan: la primera instalación procesó 294 avisos del webhook en 29 días.
- [x] **Cerrada el 2026-12-26 (AB-12).** La [lista antes del primer despliegue](../guides/despliegue.md#lista-antes-del-primer-despliegue):
  las dos instalaciones de producción están publicadas, con su cupo de correo, su alerta de 5xx y su presupuesto, y ahí ya
  pasaron el código por correo, la renovación de la sesión y los reinicios. El destino de OpenTelemetry es opcional y no se
  hace. La copia de los PFX fuera de Azure pasa a la restauración, [abajo](#inteligencia-artificial) (AB-14).
- [x] **Cerrada el 2026-12-26 (AB-13).** WhatsApp en producción: la primera instalación tiene su número con PIN, sus plantillas de
  acceso, su webhook con HTTPS y su aplicación de Meta, con un token sin vencimiento; el costo se ve en Consumo. Un número
  reciclado llega con otro BSUID: entra como contacto nuevo y no traslada la cuenta. El control extra de cambio de identidad
  se descartó por improbable.
- [x] **Descartada el 2026-12-25 (AB-146).** Los datos de ejemplo de dev y de la base local quedan como están: ningún cliente los ve
  y sirven para las pruebas a mano. La regla de no nombrar rubros sigue para los repos.

## Núcleo: lo que quedó fuera de los arreglos del 2026-11-14

Las 31 tareas de los arreglos del núcleo están programadas (15 y 16/11). Esto quedó
afuera por decisión del usuario del 2026-11-14 y sigue anotado, con su evidencia, en la
[revisión del núcleo](../reviews/2026-11-14-arquitectura-nucleo.md). Contrastado con el código el 2026-11-18.

- [x] **Cerrada el 2026-12-26 (AB-46): hoy no puede pasar.** La lease de la limpieza de archivos (N28) hace falta recién con dos
  réplicas, y cada instalación corre con una. Queda
  [abajo](#inteligencia-artificial), entre lo previo a dos réplicas. El borrado con el ETag del listado ya está (9be27c20).
- [x] **Descartada el 2026-12-26 (AB-47).** Lo que se nota sólo con cientos de miles de cuentas o de archivos (N28, N29, N30, N32 y
  N34). Lo que pesaba antes de eso ya se hizo: la cola de correo sin esperas bloqueantes (fab6f27aa) y las consultas de
  usuarios y roles (589ee738a).
- [x] **Cerrada el 2026-12-26 (AB-43).** Las pruebas reales del núcleo: los chequeos de Container Apps, `ForwardedHeaders`,
  `Caching:KeyPrefix` y la consola JSON se ven andando en las instalaciones. La carga con un millón de cuentas se descartó:
  ninguna empresa está cerca de ese tamaño. Restaurar la base y el contenedor juntos (N15) sigue abajo, en IA.
- [x] **Observaciones menores (AB-48, 2026-12-24).** O1 está hecha: los 429 de negocio mandan `Retry-After`. El titular
  descartó O2, O5, O7, O10 y lo que quedaba de O8: son coincidencias entre versiones o al confirmar, limpieza interna y
  comentarios.
- [ ] **El segundo despliegue del enlace de ingreso retirado (AB-27, que desde el 2026-12-28 reúne AB-49).** `DetachLoginLinks`
  es el primero de dos: el código y la entidad salieron, y la tabla `LoginLinks` quedó porque la versión anterior todavía la leía
  y la vaciaba. `DetachLoginLinks` está en las instalaciones de clientes desde el 2026-12-25, así que ya se puede borrar, en la
  misma migración que lo de las [carpetas](#formularios-lo-que-quedó-fuera-de-los-arreglos-del-2026-11-14) y escrita a mano, porque
  EF ya no la conoce. El lock por cuenta (`LockAccountAsync`, `login-link:`) se queda con el mismo texto, porque el texto es el
  lock ([backend](../architecture/backend.md#locks)).

## Formularios: lo que quedó fuera de los arreglos del 2026-11-14

Las 41 tareas de los arreglos de Formularios se programaron el 15 y el 16/11, y la marca de F2, el 17/11. La corrida completa
del cierre dio verde el 17/11 sobre `02c60e91` (11.656/11.656; el detalle está en `4b3a292b`). La
[revisión de Formularios](../reviews/2026-11-14-arquitectura-formularios.md) dice qué commit arregló cada hallazgo y qué se hizo
distinto de lo previsto. Esto quedó afuera. Contrastado con el código el 2026-11-18.

- [x] **B2, para el núcleo (AB-10, 2026-12-12).** `PermissionReader` excluye las cuentas borradas e inactivas en la
  misma consulta de permisos. `PermissionServiceTests` comprueba que los permisos dejan de ser efectivos después de
  borrar o desactivar una cuenta desde la API.
- [ ] **Menores de la segunda revisión adversarial (2026-11-16), sin decisión nueva:**
  - B1, el toque viejo: `NoLongerIssuable` le contesta a cualquier botón viejo de una respuesta anulada sin `DecisionTapId`,
    también a una ya emitida y revertida, con un texto un poco inexacto (`FormIssueConfirmationService.cs:45-48`).
  - F22: el canal de WhatsApp compara códigos `Forms.*` literales, y cualquier otro `Forbidden` dice «tu cuenta no puede
    armar» (`WhatsAppAssistantAuthoringPolicy.cs:49-50`). Los módulos se cruzan por puertos neutrales: falta un motivo
    neutral en el puerto.
- [x] **Menores que decidía el usuario, aceptados el 2026-12-25 (AB-28 y AB-67):** 2b-1, 2b-2, 2b-5 y la convivencia de
  `NotApplicable`; F2 (la auto-consulta), 2b-3, 2c-6, el PDF sin zona y F6-4. Los motivos están en la
  [regla](../features/formularios.md#casos-aceptados-2026-12-25).
- [ ] **De los planes retirados el 2026-11-26, sin decisión nueva:**
  - El retiro de Flows al pasar a la app: ninguna prueba cruza `AppOnly` con `IFormUnusedVersionReader`
    (`FormRetirementSourceIntegrationTests` publica sólo por el canal). Se cierra con una de integración que publique por
    WhatsApp, pase a la app y vea la versión de WhatsApp entre las no usadas (`ListUnusedAsync`).
- [ ] **El segundo despliegue de las carpetas como menús (CM1 a CM6, AB-27).** `FoldersAsMenus` es el primero de dos: deja
  `MenuPlacement` y `CK_FormFolders_MenuPlacement` para la versión anterior, con el default `None`, y `AddFormIcons` deja
  `MenuIcon` ([regla](../features/formularios.md#carpetas--cp1-a-a-cp5-a-2026-11-09), «Dos despliegues»). El segundo va en otra
  migración y otro despliegue, sólo cuando `AddFormIcons` ya esté desplegada en todos los ambientes; en las instalaciones de
  clientes lo está desde el 2026-12-25. Esa migración:
  - repite los pasos 1 a 4 de `FoldersAsMenus` para lo que haya escrito la versión anterior: pasa lo del tercer nivel o más
    abajo a su antecesora del segundo, con la clave del sistema que le falte, y borra esas carpetas;
  - completa `Icon` de los menús con el dibujo que haya escrito la versión anterior, con la lista de `AddFormIcons`, sólo donde
    `Icon` sea nulo;
  - borra `MenuIcon`, sin leerla más: sale del modelo con su `HasMaxLength`;
  - borra a mano, en esa misma migración, `CK_FormFolders_MenuPlacement` y la columna `MenuPlacement`. Es lo que EF había
    generado y se sacó de `FoldersAsMenus`: en Up, `DropCheckConstraint("CK_FormFolders_MenuPlacement")` y
    `DropColumn("MenuPlacement")`; en Down, `AddColumn<string>` (`character varying(16)`, no nula, default `None`) y
    `AddCheckConstraint` con `"MenuPlacement" IN ('None', 'Own', 'Forms', 'Administration')`.

  Después se saca del código la tolerancia: `BusinessFormFolder.TwoLevels`, con el que `FormFolderReader` y
  `FormFolderService` leen y escriben como dos niveles lo que guardó la versión anterior por debajo del segundo.
- **Aceptado por diseño:** 2c-5 (F11). El tope de dos exportaciones o importaciones a la vez por copia lo pueden ocupar dos
  pedidos lentos de una persona (`BusinessFormsApiRegistration.cs:20-23`). Ese `GlobalLimiter` es el único de la app: si otro
  módulo asignara uno, lo reemplazaría.
- [x] **Cerrada el 2026-12-26 (AB-70): hoy no puede pasar.** Renovar la reserva de una acción que tarda (F32) hace falta recién con
  dos réplicas: con una sola, nadie más la toma mientras se hace. Queda [abajo](#inteligencia-artificial), entre lo previo a eso.
- [x] **Descartada el 2026-12-26 (AB-103).** Lo que pide volumen real y sus pruebas con millones de filas. Lo que pesaba antes de eso
  se hizo en diciembre ([EC-3 a EC-10](2026-12-08-escalabilidad-consultas-y-carga.md) y AB-327): el XLSX por partes, el tablero
  y la búsqueda, el borrado de opciones, las opciones por página y la carga de archivos sin pasarlos enteros por la memoria.
  Los escenarios que quedan siguen en la
  [revisión](../reviews/2026-11-14-arquitectura-formularios.md#controles-y-pruebas-que-conviene-sumar). F46 se descartó el mismo
  día con lo de [ARCA](#arca-lo-que-quedó-fuera-de-los-arreglos-del-2026-11-14) (AB-105).

### Pruebas a mano de Formularios: el criterio

Van en la prueba integral; lo que quede abierto después se anota acá. Lo que pide un celular real va en una sola pasada, AB-24,
que desde el 2026-12-26 reúne AB-25, AB-26, AB-30, AB-51, AB-56, AB-63 y AB-64, y desde el 2026-12-28, AB-438: la carga
conversando, con sus [siete comprobaciones](formularios/README.md#otros-pendientes).

- [ ] **Carga desde la app en un celular real** ([regla](../features/formularios.md#carga-desde-la-app--etapa-1-2026-10-30)): por
  USB con [probar en el celular](../guides/probar-en-el-celular.md#abrir-la-app-en-el-celular) (Android; el túnel no publica
  la app). «Cargar» abre a pantalla completa; «Tomar foto» abre la cámara trasera (2 o 3 fotos) y una foto «solo cámara» no
  ofrece la galería; en «3G», «Enviando… NN %»; sin conexión mientras envía, «No se pudo enviar», y al reenviar no se
  duplica el número; el teclado no tapa «Enviar». Con quien sólo carga, el detalle de una respuesta suya rechazada (el
  motivo) y de una con PDF. Anotá el modelo.
- [ ] **Elegir primero por un campo** ([regla](../features/formularios.md#elegir-primero-por-un-campo--ld1-a-2026-11-07)): en
  el celular, con un formulario de WhatsApp que lo tenga en el bloque (como «Pedido por WhatsApp»), cambiar el valor limpia
  la opción elegida, también en un ítem (en WhatsApp Web ya filtró, el 21/11). En la app, un campo con un solo valor viene
  elegido y una lista dependiente dentro del bloque usa la respuesta de su mismo ítem (LD3-A).
- [x] **Sólo en la app** (AB-57, cerrada el 2026-12-26, [regla](../features/formularios.md#formularios-sólo-en-la-app--sa1-a-a-sa5-2026-11-09)):
  responder un envío abierto después de pasarlo a la app (`WhatsAppFlowDeprecationIntegrationTests`), que el asistente no lo
  ofrezca (`FormAppOnlyPublicationTests`) y el enlace a su carga cuando alguien lo pide por WhatsApp
  (`FormMissingRequestServiceTests` y `WhatsAppAssistantTerminalPolicyTests`, O55). La copia sin el módulo de WhatsApp (SA5) no se
  prueba: nadie la usa así.
- [ ] **El Excel en una hoja** (AB-58, [regla](../features/formularios.md#el-bloque-de-renglones-en-la-lectura--rg4-a-2026-11-07)):
  el 2026-12-26 se abrió con Excel, en español y en inglés, y el filtro por una pregunta del ítem y la tabla dinámica andan bien.
  Falta un arreglo: un número entero de una respuesta sale con el separador colgado («100,»), porque las respuestas se escriben
  con el formato `0.####` (`StreamingOpenXmlWorkbookWriter` y `ClosedXmlWorkbookWriter`). La exportación de catálogos ya lo evita
  (`FormCatalogExportPolicy.Typed`).
- [x] **La respuesta como el formulario** (AB-59, cerrada el 2026-12-26, [regla](../features/formularios.md#la-respuesta-como-el-formulario--vf1-a-y-vf2-a-2026-11-22)):
  a 390 px con la actividad y un recuadro por ítem (`formResponseFull.spec.ts`, `formEntries.spec.ts` y `responsesRows.spec.ts`),
  cada dato de catálogo en su renglón del PDF (`FormCatalogFieldsPdfTests`) y la respuesta ajena sin «Corregir» ni «Anular»
  (`FormEntryCorrection.test.tsx`).
- [ ] **Documentos por WhatsApp** ([regla](../features/formularios.md#la-bandeja-documentos-recibidos--doc5-a-2026-11-12)): lo
  que no recorrió la prueba integral. Con Meta: comprobantes reales de varios bancos y billeteras (seguro, con duda y sin
  reconocer), la vista oficial del Flow r14 y el pie «{formulario} · prellenado» de una carga por fila; calibrar los cupos
  de lectura (10 por persona y 50 por instalación) y el tope de 50 filas, después de revisar la retención del proveedor
  (abajo, en IA). En la app: el tablero de un formulario (períodos, reparto por banco, «Ver como tabla», quien sólo carga,
  celular), DOC6 con tres sin clasificar parecidos, «Cómo viene leyendo» con sus ejemplos, y en Inicio una foto, un PDF y un
  Word con el clip.
- [x] **Acciones por resolver, F2** (AB-60, cerrada el 2026-12-26, [regla](../features/formularios.md#motor-de-acciones-y-aprobación--etapa-4-g5-y-g3g4)):
  el rol sin miembros (`FormActionDispatchServiceTests`), la marca, la pestaña y el conteo, que baja al anular o corregir
  (`FormResponseUnresolvedActionsHttpTests` y `FormResponsesPage.unresolved.test.tsx`), y un solo aviso a quien cargó
  (`FormActionStallNoticeIntegrationTests`).
- [x] **Revisar un tema de «Formularios que faltan», F7** (AB-61, cerrada el 2026-12-26, [regla](../features/formularios.md#formularios-que-faltan--etapa-5)):
  nace sin revisar (`BusinessFormMissingTopicTests` y `MissingFormsPage.test.tsx`), el asistente lo recibe recién revisado y uno
  reabierto vuelve a quedar sin revisar (`FormMissingRequestHttpTests`), y viaja sólo el nombre
  (`FormMissingRequestCapabilityTests`).
- [x] **Confirmar un documento repetido, F13** (AB-62, cerrada el 2026-12-26, [regla](../features/formularios.md#la-bandeja-documentos-recibidos--doc5-a-2026-11-12)):
  el aviso con el número de la respuesta guardada y el pase al confirmar (`FormReceivedDocumentHttpTests` y
  `ReceivedDocumentsPage.test.tsx`), y el rechazo sin confirmar (`BusinessFormDocumentCaptureTests`).
- [ ] **El teléfono, heredado de la Etapa 2 de catálogos** ([verificación de cierre](../features/formularios.md#verificación-de-cierre--2026-10-11)):
  los máximos de texto, una pregunta opcional sin responder frente a false y una sesión abierta de una versión anterior. Los
  decimales (12,50 y 12.50): hasta r15 WhatsApp rechazaba la coma (O29); con r16 pasa en WhatsApp Web y falta el celular
  ([WhatsApp](../features/whatsapp.md#piloto-de-formularios)).

## ARCA: homologación y cuentas reales

Lo programado de las seis etapas de ARCA está en [ARCA](../features/arca.md); estas comprobaciones necesitan ARCA real
(homologación con una CUIT del usuario, la clave fiscal de la plataforma o la imagen publicada). Las familias que siguen
están, en su orden, en la [hoja de ruta](2026-10-31-arca-formularios-estandar.md#lo-que-sigue); las de un sector, con el
[ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md).
Desde el 2026-12-26 es una sola prueba, AB-33, que reúne AB-34, AB-35, AB-72 y AB-74. El robot va aparte:
desde el 2026-12-28 su corrida real es una condición para prenderlo, no una tarea (AB-73).

- [ ] **Conexión en homologación** ([regla](../features/arca.md#la-prueba)): con un certificado de WSASS para una CUIT del
  usuario y `wsfe` y la constancia autorizados, «Probar» responde, la empresa trae su condición frente al IVA real,
  aparecen los puntos de venta y «Activar la conexión» la deja activa. Mirar el CN del emisor de cada ambiente
  (`IssuerCommonName`), los controles apagados («Primero probá la conexión.», «Elegí el punto de venta.»), ingresos brutos e
  inicio de actividades con el 409 en dos pestañas y «Desconectar» en el ⋮ con su log. Si homologación no devuelve puntos
  de venta, anotarlo.
- [ ] **Factura C** ([regla](../features/arca.md#emisión-de-comprobantes-etapas-3-y-4)): agregar «Factura» de la biblioteca
  (las cinco tablas en Catálogos › «ARCA»; los candados, la subcarpeta y las preguntas atadas de BI1-A), completar
  «Clientes» con «Completar con ARCA» (una CUIT mal, una razón social larga y siete CUIT en un minuto, para ver el cupo) y
  emitir desde la app y por WhatsApp. Probar «¿La emito?», «No emitir», un cliente escrito por su CUIT, «ARCA no responde»,
  la copia por correo y anular con la nota de crédito. Mirar la zona «Comprobante», el número en la planilla y el Excel, el
  PDF fiscal con su QR, las fallas («Todavía no puedo emitirla», un rechazo 10015 con «Volver a probar» y «No emitir») y que
  un botón viejo de WhatsApp no decida nada.
- [ ] **Factura A y B** ([regla](../features/arca.md#emisión-de-comprobantes-etapas-3-y-4)): en homologación, con la CUIT
  responsable inscripta del usuario y sin piloto en producción, emitir cuatro facturas y anular cada una con su nota de
  crédito: una A a un responsable inscripto con ítems al 21 %, al 10,5 % y exento, con los precios sin IVA (el total de la
  factura supera al del formulario, B1); una A a un monotributista, con la leyenda de la RG 5003; una B a consumidor final
  con «El precio incluye IVA» y el recuadro de la RG 5614, y una B por WhatsApp, con el IVA entre paréntesis. Mirar
  «Factura A» o «B» y lo que discrimina «¿La emito?», y los importes con la región del idioma («$ 1.210», «IVA 10,5%»). En la
  primera factura real, mirar lo que homologación no muestra: si ARCA autoriza al emisor a la A o le pide la A con leyenda,
  y si cruza la condición informada con la del padrón.
- [ ] **Delegación guiada** ([regla](../features/arca.md#delegación-guiada-etapa-5)): en homologación, con una autorización de
  WSASS con «CUIT representado»; en producción, con la clave fiscal de la plataforma y la de una empresa real, siguiendo
  [configurar ARCA](../guides/configurar-arca.md#conectar-por-delegación). Mirar las dos listas de la guía, «Verificar la
  delegación» en verde y el punto de venta. Confirmar el formato de `relations` del token, que un ticket nuevo traiga a la
  empresa después de aceptar y qué pasa con el ticket vigente al revocar.
- **Antes de prender el robot de delegación** ([regla](../features/arca.md#delegación-con-robot-modo-3)). Es una condición, no una
  tarea: viene apagado y, con pocas empresas, la delegación se hace a mano. Quien lo prenda en una instalación hace antes la
  [corrida real](../guides/robot-arca.md#la-corrida-real) con las cuentas del usuario, sobre la imagen con Chromium
  publicada por primera vez ([receta](../guides/robot-arca.md#despliegue)). Mirar las tres opciones del modo a 390 px,
  «Volver a probar la clave de la plataforma» (H5), ARCA lenta frente a pantalla cambiada (H18), el correo cuando la
  plataforma se rinde (H19), el punto de venta propio sin repetirlo (O10), los menores de O9 y, desde el 2026-12-26, el
  consentimiento, que queda guardado sólo en la última corrida (O11). Medir memoria y CPU de una pasada de cada lado y de las dos
  juntas (H22) y anotarlo en [la guía](../guides/robot-arca.md#memoria-y-cpu-de-una-pasada); si no entran en el despliegue, correr
  un lado por vez por host.
- [ ] **Arreglos de la revisión de ARCA** ([regla](../features/arca.md#emisión-de-comprobantes-etapas-3-y-4)): una venta con
  fecha anterior a la del último comprobante (el aviso en «¿La emito?» y la revisión con «Emitir con la fecha de hoy», H1 y
  B2), la «Factura» v2 que elige el cliente por inicial en WhatsApp (B5), «Factura C» en español con la cuenta en inglés
  (H28), el total con dos decimales (H29) y la métrica `ArquitecturaBase.Arca.Invoicing` (H26). Con la homologación,
  confirmar lo que hoy sale del manual: el 10016 por fecha, los errores de la constancia y la ventana del WSAA
  ([revisión](../reviews/2026-11-14-arquitectura-arca.md#cómo-seguir)).

## ARCA: lo que quedó fuera de los arreglos del 2026-11-14

- [x] **Descartada el 2026-12-26 (AB-105): pide un volumen que nadie tiene.** Más puntos de venta o lotes en la cola (lo que queda
  de H33), leer sin lock el ticket vigente (H36), sumar un cliente nuevo sin cargar todo «Clientes» bajo su lock (H37) y el 409 a
  quien edita «Clientes» justo cuando una factura agrega uno (F46 de
  [Formularios](../reviews/2026-11-14-arquitectura-formularios.md)). Los escenarios siguen en la
  [revisión](../reviews/2026-11-14-arquitectura-arca.md#a-gran-escala). La limpieza que lista todo el almacén en cada copia (H35)
  está abajo, entre lo previo a dos réplicas.
- [x] **Descartada el 2026-12-26 (AB-75).** Las [observaciones menores](../reviews/2026-11-14-arquitectura-arca.md#observaciones-menores)
  se leyeron una por una contra el código: O1 a O3, O5 a O8 y O13 son muy poco probables o no se notan, y los once ceros de O5 los
  rechaza el servidor. O9 y O11 van con la corrida real del robot, arriba (AB-73), y O12 es parte de la confirmación atada a lo
  mostrado ([V3](2026-12-18-arca-entregas.md#arreglos-de-la-verificación-del-2012), AB-425).

## Inteligencia artificial

La [calificación OpenAI](../guides/configurar-ia.md#evidencia-para-habilitar-perfiles) registra el modelo de texto y STT exactos, sus perfiles/instrucciones y los 48 casos ficticios; no acredita otra cuenta, proveedor ni datos reales.

- **Antes de que una empresa use otro proveedor de IA.** Es una condición, no una tarea: las instalaciones van con OpenAI y AB-54 se
  cerró el 2026-12-28. Con la clave de esa empresa se hace la prueba real de Anthropic, Gemini, DeepSeek, Model Studio o el servicio
  compatible que elija, y se registran proveedor, modelo exacto, resultado, uso y límites, sin secretos. Las pruebas de OpenAI no la
  sustituyen.
- **La próxima vez que se toque la configuración de una instalación,** sacar las variables
  `ArtificialIntelligence__Assistant__ModelProfiles__*` ([perfiles listados de antes](../guides/configurar-ia.md)), también de los
  user-secrets de donde las toma el provisionador. Mientras tanto no molestan. Las de audio y documentos se quedan.
- [x] **Cerrada el 2026-12-26 (AB-15).** Qué hace OpenAI con los datos, según su
  [documentación](https://developers.openai.com/api/docs/guides/your-data), leída el 2026-12-25: no entrena con lo que llega
  por la API salvo permiso expreso, guarda registros para controlar abusos hasta 30 días, que pueden incluir el contenido, y
  la retención cero necesita su aprobación. La app manda `store:false`, que no es retención cero. Lo de otro
  proveedor se mira antes de usarlo, arriba.
- [ ] Restaurar en un ambiente aislado la base, el anillo de claves y el `InstallationId`, y comprobar que se
  descifran la credencial, los comprobantes y el contenido del asistente antes de habilitar tráfico. El contenedor de
  archivos privados se restaura a la misma hora que la base ([Azure](../deploy/azure-setup.md#restaurar-a-un-momento-dado)),
  y se comprueba que abren una foto de una respuesta, un PDF de ARCA y un archivo del asistente, y que un archivo borrado
  por la limpieza se recupera del borrado temporal (N15). Es AB-14, que desde el 2026-12-26 suma lo que quedaba de AB-12:
  guardar fuera de Azure una copia de los PFX de cada instalación, que hoy viven sólo como secretos de su Container App.
- [x] **Cerrada el 2026-12-26 (AB-21).** Dos instalaciones independientes: se compararon en Azure las dos de producción, sin leer los
  secretos. Cada una tiene su base, su Redis con su prefijo, sus archivos, su origen, su remitente y sus secretos, y el
  script frena uno que ya esté cargado en otra (AB-370). Comparten a propósito el cliente de Google para ingresar, la clave
  de Google Places, el proyecto de Jira de Soporte y el servicio que lee el gasto de IA. La casilla de correo de la segunda
  sigue en AB-273.
- **Antes de pasar a dos réplicas.** Es una condición, no una tarea: hoy cada instalación corre con una, y AB-22 se cerró el
  2026-12-26. Quien lo proponga hace antes la lease de la limpieza de archivos (N28 y H35), renovar la reserva de una acción que
  tarda (F32) y la de la secuencia de ARCA ([V6](2026-12-18-arca-entregas.md#arreglos-de-la-verificación-del-2012)), cada una con
  su test de dos hosts. El apagado con turnos en curso, que pasa en cada publicación, ya está probado
  (`AiAssistantCoordinatorShutdownTests` y `AiAssistantShutdownTests`), el anillo de IA va en los secretos de la Container App y
  la alerta de 5xx la crea el script.

- [ ] **Dictados del arnés sin rubro** (AB-145): los dictados «Parte de lluvias» de `home-authoring` y
  `channel-authoring` (casos y seis audios) se graban de nuevo como «Lectura de medidores», con la receta del
  [arnés](../../harnesses/assistant-qualification/README.md#audios-y-dictados), y se califican con una corrida real
  que apruebe el titular, porque se paga por uso. Los chequeos offline ya usan la lectura.
- [ ] **Casos del asistente** ([regla](../features/whatsapp.md#casos-del-asistente--2026-11-11)): por WhatsApp, «Hola, ¿a qué
  hora abren?» tiene que salir en dos acciones en orden («1 de 2» y «2 de 2»); en la prueba integral salió sólo el horario.
  Si el usuario pide la mezcla, también un formulario con un texto en la misma respuesta.
- [ ] **Planillas desde el celular** ([regla](../features/whatsapp.md#planilla-recibida--ia-etapa-2-2026-11-10)): mandar un
  .xlsx y un .csv desde un celular y no desde WhatsApp Web, y ver que se bajan y proponen (que el tipo y el SHA-256 de Meta
  coincidan con los del webhook).

## Privacidad de la instalación de prueba

El plan de WhatsApp registró una política publicada en el repo `ezeellena2/privacidad`, para
«Servicios Ya», con Ezequiel Ellena (Rosario, Santa Fe) como responsable y edad mínima de 18 años.
Es información de aquella instalación, no una premisa de cada proyecto derivado. El contenido
externo y la vigencia jurídica no se verificaron en esta auditoría.

Se conservan estos pendientes del registro original para revisar antes de incorporar personas reales:

- [x] **Cerrada el 2026-12-26 (AB-17): nadie lo pidió.** No hay un paso para borrar o anonimizar a una persona entera. Qué queda de
  ella, dónde y hasta cuándo está en
  [administración](../features/administracion.md#qué-queda-de-una-persona-y-dónde-2026-12-26). Si alguien lo pide, se decide con ese
  caso y con un respaldo antes. Las copias en Enviados de la casilla se borran a mano, y ese pedido no alcanza a los comprobantes
  de ARCA dentro del plazo fiscal que fija el negocio con su contador (H25).
- [x] **Cerrada el 2026-12-25 (AB-37): el titular deja la política publicada como está.** Plazos y retención de los contactos y de las cuentas borradas; reflejar en la política y el procedimiento los que
  ya rigen. Los de `LoginCodes`, `LoginAudits` (IP, navegador y lo escrito en un fallido), `UserInvitations` y los tokens de
  OpenIddict los aplica la retención de N16 con los plazos que elige el administrador en Configuración general ›
  «Privacidad y retención» ([administración](../features/administracion.md#privacidad-y-retención-rc1-a-2026-11-22)). El
  contenido de los mensajes y del asistente se limpia a los días de Configuración › WhatsApp (90 por defecto), las
  conversaciones de Inicio a los de Configuración › IA (30) y los documentos recibidos a los de Configuración › Formularios
  (90), mientras la Api corre; ninguna limpia con la Api apagada. La política publicada tiene que prometer los valores
  configurados (P1-A).
- [x] **Cerrada el 2026-12-26 (AB-38): sale del tablero.** La revisión profesional de transferencias internacionales, registro de la
  base, domicilio del responsable y plazos es una consulta a un abogado, no una tarea de la app. Esto no dice que no haga
  falta: queda a criterio del titular.
- [x] **Cerrada el 2026-12-26 (AB-39).** El nombre del negocio ya sale de Configuración › Apariencia, en la web y en los correos. El
  enlace a la política en la pantalla de ingreso no se hace; si más adelante hace falta, se dibuja primero.
- [x] **Cerrada el 2026-12-26 (AB-89).** Los errores de ingreso mandan, en los dos idiomas, a hablar con un administrador. La primera
  instalación manda los correos desde la casilla de su dominio y la de la segunda sigue en AB-273. Lo de los proveedores
  está en AB-15, arriba.
- [x] **Cerrada el 2026-12-26 (AB-90).** En 29 días la primera instalación recibió 3 cambios que no eran mensajes, el último el
  2026-12-14, y los descartó: `WhatsAppWebhookReader` ignora los demás campos y los cuenta en el registro.
- [x] **Cerrada el 2026-12-25 (AB-91).** El código de vinculación sigue con la plantilla del ingreso; qué cuenta lo pidió
  (`LoginCode.RequestedByUserId`) se conserva lo mismo que el código, 30 días por defecto.
- [x] **Descartada el 2026-12-25 (AB-92).** No hay lista de «no me invites»: invita sólo quien administra usuarios, a su gente. Del
  consentimiento queda quién lo confirmó y cuándo, como hasta ahora.
- [x] **Hecha el 2026-12-25 (AB-92).** La casilla del consentimiento muestra el número al que sale la invitación, al crear la cuenta y
  al reenviarla, para releerlo antes de mandar.
- [x] Un límite diario de invitaciones por correo, además de la espera por cuenta: N7 (882b8717) suma el tope por
  administrador y la reserva dentro del tope de todos ([administración](../features/administracion.md)).
- [x] **Descartada el 2026-12-25 (AB-93).** Las invitaciones por WhatsApp no llevan límite diario: las manda sólo quien administra
  usuarios, de a una y confirmando el consentimiento.
- [x] **Decidida el 2026-12-25 (AB-112).** `users.read` sigue viendo «Leída» en la última invitación.

El plan también registraba dos actualizaciones ya hechas: retención del cuerpo a 90 días y
adaptación de la política a perfil/invitaciones. No se vuelven a abrir como tareas de implementación;
la coherencia con un producto derivado sí se revisa al preparar su producción.

## Notas heredadas por confirmar

- Resuelto el 2026-11-16 (N31, 12eb2a28): el tope diario de códigos tiene su índice parcial
  `(Channel, SentAtUtc) WHERE SentAtUtc IS NOT NULL`, en la migración `AddIdentityRetentionIndexes`.

Cada casilla se cierra con evidencia del trabajo concreto y fecha/commit. Una modificación de
documentación no acredita ejecución, aprobación externa ni despliegue.

## Formularios: baja, reactivación y eliminación

Las [reglas implementadas](../features/formularios.md#dar-de-baja-reactivar-y-eliminar--2026-10-21), su review y la integración local conservan su evidencia propia. La baja con un envío abierto, la deprecación confirmada, reactivar y eliminar se prueban una sola vez en el [piloto único posterior a E2](#formularios-piloto-único-con-meta-después-de-e2), junto con los otros recorridos pendientes. No se inició ese piloto durante el desarrollo.

## Formularios: borrar un catálogo que nunca se usó

Programado y verificado localmente el 2026-12-08 ([regla](../features/formularios.md#borrar-un-catálogo-que-nunca-se-usó--bc1-a-2026-12-08),
AB-302). Falta una prueba a mano en dev, después de publicarlo:

- [ ] Un catálogo Manual nuevo, sin usar: «Borrar» desde ⋮ y desde el tacho de la lista, con la confirmación y el aviso.
- [ ] Un catálogo que usa un formulario: los dos apagados, con el motivo en el tooltip, también con el teclado y en el celular.
- [ ] Un catálogo de filtros sin usar se borra; uno `External` no ofrece «Borrar».

## Formularios: catálogos E1

La carga de una vez, el valor tipado y elegir varias están implementados según las [reglas de E1](../features/formularios.md#catálogos-base-de-la-etapa-e1--2026-10-21). El [cierre local conjunto](../features/formularios.md#verificación-local-de-catálogos-e1--2026-10-22) y el [code review cerrado el 2026-10-22](../reviews/2026-10-22-code-review-catalogos-e1.md#cierre-local) se conservan. La prueba física de importación, valores y casillas se reúne con [E2](../features/formularios.md#catálogos-con-campos-extra-y-filtros-por-persona--e2-2026-10-23) en el [piloto único](#formularios-piloto-único-con-meta-después-de-e2), por decisión del usuario.

## Formularios: piloto único con Meta después de E2

**Pendiente:** primero corregir el [code review de E2](../reviews/2026-10-23-code-review-catalogos-e2.md), después una sola prueba guiada con Aspire, túnel y proveedores reales. Este recorrido reúne los pendientes de baja/reactivación/eliminación, menú/detalle, contactos simultáneos y catálogos E1/E2; no repite como pendientes las comprobaciones físicas anteriores ya acreditadas arriba.

- [ ] Preparar Zonas y Proveedores ficticios con CUIT, Zona de ese catálogo y al menos otro campo de dato; pegar opciones e importar su XLSX. Revisar altas, cambios, bajas y errores antes de aplicar, conservando las identidades por código. Definir qué título y descripción viajan y la presentación propia de una pregunta.
- [ ] Cargar zonas distintas a dos personas y publicar un formulario con catálogo, elegir varias y archivos. Cada persona ve sólo sus opciones en su celular y sólo los campos elegidos para mostrarse. A una persona sin el dato se le bloquea el envío con el motivo, sin mandar la lista completa. Revisar la muestra por destinatario y los avisos no bloqueantes antes de publicar.
- [ ] Con dos o tres contactos simultáneos, en Asistente y Atención manual, comprobar que cada número recibe sólo su propuesta y contexto; un turno lento no detiene a los otros. Revisar y enviar una sugerencia desde el chat y completar su formulario.
- [ ] Confirmar en un `nfm_reply` real de CheckboxGroup el array de identidades, el orden que entrega Meta y la diferencia entre `[]` y clave ausente. La implementación conserva el orden recibido; no se afirma que Meta devuelva el orden físico de selección.
- [ ] Una pregunta opcional de «elegir varias», filtrada, que queda sin opciones para una persona manda un `CheckboxGroup` vacío. La referencia de Meta pide de 1 a 20 opciones, y E1 sólo confirmó el Dropdown vacío: confirmar qué hace Meta al publicar y al abrir el Flow.
- [ ] Completar respuestas con varias opciones y archivos. En MF1 y su bloque Por aprobar, recorrer D2 y pantalla completa, regreso a la misma fila y filtros, flechas según origen y PDF dentro de la acción que lo generó. La cuenta que sólo decide no ve respuestas ni pantalla completa.
- [ ] Revisar los campos sellados en planilla, detalle, Excel y PDF, también después de editar valores/nombres del catálogo. Probar Columnas y «Solo las columnas visibles», el orden entre opciones y «alguna de». El chat conserva su tarjeta. Los campos de dato se ven por defecto y los de filtro son optativos en la planilla; el PDF muestra sólo los de dato.
- [ ] Usar además un catálogo decimal y comprobar texto y valor histórico en respuesta y PDF. En una elección simple Excel conserva el límite de 15 cifras significativas y los valores de varias conservan texto canónico exacto; exportar el catálogo escribe números de Excel hasta 15 cifras y, más largos, su texto exacto. En inglés comprobar nombres de pregunta/campo y el respaldo individual de una etiqueta sin traducir.
- [ ] Con un envío abierto, dar de baja el formulario: deja de ofrecerse en selector, asistente y sugerencias. Responder ese envío antes de vencer y comprobar respuesta, aprobación, avisos y PDF conservados. Al vencer el último envío abierto, verificar la deprecación de todas las versiones y su estado en listado/editor; un resultado Sin confirmar se consulta antes de repetir.
- [ ] Reactivar: sigue en Dados de baja durante la publicación y vuelve a Activos sólo al aprobar Meta la versión nueva; usa Flows nuevos y continúa la numeración. Eliminar otro formulario sin respuestas ni envíos abiertos: desaparece, conserva el prefijo reservado y depreca sus Flows. Uno con respuestas no ofrece Eliminar.

Al cerrar cada recorrido se registra su resultado y el alcance real, sin confundirlo con escenas sintéticas o Meta controlado. Se conservan respuestas y archivos reales; se restauran configuración de prueba, datos de cuenta y modo original de los chats, se cierran las sesiones temporales y se ejecuta `aspire stop`. No se inicia este piloto como parte del cierre técnico de E2.

## Formularios: renglones, lo que quedó de la prueba integral — 2026-11-11

La prueba integral del 2026-11-09 aprobó con el usuario los ocho puntos de renglones (traspaso 12, §5, [retirado](../history/README.md#traspasos-2-a-18-al-multitenant-2026-12-04)). Quedan:

- [ ] Por WhatsApp, volver con la flecha del ítem 3 al 2 y contestar «No» antes de enviar. La respuesta tiene que traer
  sólo los ítems 1 y 2. El 2026-11-07 se comprobó que llegan sólo las claves de lo visitado, y la prueba integral terminó
  con un «No» sin volver.
- [x] **Cerrada el 2026-12-26 (AB-65).** La lectura de una respuesta con ítems en inglés: la planilla y el detalle
  (`responsesRows.spec.ts`), los datos (`FormRowsReadHttpTests`), el PDF (`FormPdfRendererTests`) y el Excel, abierto con Excel.
- [ ] Los ejemplos HTTP exportados al front (`src/test/fixtures/forms-http/`) todavía dicen `flow-static-7.3-r11`. Se
  actualizan con la próxima exportación conjunta.

## Soporte: lo que quedó sin ver en dev — 2026-12-06

Las siete fases de [Soporte](../features/soporte.md) se probaron en dev contra el Jira real (`SOP`) y con el WhatsApp
del titular: las dos primeras el 2026-12-01 y el 2026-12-02, y las demás el 2026-12-06. Esto quedó afuera de esa prueba;
las pruebas de integración con el Jira simulado no la reemplazan. La procedencia está en
[history](../history/README.md#soporte-2026-12-06).

- [x] **La calificación real del arnés** ([ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md), punto 6),
  el 2026-12-06, con el sí del titular (AB-267). La clasificación pasó 10 de 10 (`soporte_clasif_20261206_02`). En
  WhatsApp, `channel-support-mixed-form-en` perdía el pedido al soporte (AB-268). Con la descripción nueva del agente,
  `soporte_canal_20261206_11` pasó 14 de 14, y `agente_20261206_01` repitió `channel-agent` con 32 de 32. Está en la
  [evidencia para habilitar perfiles](../guides/configurar-ia.md#evidencia-para-habilitar-perfiles).
- [ ] **«A mí también me pasa»** necesita un pedido abierto de otra persona de la misma empresa. Cierra con dos cuentas
  con `helpdesk.request`: una pide; la otra ve el parecido en «Nuevo pedido», lo abre, se suma y lo encuentra en «Mis
  pedidos», y su respuesta llega con su nombre; en `SOP`, el ticket suma el comentario «Se sumó» y no hay otro ticket.
  Hoy lo cubren `HelpdeskJoinTests` y las escenas del front.
- [ ] **Un pedido «Sistema»:** dev no tuvo fallas. Cierra con la primera falla que dev anote como Error: un pedido
  «Sistema» con `origen-sistema` en `SOP`, que se ve sólo en «De todos», y, si la falla vuelve después de «Resuelto», un
  solo «Volvió a pasar» que reabre el ticket. Hoy lo cubre `HelpdeskSystemRequestTests`, con una ruta de prueba que dev
  no tiene.
- [ ] **«Grabar la pantalla», a mano:** quedó sin probar. Cierra cuando, en la compu, la barra «Grabando» corta la
  grabación en el tope de «Configuración › Soporte», el video llega al pedido y a `SOP` como adjunto, y en el celular la
  opción no aparece y «Adjuntar video» abre la galería o la cámara. Hoy lo cubren los tests y las escenas del front, sin
  un navegador que grabe de verdad.
- [ ] **La subida de la fase 7 a un cliente, heredada por confirmar.** El diseño pedía que el valor nuevo de las
  acciones de un caso (`SupportRequest`), el caso activo del agente y la capacidad se leyeran un despliegue antes de
  escribirse y ofrecerse
  ([I4](../features/inteligencia-artificial.md#motor-único-y-propuestas-por-canal--etapa-5)), y la regla de Soporte no
  dice cómo se subió. Cierra al confirmarlo contra el código o con un plan de subida, como el de la
  [fase 6](../features/soporte.md#la-subida), antes de llevar la fase 7 a la instalación de un cliente.
- [x] **El patrón `*Service` + `*Steps`** (AB-266), decidido el 2026-12-06. La enmienda del
  [ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md#enmiendas) lo llama coordinador de pasos y le pone
  condiciones. `TransactionBoundaryTests` exige declarar a todo tipo de Application sin límite propio que corre más de uno
  ajeno, y que el declarado no reciba ni corra la unidad de trabajo. Al escribirlo aparecieron trece, diez de ellos ya en
  ARCA, Formularios y WhatsApp. Cada módulo los declara con su motivo.
