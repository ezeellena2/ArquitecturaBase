# Notificaciones · Revisión de diseño del 16/12/2026

**Estado de C8.0** · Diseño en revisión. Ningún corte aprobado, implementado ni verificado como producto. [Plan](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones) · [Ficha](../features/notificaciones.md) · [Spec](../specs/2026-12-15-notificaciones-design.md) · [Matriz](../specs/2026-12-16-notificaciones-casos.md) · [Recorridos](../../../ArquitecturaBaseFront/docs/design/notificaciones.md).

## Contraste entre las dos bases

El equipo del diseño multitenant informó que su programa de notificaciones configurables sigue en diseño. En la [campana documentada](../../../ArquitecturaBaseMutitenant/docs/features/notificaciones.md) ya calcula pendientes por fuente y guarda lecturas por cuenta. En esta base se evaluó su aporte sobre la arquitectura de una instalación.

| Tema | Adaptación de la propuesta |
| --- | --- |
| Hecho, obligación y entrega | Distinguir la tarea del módulo, el aviso que corresponde y la evidencia por canal. Una lectura personal no decide la tarea. Un recibo de transporte no prueba lectura. |
| Audiencia | Separar permiso de configurar, permiso de ver el caso y permiso de actuar. Probar reingreso, revocación y doble pertenencia con cuentas de una instalación. Mantener el alcance del registro sin modelar ámbitos de plataforma o tenant. |
| Asistente | Reutilizar revisión humana y el mismo editor. Recalcular el alcance si cambia la audiencia. La primera propuesta sólo prepara borradores. Disparar reglas desde chat requiere una decisión específica. |
| Calendario y mensajería | Se corrigió la referencia anterior al transporte. Aplicar [ADR 0049](../decisions/0049-cero-consultas-de-descubrimiento-en-reposo.md) y [ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md). Un trabajo periódico que busca vencidos incumple reposo incluso si no encuentra filas. |
| Pruebas | Adoptar trazabilidad entre corte, recorrido, estímulo y resultado. La cantidad de vistas y las etapas responden a esta base. No se da por ejecutada aquí ninguna prueba de la otra variante. |

## Evidencia de la primera galería del 15/12

Se ejecutó el [control de tableros](../../harnesses/notifications/README.md) con Node 24.14.0, sobre el visor local del 15/12. Datos ficticios. No se invocaron proveedores.

| Control | Resultado |
| --- | --- |
| Matriz | 58 casos únicos, siete cortes, referencias a 40 tableros. Todos los resultados funcionales quedan por demostrar. |
| Visor | Dos pruebas correctas con el archivo presente. Se contrastaron índice, dimensiones declaradas de 120 imágenes, destinos, límites de las zonas y pasos con flechas en 1440, 390 y 320 px. |
| Control negativo | Al quitar en una copia la transición NOT-18 a NOT-19 en 390 px, falló AV-33 en ese ancho. Se volvió a verificar el original. |
| Sin visor | Un control correcto y otro omitido explícitamente. La matriz se puede revisar sin archivos privados. |
| Instrucciones | Pasaron los cinco controles de la clase [InstructionChainSizeTests](../../tests/ArquitecturaBase.ArchitectureTests/InstructionChainSizeTests.cs) con la compilación local existente. |

## Auditoría de los 40 diseños originales y primera tanda para elegir

La revisión **e05397f4e5** conserva los números 01 a 40 y suma 25 escenas. El [inventario del front](../../../ArquitecturaBaseFront/docs/design/notificaciones.md) agrupa los 65 estados en 14 pantallas y explicita qué se decide en cada una. La tanda cruza varios cortes para revisar el recorrido completo. La primera entrega de producto sigue acotada a Mis avisos.

**21 ajustados** tienen un cambio o una variante correctiva. **8 para conservar** se mantienen como propuesta. **11 para revisar** requieren otra decisión o una variante adicional. En los tres grupos la aprobación sigue pendiente.

| NOT · Tablero original | Resultado | Hallazgo y tratamiento en la tanda |
| --- | --- | --- |
| 01 · Campana | Ajustado | La campana no debe marcar lecturas. Se separaron la vista inicial de dos pendientes y la ampliada de tres novedades. En celular abre el listado. |
| 02 · Mis avisos | Ajustado | El diseño mezclaba la primera entrega con recordatorios y preferencias. La variante inicial muestra sólo lectura y estado. La ampliada mantiene acciones posteriores. |
| 03 · Por qué recibí este aviso | Ajustado | El primer detalle adelantaba una escalada y acciones personales. Se agregó el detalle inicial y se separaron lectura, decisión y revocación. |
| 04 · Posponer | Revisar | Posponer actúa sobre la cuenta. Verificar la zona que se usa al viajar y cómo se informa que venció el aviso mientras se elegía la hora. |
| 05 · Recordatorio personal | Ajustado | Faltaba la zona del recordatorio. Se sumó la de Buenos Aires y se ajustaron los campos táctiles. Crear y editar comparten la frecuencia. |
| 06 · Preferencias personales | Revisar | Se muestran silencio nocturno y correo sin verificar. Falta elegir qué temas admiten silencio y qué ocurre con una entrega obligatoria. |
| 07 · Avisar al equipo | Ajustado | La prueba usaba el mismo rol de origen. Ahora se ve Supervisión con tres elegibles y la variante sin destinatarios elimina la acción de envío. |
| 08 · Reglas de notificación | Ajustado | Se incorporó el acceso a la política de correo. El listado conserva catálogo, agenda e historial. En teléfono la creación sigue en el botón flotante. |
| 09 · Catálogo de hechos | Revisar | El catálogo diferencia hechos con y sin regla. Queda por definir la ficha de un hecho y su retorno al editor del módulo propietario. |
| 10 · Condiciones y plazo | Ajustado | El plazo verificaba sólo la apertura. La condición al vencer ahora exige que la solicitud siga pendiente y con prioridad alta. |
| 11 · Destinatarios y mensaje | Revisar | Se explicita el envío independiente por canal. Falta la variante de reemplazo con falla definitiva y la advertencia por reglas que se superponen. |
| 12 · Probar sin enviar | Ajustado | El celular omitía la exclusión explícita. Se agregaron conteos, caso sin audiencia y nueva simulación tras cambiar el alcance. |
| 13 · Confirmar activación | Ajustado | La confirmación anticipaba correo a todo el rol. La nueva redacción condiciona la entrega a prioridad, estado, permisos y preferencias. |
| 14 · Agenda | Revisar | La agenda distingue fecha prevista de resultado. Revisar presentación de la zona en el listado cuando la cuenta y la regla difieren. |
| 15 · Historial de envíos | Ajustado | La fila fallida llevaba directo al diálogo. Se agregó el detalle previo con causa y destinataria. La fila incierta lleva a investigación. |
| 16 · Diagnóstico por persona | Ajustado | El detalle permite ir a conciliación. La variante restringida conserva cantidades autorizadas sin mostrar nombres ni acción de reenvío. |
| 17 · Pausar una regla | Ajustado | “Frenar” no distinguía suspensión de cancelación. La confirmación cancela sólo lo que aún puede detenerse y aclara qué pasa al reanudar. |
| 18 · Pedir una regla en el chat | Conservar | La solicitud entra por el chat actual. La respuesta ofrece revisar la propuesta y no dice que la regla esté activa. |
| 19 · Revisión de la propuesta | Ajustado | Se sumó un rol ambiguo que exige volver a elegir y un alcance modificado que exige otra prueba. El asistente no confirma. |
| 20 · Comparar revisiones | Revisar | Se comparan espera y canales. Antes de implementar falta representar restaurar como revisión nueva y el impacto sobre pasos en curso. |
| 21 · Carga inicial | Ajustado | Se retiraron acciones posteriores de la carga inicial. Verificar con datos reales que una actualización preserve filas sólo mientras sigan autorizadas. |
| 22 · Bandeja vacía | Ajustado | El vacío inicial quedó sin marca de novedades ni acciones de etapas futuras. Se distingue del estado sin coincidencias. |
| 23 · Sin coincidencias | Conservar | El chip visible permite explicar el vacío y limpiar filtros. Al volver se recupera la lista inicial. |
| 24 · Error de lectura | Ajustado | Se acortó el mensaje de conexión. La superficie conserva la recuperación y el aviso inferior informa la causa. |
| 25 · Espera antes del reintento | Conservar | Reintentar queda apagado con la espera informada. Probar el vencimiento sin sondeo cuando exista la integración. |
| 26 · Sin permiso | Conservar | Se usa la pantalla compartida de falta de permiso. El acceso denegado no muestra reglas ni cantidades. |
| 27 · Validación en el campo | Ajustado | La espera de cero marca el campo y mantiene las demás condiciones. En móvil se aumentó el alto del campo. |
| 28 · Otra persona guardó cambios | Ajustado | Faltaba confirmar el descarte del borrador ante una revisión ajena. Se agregó la decisión con alternativa para conservarlo. |
| 29 · Acciones de un aviso | Ajustado | Se retiró «Dejar de seguir» de la aprobación obligatoria. Se accede a preferencias sin desactivar la tarea. Revisar el alto del menú compartido. |
| 30 · Resumen semanal | Revisar | El resumen semanal omite los vacíos. Falta mostrar la próxima serie completa y el efecto de un período atrasado. |
| 31 · Cuando falta una carga | Revisar | La pantalla distingue tolerancia y sincronización. Falta diseñar el diagnóstico de fuente atrasada con la última fecha válida. |
| 32 · Reintentar una falla | Conservar | Sólo se confirma el reintento de una falla comprobada para una persona. No ofrece envío masivo ni incluye la incertidumbre. |
| 33 · Acciones de una regla | Conservar | Las acciones secundarias quedan agrupadas en el menú. Revisar foco y tamaño efectivo del menú compartido en celular. |
| 34 · Si se resuelve antes | Conservar | La aprobación anterior al plazo cancela el aviso de Supervisión. El resultado identifica el horario y permite volver al caso abierto. |
| 35 · Elegir cuándo avisar | Revisar | El selector usa la pieza común. La opción de umbral todavía no tiene un editor diseñado y no debería presentarse como operativa. |
| 36 · Qué va a pasar | Ajustado | La ficha incluye zona y condición completa. Se agregó el caso cancelado con los tres hitos de actividad. |
| 37 · Antes de una fecha | Revisar | La fecha relativa muestra el recálculo. Falta comparar fecha anterior, nueva y cancelación si se elimina el vencimiento. |
| 38 · Salir con cambios | Conservar | El diálogo permite seguir editando sin perder los valores o volver al listado descartando. Verificar foco de retorno al implementar. |
| 39 · Agrupar avisos | Revisar | La agrupación separa conversación y destinatario. Falta una simulación con dos conversaciones y respuesta humana en una sola. |
| 40 · Duplicar como borrador | Ajustado | Se presenta la copia como borrador y se ajustó el encuadre del diálogo al alto del teléfono. No arrastra entregas ni historial. |

### Verificación de la tanda

- Se generaron 195 capturas de diseño con datos ficticios. En 1440, 390 y 320 px el ancho del documento coincide con el solicitado. No se detectó desborde horizontal en los títulos, botones, etiquetas, campos y diálogos medidos. Una caja visual pequeña requiere comprobar el área táctil efectiva. El visor marca los controles a revisar en celular.
- Se contrastaron 680 zonas con los límites de la imagen y el destino. Se verificó la continuidad de nueve recorridos en los tres anchos, incluidos chat a propuesta y simulación, pausa, cambio de alcance, conciliación y reintento. Se comprobó que el detalle revocado omite el identificador del caso y la entrega incierta omite el reintento.
- En una sesión aislada del visor se probaron la observación obligatoria al pedir cambios, la independencia entre anchos, la recarga, la exportación y la recuperación desde JSON. El seguimiento distingue las 42 vistas principales de las 153 alternativas. El PDF tiene índice y 65 páginas comparativas. Se verificaron los destinos de sus 645 enlaces internos.
- Estos controles corresponden al material local de revisión. El arnés de la galería del 15/12 sigue comprobando esa versión. Ninguno acredita los 58 casos de producto, la autorización efectiva, la entrega de mensajes ni la accesibilidad de una aplicación en uso.

## Pendientes que impiden presentar el diseño como terminado

- **Antes de elegir C8.1.** Revisar 42, 41 y 57 con sus variantes de lectura, acceso y fuente parcial. Registrar la elección por ancho y repetir la lista de chequeo. Sigue pendiente incorporar la tanda al lienzo original y comprobarla allí cuando haya cuota disponible.
- **Antes de la primera regla.** Resolver la proyección de Supervisión y validar las propuestas de ausencia de audiencia (52), alcance modificado (54 y 65) y pausa (17). No presentar conteos de filas privadas a quien no puede diagnosticarlas.
- **Antes del primer correo.** Probar con la cola real y un proveedor controlado la correlación, el último punto cancelable, la caída antes y después del envío, la evidencia de aceptación y la conciliación. La política de retención de resultados debe sobrevivir a la purga de contenido.
- **Antes de cerrar cada corte.** Crear la prueba de producto en rojo y conservar el resultado por caso. La ejecución actual no compila ni valida la aplicación ni mide su reposo.

## Controles reutilizables cuando se implemente

- [Avisos en vivo del backend](../../tests/ArquitecturaBase.Api.IntegrationTests/LiveNotices/LiveNoticesEndpointsTests.cs) y [cliente del front](../../../ArquitecturaBaseFront/src/shared/api/liveNotices.test.ts) para AV-16. Agregar el efecto sobre cuenta, bandeja y contador.
- [Publicación transaccional](../../tests/ArquitecturaBase.Api.IntegrationTests/Messaging/MessageOutboxTests.cs), [recibos](../../tests/ArquitecturaBase.Api.IntegrationTests/Messaging/DispatchReceiptTests.cs) y [entrega de correo](../../tests/ArquitecturaBase.Api.IntegrationTests/Emails/EmailDeliveryRabbitTests.cs) para AV-03, AV-32 y AV-38 a AV-45. Acreditar el efecto de negocio además del transporte.
- [Control estático](../../tests/ArquitecturaBase.ArchitectureTests/BackgroundPollingTests.cs), [calendario pasivo](../../tests/ArquitecturaBase.Api.IntegrationTests/Jobs/PassiveHangfireTests.cs) y [medición estricta](../guides/mensajeria-rabbitmq.md#medir-en-reposo) para AV-04 y AV-49. La medición SQL no cubre Redis, broker ni proveedores externos.
- [Calificación del asistente](../../harnesses/assistant-qualification/README.md) para AV-33 a AV-37. Los casos nuevos requieren evidencia propia en ambos idiomas. No habilitar perfiles por una simulación.
