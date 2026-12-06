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
  Los tests automáticos con Meta simulado no cierran esta prueba.

- [ ] Completar los recorridos con proveedores externos: Google real, SMTP real e invitaciones
  y verificar/vincular/desvincular teléfono con Meta, además de los casos del refactor anterior.
  No volver a declarar ausentes los recorridos locales acreditados el 2026-10-01. Registrar
  entorno, versión, resultados y límites; una suite automática no prueba al proveedor real.
- [ ] Comprobar el arranque real con una base nueva aislada, migraciones, seed e ingreso del
  administrador inicial. Las pruebas automáticas de bases vacías y el bundle ya pasaron;
  queda la experiencia de la aplicación levantada, sin borrar la base habitual.
- [x] Completar en roles los caminos de salida con cambios (migas, menú, Atrás y recarga) y los escenarios
  responsive/teclado: en la prueba integral, con RO3-D, las migas, el menú lateral, Atrás, el teclado y 390/320 px el
  2026-11-19, y la recarga con el aviso del navegador el 2026-11-24.
  Alta/edición, Admin protegido, User inmutable, rol inexistente, rechazos de permisos y
  Cancelar/volver tienen evidencia con API real en la revisión del 2026-10-01.

- [ ] **Reglas a Configuración** ([regla](../architecture/backend.md#reglas-de-negocio-en-configuración-2026-11-22)): con un
  nombre de la aplicación y un remitente nuevos en Apariencia › «Nombre y correos», entrar con un código por correo y ver
  los dos en el correo que llega; con la conexión de ARCA activa (después de la homologación), el renglón «Aviso de
  vencimiento» de «Certificado», su diálogo (de 1 a 365) y que con sólo «Ver conexión» no tiene lápiz; opcional, «Páginas
  de un PDF» en 2 y un PDF de tres páginas desde el celular: la respuesta dice «más de 2 páginas», una sola vez.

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

La administración de dispositivos y sesiones (listar sesiones activas y cerrarlas a distancia)
es una propuesta heredada del diseño inicial y del diseño de Administración retirado.
No está implementada ni tiene una entrega actual acordada: antes de retomarla, confirmar
su alcance y diseñar el manejo de autorizaciones/tokens de OpenIddict. Esto es distinto de
la revocación de todas las sesiones al desactivar o borrar una cuenta, que ya existe.

## Adopción visual y mensajes

- [ ] Completar la [unificación transversal de mensajes](../../../ArquitecturaBaseFront/docs/plans/2026-09-30-unificacion-mensajes.md):
  falta revisar la recuperación de un resultado incierto en los flujos de código y de redirects (ingreso y registro con
  código, el regreso de Google y `VerifyDestinationDialog`). El emisor en todos los consumidores, el límite de imports de
  Sonner, la espera de un 429 y la cancelación en el clasificador, el adaptador sin props y su montaje único ya están
  (2026-10-03); no se vuelven a abrir.
- [ ] Sincronizar biblioteca y lienzo externos según el [fundamento visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md), incluidos los tableros de Inicio (2026-10-04) y del panel (2026-10-05).
  Incluye las piezas de WhatsApp que quedaron atrás, los tokens Campo y roles de Apariencia, filtros, layout y editor
  de roles; corregir el texto de invitación y notas antiguas del lienzo. Esta auditoría no accedió a esos artefactos.
  También los tableros de los lienzos provisorios y apartes del [mapa](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md),
  ya congelados en `docs/design` del front porque el Sistema visual es de otra cuenta: los de Formularios (CW, LD y CP;
  SA; CM; EX, DL y XL), roles (RO3-D), el motivo de lo apagado, un dato por columna, las acciones de un encabezado,
  desplegables, información del negocio, sin permiso, ordenar por columnas y tarjetas del chat.
- [ ] **«Ordenar por» con la pieza única para elegir** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#ordenar-por-columnas--2026-11-22)):
  `SortMenu` arma su lista con `Dialog` y las piezas de menú de antes, y OT1-C lo dibuja con el botón de barra y la lista
  de `Picker` (DS1-A). Se cierra cuando `Picker` acepta dos grupos («Columna» y «Orden») y `SortMenu` lo usa, con sus
  escenas a 1440, 390 y 320.
- [ ] Completar los tableros responsive y estados que todavía enumera el fundamento. Roles,
  Configuración y acceso público ya tienen evidencia local a 320 px; no declarar todos los
  tableros móviles ausentes ni todos los recorridos verificados.
- [ ] Revisar con teclado el desplazamiento de `main` al entrar desde el menú o con foco en
  `body` (Re Pág, Av Pág, Espacio y flechas), pendiente heredado del editor de roles.
  Definir una solución con el diseño antes de cambiar foco o caparazón.
- [ ] Completar la auditoría de accesibilidad móvil y objetivos táctiles del fundamento visual.
  `Button`/`IconButton` compactos conservan 30/26 px y `Page.backTo` una caja de 24 px;
  las capturas desde 320 px no demuestran blancos de 44 × 44 px en todas las acciones.
  Acceso público y los checks móviles del selector de permisos sí tienen tamaños ampliados.
- [ ] Evaluar enlaces reales para Ver/Editar en `RowActions`, para abrir en otra pestaña o copiar
  destino. El separador de acciones y el tema claro ya se corrigieron; no son trabajo pendiente.
- [ ] Confirmar con el diseño las decisiones heredadas por omisión: rol User preseleccionado,
  invitación inicialmente marcada, verificación de medios y formato visible del número.
  Selección masiva, marca y pantallas nuevas requieren su propio contrato y elección.

### Pruebas a mano del front: el criterio

El código y la corrida completa del 2026-11-26 están en verde; queda mirarlos a mano. Los tableros se pasan al lienzo con el
ítem de la biblioteca, arriba.

- [ ] **Las acciones de un encabezado** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#íconos-y-acciones)): con una conexión de ARCA
  activa (después de la homologación), «Acciones de la conexión» › «Desconectar» va al final, en rojo y después de una
  línea; abrir la confirmación y cancelarla devuelve el foco al ⋮.
- [ ] **Diálogos con la lista de chequeo** ([regla](../../../ArquitecturaBaseFront/docs/design/dialogos-con-la-lista-de-chequeo.md#cómo-quedó-2026-11-11)): en
  inglés y a 390 px, «Exportar respuestas a Excel», «Dar de baja», «Eliminar» y «Publicar en WhatsApp»: los datos en
  `DataList`, un solo aviso y nada suelto; con el teclado, el foco vuelve a quien abrió cada uno. La prueba integral los
  recorrió en español en la compu.
- [ ] **El motivo de lo apagado** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#el-motivo-de-lo-apagado--2026-11-09)): en un celular
  real, tocar «Permitir elegir varias» de una pregunta del bloque y una (i): el motivo se abre arriba y la casilla no se
  marca. Con el Narrador, Tab hasta un botón apagado: dice el nombre, «no disponible» y el motivo. El 24/11 se vieron el
  toque a 390 px y el árbol de accesibilidad.
- [ ] **Un dato por columna** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#un-dato-por-columna--2026-11-09)): un dato por celda en un
  catálogo sin permiso de edición y a 390 px («Texto» y «Código» aparte, «Se elimina al guardar» en «Estado»), en la
  planilla de un formulario con bloque, documentos y una pregunta nueva («Corregida», «3 ítems», «2 documentos», sin «(desde
  v3)»), en Usuarios («Correo», «WhatsApp», «Verificado»), en Datos de las personas («Estado», «Catálogo») y en Formularios
  que faltan › Descartados («Descartó», «Descartado»).
- [ ] **Una sola pieza para elegir** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#elegir-de-una-lista)): en un celular real, la
  pregunta de catálogo de la carga abre a pantalla completa con su nombre, la ×, el buscador (más de diez) y renglones de
  56 px; al reabrirla, la elegida lleva su tilde; en una de elegir varias, marcar no cierra y «Listo (2)» deja los nombres o
  «y N más». Opcional, con el Narrador: Roles nombra todas las elegidas y cada opción se lee con su descripción.
- [ ] **Información del negocio** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#información-del-negocio)): una franja que cierra pasada
  la medianoche dice «del día siguiente»; dos días que se pisan se marcan al guardar, debajo de la semana; en un celular
  real, una zona debajo de la otra en el orden de siempre, sin desplazar la página de costado. IN1-C, IN2, IN3, la sólo
  lectura y la falta de permiso se probaron el 24/11.
- [ ] **La falta de permiso** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#la-falta-de-permiso--2026-11-24)): en un celular real, con la
  cuenta sin «Información del negocio», `/configuracion/negocio` escrito a mano queda en su dirección, con su nombre en la
  banda, «No tenés permiso» y «Volver al inicio». La compu y la 404 se probaron el 24/11.
- [ ] **Tarjetas del chat** ([regla](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#tarjetas-con-datos-del-chat-y-datos-de-etiqueta-y-valor--2026-11-25)):
  en el chat de Inicio, a 1440 y 390 px, una propuesta de catálogo desde una planilla (la ficha en `DataList`, la muestra con
  «A · CUIT» y el pie «Primeras 3 de N filas»), una de formulario (las preguntas en una tabla) y una respuesta con fuentes
  («Fuente verificada», «Abrir fuente» y «Consultado …» al pie); y «Enviar un formulario» del chat de WhatsApp con `DataList`
  en su recuadro. La tarjeta de importación se vio el 25/11.

## Despliegue y operación

- [x] Primer despliegue real (2026-11-26): el push del backend publicó Azure dev con `deploy.yml` (corrida 45922520503);
  `/health` sano, el issuer público y el ingreso con Google como administrador ([Azure dev](../deploy/azure-dev.md#comprobaciones-todavía-externas)).
- [x] El disparador del front (2026-11-26): variable `DEV_DEPLOY_ENABLED` y secret `BACKEND_WORKFLOW_TOKEN`, un PAT que
  vence el 2027-11-26 ([etapa 5](../deploy/azure-dev.md#etapa-5-permitir-que-un-push-del-front-solicite-la-publicación)).
- [ ] WhatsApp en Azure dev: prendido y con el webhook de Meta apuntando a Azure (2026-11-26); falta un mensaje real que
  llegue a la bandeja de Azure.
- [ ] Lo que queda de la [lista antes del primer despliegue](../guides/despliegue.md#lista-antes-del-primer-despliegue): respaldo
  de los PFX aparte de la Container App, destino de OpenTelemetry y cupo de Gmail anotado (la alerta de 5xx y el
  presupuesto los crea el script desde el 2026-11-27). Probar en Azure el código por correo, la renovación de la sesión y
  un reinicio.
- [ ] Planificar WhatsApp en producción: el piloto de formularios del 2026-10-11 ya usó una cuenta
  configurada, con pago y número reales. Falta el número de producción y su PIN, las plantillas en su
  cuenta, HTTPS/webhook propio, secreto de la app requerido, monitoreo del token y del costo, y el
  control de cambio de identidad (un número reciclado llega con otro BSUID y no traslada la cuenta).
- [ ] Los datos de ejemplo de dev y de la base local dejan de ser del agro (AB-146): un juego neutro con negocios
  variados, como el de los tests y las escenas desde el 2026-11-30, sin perder lo que usan las pruebas a mano pendientes.

## Núcleo: lo que quedó fuera de los arreglos del 2026-11-14

Las 31 tareas de los arreglos del núcleo están programadas (15 y 16/11). Esto quedó
afuera por decisión del usuario del 2026-11-14 y sigue anotado, con su evidencia, en la
[revisión del núcleo](../reviews/2026-11-14-arquitectura-nucleo.md). Contrastado con el código el 2026-11-18.

- [ ] **Antes de pasar de una réplica:** la lease de la limpieza de archivos (N28). Hoy cada copia recorre todo el contenedor;
  el borrado con el ETag del listado ya está (9be27c20). Se cierra con la lease y un test de dos hosts.
- [ ] **Con volumen real que medir:** un solo lock y un correo por vez en la cola (N29); listar sólo lo pendiente en la
  limpieza (N28); el índice y los trigramas de la búsqueda de usuarios (N30); los conteos de personas en cada lectura de roles
  (N32); y un control que impida crear índices que bloquean tablas grandes en una migración (N34: el renombre y el borrado
  ya los frena `MigrationCoexistenceTests`). Se cierran con `EXPLAIN ANALYZE` sobre datos de ese tamaño.
- [ ] **Pruebas reales:** carga del pedido de código y de `/health` contra el plan de la base (N6 y N29); listado, conteos y
  catálogo de roles con un millón de cuentas (N30 a N32); el primer despliegue con los chequeos de Container Apps,
  `AllowedHosts`, `ForwardedHeaders`, `Caching:KeyPrefix`, el pool y la consola JSON (N6, N10, N17 y N19); y restaurar base
  y contenedor juntos (N15, abajo en IA).
- [ ] **Observaciones menores todavía abiertas:** O1 (los 429 de negocio no mandan el encabezado `Retry-After`; el front lee
  el cuerpo), O2 (dos versiones con redirect URIs distintas se pisan el cliente `web` al reiniciar), O5 (la reserva borra
  todos los vencidos sin tope), O7 (un diferido que choca al confirmar da 500, aunque `IUnitOfWork` promete traducirlo),
  O10 (`LoginAudit`, `LoginCode` y `StoredFile` no dicen por qué no tienen FK a la cuenta) y lo que queda de O8, los
  comentarios viejos de `LoginCodeService.cs:39-41`, `AccountCreationPolicy.cs:11-12`, `RoleRow.cs:3` y
  `EmailOptions.cs:27-30`. Se arreglan al tocar esos archivos.
- [ ] **Limpieza de lo retirado (B4):** la tabla `LoginLinks` la vacía la retención; después se pueden ir la tabla, la
  entidad, lo de los enlaces en `ILoginLinkRepository` y la invalidación de los pendientes
  (`PhoneNumberLinker.VoidPendingLinksAsync`), que ya no cambia nada. Se queda el lock por cuenta (`LockAccountAsync`,
  `login-link:`) con el mismo texto, porque el texto es el lock ([backend](../architecture/backend.md#locks)).

## Formularios: lo que quedó fuera de los arreglos del 2026-11-14

Las 41 tareas de los arreglos de Formularios se programaron el 15 y el 16/11, y la marca de F2, el 17/11. La corrida completa
del cierre dio verde el 17/11 sobre `02c60e91` (11.656/11.656; el detalle está en `4b3a292b`). La
[revisión de Formularios](../reviews/2026-11-14-arquitectura-formularios.md) dice qué commit arregló cada hallazgo y qué se hizo
distinto de lo previsto. Esto quedó afuera. Contrastado con el código el 2026-11-18.

- [ ] **B2, para el núcleo.** Una cuenta borrada conserva los permisos de sus roles: `PermissionReader.cs:14-19` lee
  `UserRoles` sin mirar si la cuenta está borrada, y el borrado lógico deja los roles. El test en rojo
  (`A_deleted_account_keeps_no_permissions_of_its_roles`) está en `.artifacts/pruebas/nucleo-B2-DeleteUserEndpointTests.cs`,
  fuera de Git. Se cierra con ese test commiteado y un lector que no le conceda nada a una cuenta borrada o inactiva.
- [ ] **Menores de la segunda revisión adversarial (2026-11-16), sin decisión nueva:**
  - F4: quien corrigió una versión anterior puede aprobar. `FormApprovalReader.cs:21-23` mira sólo el `CorrectedByUserId` de
    la respuesta de la tarea y el `ReviewedByUserId` del documento que apunta a ella, sin recorrer `ReplacesRecordId`.
  - B1, el toque viejo: `NoLongerIssuable` le contesta a cualquier botón viejo de una respuesta anulada sin `DecisionTapId`,
    también a una ya emitida y revertida, con un texto un poco inexacto (`FormIssueConfirmationService.cs:45-48`).
  - F22: el canal de WhatsApp compara códigos `Forms.*` literales, y cualquier otro `Forbidden` dice «tu cuenta no puede
    armar» (`WhatsAppAssistantAuthoringPolicy.cs:49-50`). Los módulos se cruzan por puertos neutrales: falta un motivo
    neutral en el puerto.
- [ ] **Menores que decide el usuario.** Los de migraciones y versiones (2b-1, 2b-2, 2b-5 y `NotApplicable`) conviene
  cerrarlos antes del primer despliegue. Lo que se corrija lleva su test; lo que se acepte, una línea en la regla.
  - F2, la auto-consulta de la primera pasada: si `channel.GetAsync` falla sin nada enviado, la reconsulta no encola y el
    `NotFound` termina «destinatario no disponible», que se reintenta a mano (`FormActionEffectService.cs:86-100`). Reenviar,
    porque no hubo efecto, o dejarla «En duda».
  - 2b-1 (F15): sólo la migración y la captura escriben `BusinessFormRecordCatalogFields`. Un campo que selló un nodo viejo
    durante el despliegue no entra hasta otra captura. Un relleno idempotente en el despliegue siguiente, o aceptarlo por escrito.
  - 2b-2 (F15): `20261116111033_AddFormRecordCatalogFields.cs:60-69` inserta `->> 'key'` y `-> 'name'` en columnas NOT NULL,
    sin COALESCE ni filtro. `appdb` no tiene casos (85 campos, 16/11). Corregir el SQL antes del primer despliegue, o dejarlo
    verificado.
  - 2b-3 (F31), heredado sin comprobar: un «no encontrado» del motor deja la extracción en `pending` hasta siete días, y quien
    revisa ve «leyendo». Un plazo menor, si molesta.
  - 2b-5: `20261116114811_FormActionRunStallNotice.cs:20` marca como avisados los runs fallidos o en duda que ya había. Lo que
    un nodo viejo deje fallido después lo anuncia el nuevo. Es esperable: falta aceptarlo por escrito.
  - 2c-6 (F47): el tope de 500 carpetas se aplica sólo al crear una (`FormFolderTree.cs:22`); las del sistema que crea
    «Agregar» no lo cuentan.
  - La convivencia de `NotApplicable`, heredado sin comprobar: una copia vieja no toma ese valor por terminal en el reintento
    de un aviso a un rol y encola a quien se fue del rol. Aceptarlo ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md))
    o sellar el estado en el run.
  - La tarea 10, el PDF: un snapshot sin `TimeZoneId` sale en UTC (`SkiaFormPdfRenderer.cs:507-508`), y un `WriteOnce` con un
    `Uncertain` pendiente podría ver otra hora que el original. Sin producción, sólo toca datos de desarrollo.
  - F6-4: el escáner de PDF no ve variantes raras de la sintaxis de `stream` ni un `/Filter` por referencia (anotado en F6).
- [ ] **De los planes retirados el 2026-11-26, sin decisión nueva:**
  - La zona del Excel (XL2): sin una zona legible en el perfil, «Recibida» cae directo a UTC
    (`FormExportResponsePolicy.ZoneAsync`); tiene que pasar antes por la del negocio, como `FormDashboardZonePolicy` y el
    PDF. Se cierra con su test y las dos reglas que hoy dicen UTC.
  - El retiro de Flows al pasar a la app: ninguna prueba cruza `AppOnly` con `IFormUnusedVersionReader`
    (`FormRetirementSourceIntegrationTests` publica sólo por el canal). Se cierra con una de integración que publique por
    WhatsApp, pase a la app y vea la versión de WhatsApp entre las no usadas (`ListUnusedAsync`).
  - Los lectores del contrato en el front: `httpContract.test.ts` sólo comprueba que estén los cuerpos de
    `forms-http/app-only` y `forms-http/folders`. Se cierra cuando los lean `api/response.ts` (con `appOnly`) y
    `api/folders.ts` (árbol, menú y formularios de una carpeta).
- [ ] **El segundo despliegue de las carpetas como menús (CM1 a CM6).** `FoldersAsMenus` es el primero de dos: deja
  `MenuPlacement` y `CK_FormFolders_MenuPlacement` para la versión anterior, con el default `None`, y no agrega el CHECK del
  ícono ([regla](../features/formularios.md#carpetas--cp1-a-a-cp5-a-2026-11-09), «Dos despliegues»). El segundo va en otra
  migración y otro despliegue, sólo cuando `FoldersAsMenus` ya esté desplegada en todos los ambientes. Esa migración:
  - repite los pasos 1 a 4 de `FoldersAsMenus` para lo que haya escrito la versión anterior: pasa lo del tercer nivel o más
    abajo a su antecesora del segundo, con la clave del sistema que le falte, borra esas carpetas y pone `folder` en el
    primer nivel que no tenga ícono;
  - recién ahí anula el ícono de las subcarpetas, que `FoldersAsMenus` les deja porque la versión anterior las sigue
    mostrando como menú propio;
  - agrega a `BusinessFormFolderConfiguration` el CHECK `CK_FormFolders_MenuIcon` =
    `("ParentId" IS NULL) = ("MenuIcon" IS NOT NULL)`, que sale generado, y lo anota en `MigrationCoexistenceTests`: la
    versión anterior, la de `FoldersAsMenus`, ya lo cumple;
  - borra a mano, en esa misma migración, `CK_FormFolders_MenuPlacement` y la columna `MenuPlacement`. Es lo que EF había
    generado y se sacó de `FoldersAsMenus`: en Up, `DropCheckConstraint("CK_FormFolders_MenuPlacement")` y
    `DropColumn("MenuPlacement")`; en Down, `AddColumn<string>` (`character varying(16)`, no nula, default `None`) y
    `AddCheckConstraint` con `"MenuPlacement" IN ('None', 'Own', 'Forms', 'Administration')`.

  Después se saca del código la tolerancia: `BusinessFormFolder.TwoLevels` y `ShownIcon`, con los que `FormFolderReader` y
  `FormFolderService` leen y escriben como dos niveles lo que guardó la versión anterior (el menú sin ícono, la subcarpeta
  con ícono y lo de más abajo del segundo nivel).
- **Aceptado por diseño:** 2c-5 (F11). El tope de dos exportaciones o importaciones a la vez por copia lo pueden ocupar dos
  pedidos lentos de una persona (`BusinessFormsApiRegistration.cs:20-23`). Ese `GlobalLimiter` es el único de la app: si otro
  módulo asignara uno, lo reemplazaría.
- [ ] **Antes de pasar de una réplica:** la reserva de una acción que no se renueva (F32). Se cierra con la renovación y un
  test de dos hosts.
- [ ] **Con volumen real que medir:** lo demás de F33, F34 a F36, F39, F41 a F46, el aviso de «hay más» de F48 y escribir el
  XLSX por partes (F11). Los escenarios están en la revisión.
- [ ] **Pruebas reales:** las de la [revisión](../reviews/2026-11-14-arquitectura-formularios.md#controles-y-pruebas-que-conviene-sumar):
  millones de filas con `EXPLAIN ANALYZE`, exportaciones y cargas a la vez midiendo la memoria, los encabezados de uso de
  Meta y un despliegue gradual con dos versiones.

### Pruebas a mano de Formularios: el criterio

Van en la prueba integral; lo que quede abierto después se anota acá.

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
- [ ] **Sólo en la app** ([regla](../features/formularios.md#formularios-sólo-en-la-app--sa1-a-a-sa5-2026-11-09)): publicar al
  instante, «Dónde se completa», volver a WhatsApp con Meta, la baja y que «Enviar formulario» no lo liste pasaron en la
  prueba integral (20 y 21/11). Falta: con un envío abierto de la versión de WhatsApp, pasarlo a la app y responder ese
  envío antes de que venza; que el asistente no lo ofrezca, y que un pedido por WhatsApp que lo nombra reciba que se
  completa en la app, con el enlace a su carga (O55). Sin el módulo (SA5), con «Quitar WhatsApp» en una copia.
- [ ] **El Excel en una hoja** ([regla](../features/formularios.md#el-bloque-de-renglones-en-la-lectura--rg4-a-2026-11-07)):
  abrir en Excel el archivo de un formulario con bloque (como «Remito de prueba»), filtrar por una pregunta del ítem y armar
  una tabla dinámica. La hoja única, las filas por ítem, las fechas y el inglés ya se vieron en la prueba integral.
- [ ] **La respuesta como el formulario** ([regla](../features/formularios.md#la-respuesta-como-el-formulario--vf1-a-y-vf2-a-2026-11-22)):
  a 390 px, abrir una respuesta desde la planilla: va a la pantalla completa, con la actividad en recuadros y un recuadro
  por ítem del bloque. Aprobar con otra cuenta una respuesta con datos de catálogo y abrir el PDF nuevo: cada dato de la
  opción en su renglón, no debajo del valor (R4). Con una cuenta que ve todas las respuestas sin «Corregir y anular
  respuestas», una ajena no muestra «Corregir» ni «Anular», ni apagados. Opcional: lo que propuso el asistente lleva su
  marca y sus datos en renglones propios (R1).
- [ ] **Documentos por WhatsApp** ([regla](../features/formularios.md#la-bandeja-documentos-recibidos--doc5-a-2026-11-12)): lo
  que no recorrió la prueba integral. Con Meta: comprobantes reales de varios bancos y billeteras (seguro, con duda y sin
  reconocer), la vista oficial del Flow r14 y el pie «{formulario} · prellenado» de una carga por fila; calibrar los cupos
  de lectura (10 por persona y 50 por instalación) y el tope de 50 filas, después de revisar la retención del proveedor
  (abajo, en IA). En la app: el tablero de un formulario (períodos, reparto por banco, «Ver como tabla», quien sólo carga,
  celular), DOC6 con tres sin clasificar parecidos, «Cómo viene leyendo» con sus ejemplos, y en Inicio una foto, un PDF y un
  Word con el clip.
- [ ] **Acciones por resolver, F2** ([regla](../features/formularios.md#motor-de-acciones-y-aprobación--etapa-4-g5-y-g3g4)):
  con una regla cuya acción falla sin reintento (por ejemplo, «Pedir aprobación» a un rol sin miembros), la columna «Reglas»
  dice «Por resolver» para todo el que ve la planilla, y quien administra reglas y ve todas las respuestas tiene la pestaña
  «Por resolver (N)», que filtra y cuenta respuestas. A quien cargó le llega un aviso, una sola vez. Al anular o corregir la
  respuesta, deja de contar.
- [ ] **Revisar un tema de «Formularios que faltan», F7** ([regla](../features/formularios.md#formularios-que-faltan--etapa-5)):
  pedir por WhatsApp un formulario que no existe; el tema nuevo aparece sin revisar, con «Marcar como revisado». Hasta
  revisarlo, el asistente no se lo ofrece a otra persona; después, sí, sólo con el nombre. Un tema descartado que otro pedido
  reabre vuelve a quedar sin revisar.
- [ ] **Confirmar un documento repetido, F13** ([regla](../features/formularios.md#la-bandeja-documentos-recibidos--doc5-a-2026-11-12)):
  un comprobante que repite una respuesta guardada (la misma operación, monto y fecha) y quedó «para revisar acá». Al pasarlo
  desde la bandeja, la app avisa que repite la guardada, con su número; sin confirmar no se guarda nada, y al confirmar pasa
  igual.
- [ ] **El teléfono, heredado de la Etapa 2 de catálogos** ([verificación de cierre](../features/formularios.md#verificación-de-cierre--2026-10-11)):
  los máximos de texto, una pregunta opcional sin responder frente a false y una sesión abierta de una versión anterior. Los
  decimales (12,50 y 12.50): hasta r15 WhatsApp rechazaba la coma (O29); con r16 pasa en WhatsApp Web y falta el celular
  ([WhatsApp](../features/whatsapp.md#piloto-de-formularios)).

## ARCA: homologación y cuentas reales

Lo programado de las seis etapas de ARCA está en [ARCA](../features/arca.md); estas comprobaciones necesitan ARCA real
(homologación con una CUIT del usuario, la clave fiscal de la plataforma o la imagen publicada). Las familias que siguen
están en la [hoja de ruta](2026-10-31-arca-formularios-estandar.md#lo-que-sigue).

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
- [ ] **Robot de delegación** ([regla](../features/arca.md#delegación-con-robot-modo-3)): hacer la
  [corrida real](../guides/robot-arca.md#la-corrida-real) con las cuentas del usuario, sobre la imagen con Chromium
  publicada por primera vez ([receta](../guides/robot-arca.md#despliegue)). Mirar las tres opciones del modo a 390 px,
  «Volver a probar la clave de la plataforma» (H5), ARCA lenta frente a pantalla cambiada (H18), el correo cuando la
  plataforma se rinde (H19), el punto de venta propio sin repetirlo (O10) y los menores de O9. Medir memoria y CPU de una
  pasada de cada lado y de las dos juntas (H22) y anotarlo en [la guía](../guides/robot-arca.md#memoria-y-cpu-de-una-pasada);
  si no entran en el despliegue, correr un lado por vez por host.
- [ ] **Arreglos de la revisión de ARCA** ([regla](../features/arca.md#emisión-de-comprobantes-etapas-3-y-4)): una venta con
  fecha anterior a la del último comprobante (el aviso en «¿La emito?» y la revisión con «Emitir con la fecha de hoy», H1 y
  B2), la «Factura» v2 que elige el cliente por inicial en WhatsApp (B5), «Factura C» en español con la cuenta en inglés
  (H28), el total con dos decimales (H29) y la métrica `ArquitecturaBase.Arca.Invoicing` (H26). Con la homologación,
  confirmar lo que hoy sale del manual: el 10016 por fecha, los errores de la constancia y la ventana del WSAA
  ([revisión](../reviews/2026-11-14-arquitectura-arca.md#cómo-seguir)).

## ARCA: lo que quedó fuera de los arreglos del 2026-11-14

- [ ] **Con volumen real que medir:** más puntos de venta o lotes en la cola (lo que queda de H33, que pide revisar el
  [ADR 0028](../decisions/0028-emision-de-comprobantes-arca.md)), la limpieza que lista todo el almacén en cada copia (H35,
  del núcleo, junto con N28), leer sin lock el ticket vigente (H36) y sumar un cliente nuevo sin cargar todo «Clientes» bajo
  su lock (H37). Los escenarios están en la [revisión](../reviews/2026-11-14-arquitectura-arca.md#a-gran-escala).
- [ ] **Observaciones menores, heredadas por confirmar** ([revisión](../reviews/2026-11-14-arquitectura-arca.md#observaciones-menores)):
  O1 a O3, O5 a O8, O11, O12, lo que queda de O9 (que confirma la corrida real) y el aviso de O13 sobre el `Down` de
  `AddArcaVouchers`. O4, O10, la espera de O9 y «siete tablas» ya están. Se contrastan con el código al tomarlas; O5 sigue
  abierta: `catalogPartyLookup.ts` deja pasar once ceros.

## Inteligencia artificial

La [calificación OpenAI](../guides/configurar-ia.md#evidencia-para-habilitar-perfiles) registra el modelo de texto y STT exactos, sus perfiles/instrucciones y los 48 casos ficticios; no acredita otra cuenta, proveedor ni datos reales.

- [ ] Verificar Anthropic con credenciales propias y calificar su modelo exacto antes de declararlo. Registrar proveedor, modelo, resultado, uso y límites sin secretos; las pruebas de OpenAI no lo sustituyen.
- [ ] Revisar egress y retención de las cuentas OpenAI y Anthropic antes de usar datos reales
  (`store:false` no es retención cero). Hasta entonces, el piloto usa datos ficticios.
- [ ] Restaurar en un ambiente aislado la base, el anillo de claves y el `InstallationId`, y comprobar que se
  descifran la credencial, los comprobantes y el contenido del asistente antes de habilitar tráfico. El contenedor de
  archivos privados se restaura a la misma hora que la base ([Azure](../deploy/azure-setup.md#restaurar-a-un-momento-dado)),
  y se comprueba que abren una foto de una respuesta, un PDF de ARCA y un archivo del asistente, y que un archivo borrado
  por la limpieza se recupera del borrado temporal (N15).
- [ ] Probar una segunda instalación independiente (base, anillo e ID, UserSecretsId, prefijo de Redis,
  origen y credenciales propios) y comprobar que no comparte nada con la primera.
- [ ] En el despliegue: anillo de IA en secrets o Key Vault, el destino de OpenTelemetry y la alerta de 5xx, como
  dice la [guía](../guides/despliegue.md#logs-trazas-y-alertas) (la consola ya escribe JSON con el `TraceId` y el
  `UserId`, N10), dos réplicas reales y apagado con turnos en curso (deben quedar Uncertain o Expired, sin reenviarse).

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

- [ ] Procedimiento probado de borrado/anonimización: cuenta, roles/logins, códigos/enlaces/auditorías,
  invitaciones, contactos, mensajes, lecturas por operador, operaciones salientes y receipts
  (mensajes, lecturas y operaciones antes de contactos por sus FK Restrict), autorizaciones
  y tokens OpenIddict, y copias de correos en Enviados de Gmail. ARCA se suma (H25): los comprobantes, su pedido y su PDF se
  conservan durante el plazo fiscal que fija el negocio con su contador, y un pedido de borrado no los alcanza dentro de ese
  plazo; la purga al vencer queda para después.
- [ ] Plazos y retención de los contactos y de las cuentas borradas; reflejar en la política y el procedimiento los que
  ya rigen. Los de `LoginCodes`, `LoginLinks`, `LoginAudits` (IP, navegador y lo escrito en un fallido), `UserInvitations` y los tokens de
  OpenIddict los aplica la retención de N16 con los plazos que elige el administrador en Configuración general ›
  «Privacidad y retención» ([administración](../features/administracion.md#privacidad-y-retención-rc1-a-2026-11-22)). El
  contenido de los mensajes y del asistente se limpia a los días de Configuración › WhatsApp (90 por defecto), las
  conversaciones de Inicio a los de Configuración › IA (30) y los documentos recibidos a los de Configuración › Formularios
  (90), mientras la Api corre; ninguna limpia con la Api apagada. La política publicada tiene que prometer los valores
  configurados (P1-A).
- [ ] Revisión profesional de transferencias internacionales, registro de la base, domicilio del
  responsable y plazos prometidos. Es una consulta pendiente heredada, no asesoramiento jurídico.
- [ ] Alinear nombre del negocio en web/correos/orientación de acceso y política; enlazarla desde
  login, registro, canje histórico, pie y comunicaciones de acceso antes de crear cuenta.
  El bot anterior está retirado; las superficies nuevas se diseñan primero.
- [ ] Canal humano de contacto en los recursos de acceso de ambos idiomas y un remitente propio para correo;
  revisar el tratamiento de los datos por los proveedores.
- [ ] Revisar que las suscripciones del webhook incluyan solo los campos usados (`messages`).
- [ ] Revisar opt-in y propósito del código de vinculación, que usa la misma plantilla del ingreso;
  conservar en la retención qué cuenta pidió un código para el contacto de otra persona.
- [ ] Evaluar exclusión de invitaciones («no me invites») y la evidencia de consentimiento:
  actualmente queda quién y cuándo lo confirmó como administrador, no una aceptación del destinatario.
- [ ] Revisar la confirmación del contacto al invitar, para mitigar números/correos mal cargados.
- [x] Un límite diario de invitaciones por correo, además de la espera por cuenta: N7 (882b8717) suma el tope por
  administrador y la reserva dentro del tope de todos ([administración](../features/administracion.md)).
- [ ] Evaluar un límite diario de invitaciones por WhatsApp, que hoy no miran los topes del correo, y su costo.
- [ ] Evaluar si `users.read` debe ver «leída» o solamente «entregada» para la última invitación.

El plan también registraba dos actualizaciones ya hechas: retención del cuerpo a 90 días y
adaptación de la política a perfil/invitaciones. No se vuelven a abrir como tareas de implementación;
la coherencia con un producto derivado sí se revisa al preparar su producción.

## Notas heredadas por confirmar

- La carrera de arranque en tests de configuración WhatsApp/Google requiere revisar el test
  actual antes de actuar: `WhatsAppRegistrationTests` ya invoca `IStartupValidator`; no afirmar
  que conserva el defecto del plan original.
- Resuelto el 2026-11-16 (N31, 12eb2a28): el tope diario de códigos tiene su índice parcial
  `(Channel, SentAtUtc) WHERE SentAtUtc IS NOT NULL`, en la migración `AddIdentityRetentionIndexes`.

Cada casilla se cierra con evidencia del trabajo concreto y fecha/commit. Una modificación de
documentación no acredita ejecución, aprobación externa ni despliegue.

## Formularios: baja, reactivación y eliminación

Las [reglas implementadas](../features/formularios.md#dar-de-baja-reactivar-y-eliminar--2026-10-21), su review y la integración local conservan su evidencia propia. La baja con un envío abierto, la deprecación confirmada, reactivar y eliminar se prueban una sola vez en el [piloto único posterior a E2](#formularios-piloto-único-con-meta-después-de-e2), junto con los otros recorridos pendientes. No se inició ese piloto durante el desarrollo.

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
- [ ] La lectura de una respuesta con ítems en inglés: la planilla, el detalle, el Excel y el PDF. La prueba integral la
  recorrió en español.
- [ ] Los ejemplos HTTP exportados al front (`src/test/fixtures/forms-http/`) todavía dicen `flow-static-7.3-r11`. Se
  actualizan con la próxima exportación conjunta.
- [ ] Opcional: sumar el bloque a las escenas visuales `responses` (vista rápida), `chatForms` y `formPdf`. Hoy lo cubren
  sus tests de componente.

## Soporte: lo que quedó sin ver en dev — 2026-12-06

Las siete fases de [Soporte](../features/soporte.md) se probaron en dev contra el Jira real (`SOP`) y con el WhatsApp
del titular: las dos primeras el 2026-12-01 y el 2026-12-02, y las demás el 2026-12-06. Esto quedó afuera de esa prueba;
las pruebas de integración con el Jira simulado no la reemplazan. La procedencia está en
[history](../history/README.md#soporte-2026-12-06).

- [ ] **La calificación real del arnés** ([ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md), punto 6):
  los sets `helpdesk-classification` (fase 5, diez casos) y `channel-support` (fase 7, 14 casos) de
  [`harnesses/assistant-qualification`](../../harnesses/assistant-qualification/README.md) se corrieron contra el modelo
  real el 2026-12-06, con el sí del titular (AB-267). La clasificación pasó 10 de 10 (`soporte_clasif_20261206_02`).
  WhatsApp pasó 13 de 14 (`soporte_canal_20261206_08` y, sólo la orden escondida, `_10`): en
  `channel-support-mixed-form-en` el modelo propone sólo el formulario y el pedido al soporte se pierde, sin derivar
  (AB-268). Cierra cuando ese caso pasa, después de decidir AB-268, y el resultado queda en la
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
- [ ] **El patrón `*Service` + `*Steps`, un desvío de la regla de guardado.** `HelpdeskSyncService` (la consulta a Jira
  de `POST api/helpdesk/refresh`) y `HelpdeskClassificationService` (la clasificación, dentro del envío) no abren
  límites: llaman en orden a los de `HelpdeskSyncSteps` y `HelpdeskClassificationSteps`, uno por método, con Jira o la
  IA entre medio y sin transacción. Cada paso respeta un límite por método público, y `TransactionBoundaryTests` lo
  acepta porque los `*Steps` tienen su contrato en `Interfaces/Services`; separar la reserva, el efecto y la
  confirmación es lo que pide el [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md) para lo que sale del
  sistema. Pero [una sola forma de guardar](../architecture/backend.md#una-sola-forma-de-guardar) dice que un servicio
  no llama al método de escritura de otro y que la única excepción, que no se copia, es el webhook de WhatsApp: en el
  resto de la app, quien corre la reserva, el efecto y la confirmación en límites separados es un host en segundo
  plano, como los workers de ARCA, de Formularios y del envío de Soporte. Cierra cuando el titular decide entre una
  enmienda del [ADR 0001](../decisions/0001-transaccion-explicita-por-caso-de-uso.md) que nombre el patrón en
  backend.md y en `TransactionBoundaryTests`, o pasar esas corridas a un host. Hasta entonces no se copia.
