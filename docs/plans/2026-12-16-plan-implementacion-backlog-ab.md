# Plan maestro de implementación del backlog AB

**Revisión del 16/12/2026 · [Tablero AB](https://ezequielellena0003.atlassian.net/jira/software/projects/AB/boards/2) · Planificación, sin inicio de programación.**

El orden se aplica por dependencia técnica. Se puede avanzar en archivos independientes después de revisar los cambios locales. Este plan no autoriza encender funciones, ejecutar pilotos reales ni publicar.

## 1. Fuentes, corte e inventario

- [Auditoría Q01–Q14](../reviews/2026-12-16-calidad-backend-frontend.md) y [plan de limpieza](2026-12-16-limpieza-backend-frontend.md).
- [Auditoría AG-01 a AG-34 y contraste de la sección 12](../reviews/2026-12-16-antigravity-calidad.md) y [plan técnico con anexo](2026-12-16-antigravity-limpieza.md).
- [Arquitectura](../architecture/backend.md), [pendientes de Formularios](formularios/README.md), [revisión integral del 12/12](../reviews/2026-12-12-claude-revision-integral.md) y [producción por instalación](2026-11-27-produccion-por-cliente.md).
- Jira, consulta `project = AB AND statusCategory != Done`. Revisión del back local `1f0386735`, front `8e59b0d7`. Ambos tienen cambios sin integrar. Volver a registrar las revisiones al iniciar cada corte.

### Resultado del saneamiento

- **Cierres del 25/12/2026.** AB-28, AB-67, AB-84, AB-102, AB-104, AB-111, AB-382 y AB-388: lo que les quedaba se descartó por improbable o porque no afecta a la app. De AB-388 siguen AB-399 y AB-402. Lo que este plan les asigna más abajo ya no se hace.
- **Decididas el 25/12/2026.** AB-16, AB-37, AB-50, AB-91, AB-93, AB-110, AB-112, AB-116 y AB-146 se cierran como están, sin cambios. De AB-92 se hizo la casilla con el número y se descartó lo demás. Tampoco se hace lo que este plan les asigna más abajo.
- **Cierres del 26/12/2026.** Con evidencia de producción: AB-12, AB-13, AB-20, AB-21, AB-23, AB-42, AB-43, AB-90 y AB-441. Por baja probabilidad o porque piden dos réplicas o un volumen que ninguna instalación tiene: AB-44, AB-46, AB-47, AB-70, AB-103 y AB-275. Hechos por otro camino: AB-276 y AB-440. Sin cambios en la app: AB-15, AB-38, AB-39, AB-85, AB-86 y AB-89. Lo que este plan les asigna más abajo ya no se hace. Lo que quedaba de alguno pasó a AB-14 (copia de los certificados), AB-22 (dos réplicas), AB-30 (invitación por WhatsApp y desvincular) y AB-105 (F46). El motivo de cada uno está en su ticket y en [verificación y producción](verificacion-y-produccion.md).
- **Segunda tanda del 26/12/2026.** Terminados: AB-271, AB-292, AB-323, AB-393, AB-420, AB-423, AB-432, AB-433, AB-434 y AB-437. AB-301 sale al tablero del multitenant. Pruebas a mano que ya cubren las automáticas: AB-45, AB-57, AB-59 a AB-62, AB-65 y AB-76 a AB-83. Sin error, sin cambio en la app o con un volumen que nadie tiene: AB-17, AB-22, AB-36, AB-55, AB-75, AB-105, AB-277 y AB-279 a AB-282. Lo que este plan les asigna más abajo ya no se hace. Lo que quedaba de alguno pasó a AB-54 (los otros proveedores de IA), AB-73 (O9 y O11 del robot), AB-399 (el historial con Jira) y AB-425 (O12). AB-424 se revisó y sigue abierto por R1-03 y R1-04.
- **Tercera tanda del 26/12/2026.** Hechos: AB-354, AB-422, AB-447, AB-450, AB-455 y AB-456 (la prueba a mano de los reportes va con AB-443); AB-305, con cinco archivos que todavía preguntan cada pocos segundos mientras algo está en curso; y AB-97, que se resuelve con la [ficha de un reporte](../features/reportes.md). Sin hacer, porque nadie los pidió o no pasan en el uso normal: AB-31, AB-52, AB-53, AB-71, AB-95, AB-106, AB-113, AB-114, AB-115 y AB-325. Juntados sin descartar nada: AB-25, AB-26, AB-30, AB-51, AB-56, AB-63 y AB-64 en AB-24 (una sola pasada con el celular); AB-34, AB-35, AB-72, AB-74, AB-426 y AB-427 en AB-33 (una sola prueba con ARCA); AB-155 a AB-161 en AB-152; AB-107 en AB-428; y AB-435 en AB-352. Lo que quedaba de alguno pasó a AB-351 («Actualizar ahora», de AB-354), a AB-322 (dos puntos de AB-325) y a AB-352 (un formulario junto con otra respuesta, de AB-52). El trabajo de los juntados sigue como lo dice este plan, con la clave del ticket que los reúne.
- **Cuarta tanda del 26/12/2026, los planes.** Cerrados sin hacer: AB-98 (recorridos con Playwright) y AB-121 (avisos por Telegram). AB-40 (procesos cargados a mano) queda como lista de ideas: cada capacidad se hace cuando una empresa la pida. Juntados en AB-352: AB-41 (alta de una persona) y AB-392 (pedir soporte desde Inicio). Decidido: AB-428, con el [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md). Siguen AB-269, después de la segunda publicación, y AB-152, después de ordenar el motor. AB-87 se cerró el mismo día: en el celular los botones se ven igual y responden en una zona más grande. Lo que este plan les asigna más abajo a los cerrados ya no se hace; lo de los juntados sigue en AB-352.
- **Quinta tanda, del 28/12/2026: los 35 que quedaban, uno por uno.** Terminado: AB-399 (el historial y el reintento de una respuesta de Soporte). Sin hacer, con lo que los retoma: AB-54 (otro proveedor de IA, cuando una empresa lo elija), AB-73 (el robot de ARCA, antes de prenderlo), AB-379 (tablas propias, con el primer módulo privado que guarde datos) y AB-449 (Microsoft 365, cuando una empresa lo use). Cerrados con su arreglo chico en AB-352: AB-402 («Crear borrador» con otra carga en curso) y AB-421 (el texto del certificado distinto en la consulta). Juntados sin descartar nada: AB-438 en AB-24, AB-374 en AB-273 y AB-49 en AB-27. AB-381 ya no espera a AB-379. Quedan 25 abiertos. Lo que este plan les asigna más abajo a los cerrados ya no se hace; lo de los juntados sigue con la clave del ticket que los reúne.
- De los 20 cierres originales, continúan cerrados por entrega o sustitución AB-278, AB-283, AB-288, AB-289, AB-303, AB-304, AB-312, AB-331, AB-332, AB-333, AB-336, AB-353, AB-356, AB-367, AB-368 y AB-376. El aislamiento residual de AB-356 se verifica en AB-382. Los pendientes de AB-278 siguen en AB-403.
- Se reabrieron AB-281 (revisión específica del front de Soporte, cerrado el 26/12/2026), AB-330 (diagnóstico de la sonda de IA) y AB-371 (causa y espera de SQL Server). AB-291 se reabrió y volvió a cerrar tras verificar los cuatro vínculos Blocks de CE-P1 a CE-P5.
- Cerrados adicionales. AB-101 por la reexportación conjunta `77929535` a r16. AB-69 conserva la lectura de app-only y folders. AB-94 por las siete fases entregadas, con SO4 en AB-392. AB-300 por MW7 de Wolverine, con H3 decidido y 18 h de medición histórica. AB-393 cubre la nueva transición.
- AB-375 conserva la preparación del interruptor apagado. AB-68 sigue abierto porque `f4c8e2874` está en `origin/bot/AB-68` y fuera de `main`. La guardia de log de AB-271 ya está y se cerró el 26/12/2026.

### Recuento verificado

Cada clave figura una vez en el inventario del final. Las 24 subtareas nuevas se muestran aparte de las demás tarjetas, que incluyen índices y subtareas preexistentes. Se cuenta la ola principal de cada tarjeta. Un índice puede cerrar después de sus entregas.

| Ola | Alcance | Otras tarjetas | Subtareas nuevas | Total |
|---|---|---:|---:|---:|
| 0 | Integración, recuperación, reposo y mediciones | 5 | 1 | 6 |
| 1 | Fallos funcionales, seguridad, integridad y preparación E6 | 16 | 12 | 28 |
| 2 | Rendimiento, avisos, guardias, revisiones y limpieza | 30 | 11 | 41 |
| 3 | Operación y producto decidido | 34 | 0 | 34 |
| 4 | 33 decisiones, 4 pruebas de volumen y 38 manuales | 75 | 0 | 75 |
| **Total sin épicas** | | **160** | **24** | **184** |

Con las 10 épicas abiertas (AB-1 a AB-9 y AB-130) hay **194 tickets abiertos**. El número de tickets no equivale a esfuerzo ni a cantidad de commits.

## 2. Reglas para ejecutar y validar

1. Antes de editar, comparar el archivo con `main`, respetar los cambios sin commitear y leer las instrucciones del área. No normalizar el árbol completo ni incluir cambios de otra sesión. Cuando un archivo está en curso, coordinar con esa sesión y revalidar sobre la versión integrada.
2. Cada defecto comienza por una prueba que demuestre el problema. Si la hipótesis no se reproduce, guardar la contraprueba y revisar el alcance. Separar corrección, optimización, contrato y refactorización. Un commit chico y reversible por corte, en español y sin push.
3. Seguir [validar un cambio](../guides/validar-un-cambio.md) y el [carril compartido](../../harnesses/carril/README.md). Por corte, build y pruebas rápidas del área. Al cerrar, build sin advertencias, unitarios y arquitectura completos, integración afectada y en front tipos, lint, pruebas y escenas afectadas. Una corrida completa diaria confirma el conjunto. Registrar pruebas ejecutadas, revisión y pendientes por separado.
4. Blocks expresa una precedencia obligatoria. Relates indica coordinación, regresión o antecedente. Los controles previos a escalar, publicar o habilitar una función se evalúan para ese efecto específico. No congelar todo un repositorio mientras se mide otro entorno.

## 3. Ola 0 — Integración y reposo

El [ADR 0038](../decisions/0038-los-workers-esperan-un-aviso.md) fue sustituido por el [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md). El back de referencia todavía usa Wolverine. Los [ADR 0049](../decisions/0049-cero-consultas-de-descubrimiento-en-reposo.md) y [0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md) son trabajo local al corte. La versión en preparación usa RabbitMQ como transporte único y Hangfire pasivo.

| Trabajo | Evidencia de salida |
|---|---|
| AB-292 y [AB-393](https://ezequielellena0003.atlassian.net/browse/AB-393) | Registrar revisiones compatibles. Probar outbox, confirmación y reentrega sin doble efecto, caída tras el último trabajo, vencimientos, orden, salud y aislamiento. Verificar uno y dos hosts sin consultas de descubrimiento. Ensayar en copia drenaje con el binario anterior, pausa de escritores, validación de pendientes y catálogo, y reversión al artefacto anterior. |
| AB-409, parte de AB-390 | AG-19. Revisar registro tras falla transitoria de AB-318, competencia manual y automática, pool y lock distribuido. ScheduledJobsSettingsService.cs:42-58 separa actualización y ejecución. Revisar HangfireRecurringJobRegistrar.cs:77-88 y PassiveHangfireServer. Validar lectura sin tracking, revisión, logs y auditoría en cortes propios. |
| AB-271 y AB-373 | Probar silencio en reposo, trazas con trabajo o falla y guardia negativa. Con artefacto y publicación autorizados, registrar log y CPU por entorno. AB-373 exige menos de 0,01 vCPU sin crecimiento en 24 h y control del trabajo del pool. No trasladar la medición de Wolverine a RabbitMQ. |
| AB-301 | Adaptación posterior al multitenant, con aislamiento y reparto por empresa. No bloquea la base. |

### Archivos compartidos y paralelismo

- Back. Coordinar EmailDeliveryProcessor y WhatsAppWebhookPersistence con AB-395 y AB-396. Revalidar AG-09 en HelpdeskDispatchProcessor, HelpdeskDispatchesPendingHandler y ArcaVouchersPendingHandler con AB-399 y AB-400. Los servicios de ronda conservan un fallback de 30 s. Probar que un pendiente futuro no produzca despertares perpetuos.
- Front. LV3 toca AiAssistantPage, dictado, documentos, propuestas, agente, liveNotices, useLiveOperation y noPollingQueries.test.ts. Integrar los dos extremos del contrato antes de intervenir esos archivos con AB-406 y AB-416. El ingreso y la paginación pueden avanzar si sus archivos siguen independientes.
- Guardias. Coordinar BackgroundPollingTests y MessagingBoundaryTests con AB-382 y AB-412. Separar el cambio de finales de línea de la migración. La medición de 24 h no impide correcciones locales independientes.

## 4. Ola 1 — Correcciones prioritarias

### 1A. Red de pruebas y entrada

| Ticket | Alcance y aceptación |
|---|---|
| [AB-382](https://ezequielellena0003.atlassian.net/browse/AB-382) | AG-04, AG-26, AG-27 y Q10. SQL estable en LF y CRLF, prueba Migration_operations_have_portable_sql_values y política anterior preservada. Aislar las variantes de render de rutas y revisar el singleton, sin duplicar el proveedor del render básico. Medir IL con controles equivalentes. Menos de 30 s es una meta. AB-111 conserva mocks y cohortes pendientes. |
| AB-371 | Confirmar número de excepción, esperar la entrada de un lector sin privilegios de administrador y repetir con carga. Esperar ONLINE como `sa` no basta. **Hecho el 20/12:** no era el 18401. La revisión esperaba en `tempdb` detrás de tablas temporales en transacción (`SqlException` -2); ahora de `tempdb` se revisan el nivel de base y lo otorgado a `public`, sin su catálogo. |
| [AB-383](https://ezequielellena0003.atlassian.net/browse/AB-383) | AG-01, AG-10, AG-11, AG-13 y Q02. Recuperar ingreso y reenvío, editar OTP, sanear página y tamaño con fallback 20, controlar foco y módulos, validar roles y limpiar búsqueda. En useAssistantSuggestion actualizar now al recibir 429 y cortar al vencer. Probar 60 s de inactividad, espera de 30 s y 5 s adicionales sin renders ni GET. |
| AB-84, AB-362 y AB-363 | Acreditar recuperación de registro, ingreso, regreso de Google y verificación antes de retirar el plan de mensajes. R5 exige consultas al abrir y de a 20 por consumidor. Picker ya tiene botones onLoadMore. Corregir etiqueta y teclado con AB-408. |
| AB-330 | Respuesta inesperada de texto en segundo turno, con detección y texto es/en sin afirmar incompatibilidad del modelo. Coordinar con AB-323. **Hecho el 20/12:** un doble que contesta con texto tras `probe_lookup` deja fallar sólo `toolResult`, y la pantalla lo explica como respuesta inesperada que pide volver a probar, en es/en. |

### 1B. Integridad, seguridad y concurrencia

| Ticket | Alcance y aceptación |
|---|---|
| [AB-384](https://ezequielellena0003.atlassian.net/browse/AB-384) | AG-02, AG-06, AG-21.1 y AG-21.8 y Q05. FilesFit debe respetar visibilidad y archivos retenidos en app y conversación. Flows mantiene su rechazo de archivo condicional. Recuperar manifiesto ilegible sin 500 ni aceptación sin huella. Medir una lectura de cabecera por catálogo en PreviewAsync, conservando orden, filtros, idioma y grupos. Retención y PDF en cortes separados. |
| [AB-385](https://ezequielellena0003.atlassian.net/browse/AB-385) | AG-03, AG-20.2, AG-21.4, AG-29.3 y Q07. La IP ya se fija. Verificar política del destino resuelto, túnel y TLS. Probar limpieza del certificado y redacción. No recortar permisos efectivos a tablas y vistas al optimizar. |
| [AB-386](https://ezequielellena0003.atlassian.net/browse/AB-386) | AG-05, AG-17.1, AG-20.4 y Q07. Reproducir el flujo Bearer completo antes de atribuir un 500 al constructor. El máximo técnico es 4. Mantener el [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md) hasta decidir otra política. Probar descubrimiento, cambios de secreto, compatibilidad y destinos. Ambos lectores ya escapan ILIKE. Compartir LikePatterns con AB-385. |
| [AB-387](https://ezequielellena0003.atlassian.net/browse/AB-387) | AG-07, AG-08, AG-16.2, AG-20.3, AG-23 y AG-29.1. AB-394 textos y zonas, AB-395 logs y códigos para cuentas borradas, AB-396 correo y contacto bajo concurrencia, AB-397 roles y claims preservados, AB-398 cultura del asistente. Probar locks reales de usuario y contacto antes de cambiarlos. |
| [AB-389](https://ezequielellena0003.atlassian.net/browse/AB-389) | AG-12, AG-14, AG-15, AG-16.1 y AG-24. AB-404 grabaciones completas y pistas liberadas. AB-405 seis editores con borradores y conflictos recuperables. AB-406 adjuntos, audio y datos de sesión. AB-407 errores de ARCA, almacenamiento, zona, idiomas y mensajes de acción. |

### 1C. Recuperación durable y preparación del piloto

- [AB-388](https://ezequielellena0003.atlassian.net/browse/AB-388) y AB-399, Soporte. Q01 antes de Q06, AG-09, AG-20.1, AG-21.5 y AG-29.2. Probar total cero, dos páginas válidas, 0 de 1, 100 de 101 y página vacía, permisos, error y eliminación real. Ante lectura inconclusa conservar historial y marcador, sin duplicar comentarios. Validar el refresh dirigido durante el general, vencimientos, claves locales, fallos parciales y revocación de reproducción. Medir la indexación del historial después de proteger su integridad.
- AB-388 y AB-400, ARCA. AG-09, AG-20.5 y Q14. Desempatar Oldest por Environment, Cuit, PointOfSale y VoucherType. Para PDF, NextAttemptAtUtc e Id. Probar más empates que el tamaño del lote, reservas y versión futura. Mantener cupos independientes por persona y por llamada SOAP de fondo según [ARCA](../features/arca.md).
- AB-388 y AB-401, WhatsApp. AG-18.3 y AG-18.4. Mantener la identidad de cada documento entre toma, preparación y devolución. Probar aviso CC8-A al cambiar, descartar o vencer una carga sin mensaje nuevo, sólo después del commit.
- AB-375 y AB-338. E4 y E5 cerradas. La preparación offline está en `058b4302f`. Acreditar el interruptor sin activarlo. Para el piloto revisar los cortes aplicables de AB-384, AB-401, AB-402 y AB-407. Quedan a cargo del titular la calificación 28/28, el piloto con proveedores reales y la decisión de encender el canal en ese orden, con I4. Registrar por separado cada evidencia según [WhatsApp](../features/whatsapp.md#carga-conversacional--ab-338-alcance-y-cierre-2026-12-21); E6 cerró el 2026-12-21. AB-68 sigue su propia integración y revisión del retiro de Flows.

## 5. Ola 2 — Rendimiento, guardias y limpieza

### 2A. Rendimiento y avisos en vivo

| Tickets | Área | Trabajo |
|---|---|---|
| `AB-358`, `AB-359`, `AB-360`, `AB-364` | Formularios (Back + Front) | Evitar conteo completo de opciones al guardar catálogo (`AB-358`), validación repetida de presentación en cada lectura de detalle (`AB-359`), lock exclusivo al solo leer datos de personas (`AB-360`) y relectura de detalle/opciones en cada foco del editor (`AB-364`). Hechos el 20/12 en el back: AB-358 (`adc9d02f1`), AB-359 (`da8f8c19e`) y AB-360 (`8863d160e`). El seguimiento de AB-358 es AB-429: otras lecturas que sólo validan un catálogo con `FindAsync` cuentan sus opciones y sus usos. |
| `AB-361` | WhatsApp (Back) | Cachear/evitar consulta en vivo a Meta cada vez que se abre la pantalla de conexión (`R4`). Hecho el 20/12: back `2ce27f9ec` y front `91b016da`. La zona muestra lo último que contestó Meta, cinco minutos en Redis, y «Volver a comprobar» manda `refresh=true`. |
| AB-305 y AB-349 | R3–R8 y Q13 | AB-349 entregó las guardias. Mantener las excepciones vigentes con dueño en AB-358 a AB-364. Desde el 20/12 las guardas del back (R3, R4 y R8) no tienen excepciones. AB-305 se cerró el 26/12: las reglas R1 a R10 están puestas, con sus pruebas. El [ADR 0043](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) gobierna avisos y resincronización. |
| AB-55 | IA | Q03 y AG-21.6. Medir 1, 10 y 100 dueños distintos, repetidos y borrados. Precargar existencia por lote, conservar locks, cuotas y avisos. Verificar uso mensual. No asumir 800 consultas. |
| AB-46 y AB-70 | Réplicas | AG-21.3. La limpieza ya procesa lotes con versión. Acreditar lease y dos hosts, incluida H35. Probar renovación de reserva de acción F32. Coordinar con AB-411 antes de escalar. |
| AB-402 | WhatsApp | Q04, AG-18.1 y AG-18.2 y AG-21.7. Agrupar metadatos por contacto y MessageId, manteniendo integridad y almacenamiento por archivo. Medir ReloadAsync y distinguir entidades seguidas. Verificar prefijo de autoría y paginación del retiro con avance, sin excluir el final del calendario. |

**Control de LV2 a LV5.** Quedan cinco excepciones transitorias en [noPollingQueries.test.ts](../../../ArquitecturaBaseFront/src/test/architecture/noPollingQueries.test.ts): dos de Soporte (LV2) y tres de ARCA y Formularios (LV4). Preguntan sólo mientras algo está en curso y paran solas, así que desde el 26/12 no tienen ticket: cada una se pasa al aviso en vivo cuando se toque su pantalla. Al hacerlo, probar operación terminada antes de suscribirse, cancelación, reconexión, replay y resincronización. LV5 cierra con cero excepciones transitorias. Conservar las excepciones técnicas del transporte.

### 2B. Guardias y revisiones

- [AB-390](https://ezequielellena0003.atlassian.net/browse/AB-390). AB-409 arranca en Ola 0. AB-410 verifica salud y compatibilidad de secretos por módulo (AG-28). Probar datos anteriores, rotación, datos asociados y módulos apagados. No presumir HKDF uniforme. Formularios utiliza Data Protection. Cualquier migración requiere decisión independiente.
- AB-411. AG-22 y AG-28. Compartir sólo reglas de destino equivalentes tras AB-385 y AB-386. Probar partición IPv6 y comportamiento entre réplicas de avisos y revocación antes del ensayo de dos réplicas de AB-22. Reevaluar duplicaciones de rondas tras la migración.
- AB-412. AG-17 y AG-27. Cubrir siete módulos, revisiones, entradas sensibles, logging, persistencia síncrona, límites del front y pruebas directas. Comprobar cada control positivo y negativo. AB-413 cubre tags anotados, carril y esperas legítimas de Docker (AG-29.4).
- AB-275 y AB-276. Revisar coordinadores del ADR 0001 y aislamiento y repetibilidad del despliegue. AB-277 agrupa AB-279 (regla y prueba), AB-280 (instrucciones de IA), AB-281 (informe específico de front) y AB-282 (exploración en dev con efectos reales, sujeta a autorización).
- AB-403. Revisar A5 del [informe de Soporte](../reviews/2026-12-06-antigravity-soporte-back.md), reserva de respuesta de 30 minutos frente a 10 documentados. Clasificar A6–A12 y D1–D7 con evidencia o seguimiento. AB-408 completa AG-25 en accesibilidad, rutas, salida entre pestañas y transporte.

### 2C. Contratos, refactors y documentación

| Tickets | Alcance |
|---|---|
| [AB-391](https://ezequielellena0003.atlassian.net/browse/AB-391) y AB-414 | AG-30. Auditar consumidores, OpenAPI y ejemplos antes de retirar rutas, con [ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md). Mantener el POST de ejecución manual. |
| AB-415 | Q11 y AG-30 y AG-31. Conservar IsReadableAt y su vigencia de 24 h. Verificar ApplicationUserMapper.ToAccountOrNull, SystemSettings.SetDefaultTimeZoneId, WhatsAppSpreadsheetPreparationPolicy.CanDownloadAsync y FormPdfSecurity.IsEncrypted. Revisar exports, laboratorio y locales dinámicos con referencias semánticas. |
| AB-416 | Q08, Q09, Q12, AG-25.3, AG-32 y AG-33. Reusar useEntryColumns y la mezcla por id en tres acciones de Soporte, manteniendo canConfirm sólo al confirmar. Separar responsabilidades de navegación, avisos, IA, verificación y edición con pruebas de foco y borradores. Intervenir una operación por vez. |
| AB-417 | AG-34. Guía de retiro de WhatsApp con 13 tablas, exportación, orden de FK y test de paridad. Corregir referencias a módulos, roles, estándar visual y aislamiento de pruebas. Sólo el ensayo de retiro completo de AB-57 depende de esta guía. |
| AB-49 y AB-270 | Concentrar en AB-49 el retiro completo de LoginLinks, incluida migración tras retención, sin cambiar el lock por cuenta. AB-270 cubre la columna EmailLogoUrl. |
| AB-29, AB-48, AB-66, AB-69, AB-75, AB-100, AB-102, AB-104, AB-111 y AB-146 | Zona del Excel, observaciones de núcleo y módulos, lectura de contratos, revisión de arranque, escenas de renglones, mocks y datos neutros. Revisar cada pendiente contra la versión vigente. |

## 6. Ola 3 — Operación y producto

Se puede adelantar el diseño de controles de red, aislamiento y privacidad. Cada habilitación exige su propia evidencia. La calificación y los despliegues reales requieren autorización.

| Tickets | Objetivo operativo |
|---|---|
| AB-357 | Cerrado el 2026-12-21 sin restringir la salida de red (decisión del titular). El destino lo acredita AB-385. |
| AB-374 y AB-273 | Casilla y número propios de cada instalación y retiro de credenciales compartidas. AB-140 se cerró el 26/12: WhatsApp ya muestra el nombre visible aprobado y no hizo falta volver a registrar el número. |
| AB-12, AB-17 y AB-22 | Lista previa al despliegue, borrado y anonimización probados, claves de IA y apagado ordenado. Antes de dos réplicas verificar AB-46, AB-70 y AB-411. |
| AB-322, AB-323 y [AB-392](https://ezequielellena0003.atlassian.net/browse/AB-392) | Piloto de plantillas, verificación de proveedores y pedido desde el asistente de Inicio (SO4) cuando esté la primera etapa del motor del ADR 0034. Coordinar con AB-41. |

| Línea | Tickets | Alcance |
|---|---|---|
| Código privado por instalación | AB-377 → AB-378 → AB-379 → AB-380 → AB-381 | Cuatro relaciones Blocks verificadas. Armado, composición, transacciones, navegación y promoción según [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md). Coordinar permisos de CE-P2 con AB-397 y navegación de CE-P4 con AB-383 y AB-412. |
| **UI, Marca y Accesibilidad** | `AB-36`, `AB-39`, `AB-85`, `AB-86`, `AB-87`, `AB-269` | «Ordenar por» con pieza única (`AB-36`), nombre del negocio y política en acceso (`AB-39`), sincronización de biblioteca/lienzo y tableros responsive (`AB-85`, `AB-86`), objetivos táctiles `44 × 44 px` (`AB-87`) y logo de empresa en PDF de respuestas (`AB-269`). |
| **Núcleo, Archivos, ARCA y Alertas** | `AB-27`, `AB-41`, `AB-44`, `AB-121`, `AB-354` | Segundo despliegue de carpetas como menús (`AB-27`), acción del asistente para alta de personas `ADR 0034` (`AB-41`), health check/antivirus/respaldo de Azure Blob (`AB-44`), avisos operativos por Telegram `TG1–TG10` (`AB-121`) y precarga/actualización de catálogos ARCA (`AB-354`). |
| Carga multi-ítem C1 | AB-152, AB-155, AB-156, AB-157, AB-158, AB-159, AB-160 y AB-161 | Orden C1·3 a C1·9 según ADR 0037. Coordinar E1 compartida y evitar cambios simultáneos en captura, Flow, propuesta y documentos con E6. No supeditar trabajo independiente a la disponibilidad del piloto vivo. |

## 7. Ola 4 — Decisiones y pruebas reales

### 7.1 Decisiones de producto

Las 33 tarjetas de estas cinco reuniones incluyen 31 decisiones y dos mixtas (AB-53 y AB-71). AB-292 también lleva la etiqueta decision y se cuenta en la Ola 0. Se puede decidir desde ahora. Toda pantalla nueva requiere su diseño elegido antes de programar.

1. **Privacidad, Legales y Retención (`5`)** — `AB-15` (egress/retención OpenAI y Anthropic), `AB-16` (retención de respuestas de formularios), `AB-37` (`P1-A` plazos en política publicada), `AB-38` (consulta profesional sobre transferencias/registro), `AB-89` (canal humano de contacto y remitente propio).
2. **WhatsApp, Consentimiento y Plantillas (`7`)** — `AB-13` (plan WhatsApp producción), `AB-53` (contactos, plantillas Meta y conexión en pantalla), `AB-71` (documentos por WhatsApp `D-3` a `D-8`), `AB-91` (opt-in y código de vinculación), `AB-92` (exclusión y consentimiento en invitaciones), `AB-93` (límite diario de invitaciones), `AB-325` (mejoras de plantillas de atención).
3. **Formularios, Bases Externas e IA (`8`)** — `AB-28` (migraciones viejas `2b-*` y `NotApplicable`), `AB-32` (`RC5` cupos de IA por persona en pantalla: elegida LU1-A el 26/12, sin programar), `AB-40` (`PC1–PC5` y `ADR 0033`), `AB-52` (mezcla, entradas con foto/documento y Agentes), `AB-67` (menores de Formularios `F2`, `2b-3`, `2c-6`, `F6-4`), `AB-113` (búsqueda en vivo y orígenes externos en catálogos), `AB-351` (`BX1–BX3` y `ADR 0047`), [AB-352](2026-12-17-ab-352-herramientas-del-asistente.md) (herramientas internas y MCP en Inicio, WhatsApp y Claude).
4. **Identidad, Permisos, ARCA e Integraciones (`6`)** — `AB-50` (duraciones fijas del ingreso a `appsettings`), `AB-95` (hoja de ruta de webhooks, API pública, MCP, Mercado Libre/Pago), `AB-106` (`RC7-B` moneda en comprobantes ARCA), `AB-107` (próximos web services ARCA), `AB-112` (visibilidad de «leída» vs «entregada» para `users.read`), `AB-116` (administrar dispositivos y sesiones).
5. **UX, Diseño y E2E (`7`)** — `AB-97` (tableros que cruzan formularios y datos externos), `AB-98` (alcance de recorridos Playwright E2E), `AB-108` (foco/desplazamiento de `main` con teclado), `AB-109` (enlaces reales para Ver/Editar en `RowActions`), `AB-110` (confirmar decisiones heredadas), `AB-114` (copiar formularios), `AB-115` (solicitudes de ingreso).

### 7.2 Volumen real

| Ticket | Prerrequisito técnico | Qué mide |
|---|---|---|
| `AB-43` | Ola 0 + `AB-387` | Carga y configuración real del núcleo en Azure. |
| AB-47 | AB-46 y parte aplicable de AB-411 | Núcleo N28 a N34. |
| `AB-103` | AB-358, AB-359, AB-360 y AB-384 | Medición de Formularios con volumen real (`F11`, `F33` a `F48`). |
| AB-105 | AB-400 y H37 dentro de AB-105 | Antes de medir, comprobar búsqueda puntual de duplicados en FormIssuedCatalogItemRecorder sin cargar todo el catálogo, conservando validaciones y concurrencia. Medir H33, H36 y H37. |

### 7.3 Pruebas manuales

Agrupar por entorno disponible y versión verificada. Repetir los fallos y registrar el resultado. Las pruebas con proveedores o datos reales se coordinan con el titular.

1. **Celular real, lector de pantalla y planillas (11)** — Después de los cortes afectados de AB-383, AB-389 y AB-87.
   `AB-25`, `AB-51`, `AB-56`, `AB-59`, `AB-63`, `AB-77`, `AB-78`, `AB-80`, `AB-81`, `AB-82`, `AB-83`.
2. **Meta, WhatsApp y proveedores (9)** — Coordinar AB-338, AB-401 y AB-322 según el recorrido.
   `AB-20`, `AB-23`, `AB-24`, `AB-26`, `AB-30`, `AB-31`, `AB-54`, `AB-90`. *(Incluye `AB-45` sobre nombre, remitente y avisos en Configuración).*
3. **Homologación ARCA (7)** — Verificar AB-75, AB-400 y AB-407 según corresponda.
   `AB-33`, `AB-34`, `AB-35`, `AB-72`, `AB-73`, `AB-74`, `AB-76`.
4. **Formularios, aislamiento y despliegue (11)** — Coordinar AB-384 y la guía de AB-417 para el retiro completo.
   `AB-14` (restauración `N15`), `AB-21` (aislamiento entre dos instalaciones), `AB-42` (arranque con base limpia), `AB-57` (app sin WhatsApp `O55`, usando `quitar-whatsapp.md` actualizado en `AB-417`), `AB-58`, `AB-60`, `AB-61`, `AB-62`, `AB-64`, `AB-65`, `AB-79`.

## 8. Inventario por ola

Corte de Jira del 16/12/2026. Para actualizarlo, consultar todos los abiertos del proyecto, separar las épicas y comparar las claves únicas con este listado. Los enlaces a tareas cerradas en las secciones anteriores aportan antecedentes.

- **Ola 0 (6)** — AB-271, AB-292, AB-301, AB-373, AB-393, AB-409.
- **Ola 1 (28)** — AB-68, AB-84, AB-330, AB-338, AB-362, AB-363, AB-371, AB-375, AB-382, AB-383, AB-384, AB-385, AB-386, AB-387, AB-388, AB-389, AB-394, AB-395, AB-396, AB-397, AB-398, AB-399, AB-400, AB-401, AB-404, AB-405, AB-406, AB-407.
- **Ola 2 (41)** — AB-29, AB-46, AB-48, AB-49, AB-55, AB-66, AB-69, AB-70, AB-75, AB-100, AB-102, AB-104, AB-111, AB-146, AB-270, AB-275, AB-276, AB-277, AB-279, AB-280, AB-281, AB-282, AB-305, AB-358, AB-359, AB-360, AB-361, AB-364, AB-390, AB-391, AB-402, AB-403, AB-408, AB-410, AB-411, AB-412, AB-413, AB-414, AB-415, AB-416, AB-417.
- **Ola 3 (34)** — AB-12, AB-17, AB-22, AB-27, AB-36, AB-39, AB-41, AB-44, AB-85, AB-86, AB-87, AB-121, AB-140, AB-152, AB-155, AB-156, AB-157, AB-158, AB-159, AB-160, AB-161, AB-269, AB-273, AB-322, AB-323, AB-354, AB-357, AB-374, AB-377, AB-378, AB-379, AB-380, AB-381, AB-392.
- **Ola 4 (75)** — AB-13, AB-14, AB-15, AB-16, AB-20, AB-21, AB-23, AB-24, AB-25, AB-26, AB-28, AB-30, AB-31, AB-32, AB-33, AB-34, AB-35, AB-37, AB-38, AB-40, AB-42, AB-43, AB-45, AB-47, AB-50, AB-51, AB-52, AB-53, AB-54, AB-56, AB-57, AB-58, AB-59, AB-60, AB-61, AB-62, AB-63, AB-64, AB-65, AB-67, AB-71, AB-72, AB-73, AB-74, AB-76, AB-77, AB-78, AB-79, AB-80, AB-81, AB-82, AB-83, AB-89, AB-90, AB-91, AB-92, AB-93, AB-95, AB-97, AB-98, AB-103, AB-105, AB-106, AB-107, AB-108, AB-109, AB-110, AB-112, AB-113, AB-114, AB-115, AB-116, AB-325, AB-351, AB-352.

**Próximo control.** Registrar qué parte de la migración y LV3 llegó a cada main. Revalidar las rutas y los archivos que hayan cambiado. Al terminar una entrega, actualizar su ticket y este inventario, distinguir evidencia local de medición real y aplicar la [auditoría documental](../guides/auditar-documentacion.md).
