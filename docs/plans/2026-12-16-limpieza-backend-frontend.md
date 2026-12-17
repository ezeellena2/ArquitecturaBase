# Plan de limpieza de ArquitecturaBase y ArquitecturaBaseFront

16/12/2026 · Propuesta pendiente de ejecución · [Auditoría y evidencia de Q01 a Q14](../reviews/2026-12-16-calidad-backend-frontend.md)

**Orden recomendado.** Empezar por Soporte y WhatsApp. Son dos intervenciones independientes para proteger el historial y corregir el contador. Resolver la portabilidad del SQL antes de usar el verde de arquitectura como referencia. Después, medir las lecturas y abordar la limpieza local. El plan termina con la deuda ya identificada de avisos en vivo y los refactors que sigan justificados.

No se implementó ningún corte. Las claves Q identifican hallazgos de este informe. Al ejecutar, asociar cada corte al ticket que corresponda y usar un commit chico por ticket o corte, en español. Conservar los cambios de otras sesiones.

## Etapa 0 · Fijar una referencia repetible

- [ ] Registrar los dos commits, su estado local y la versión de .NET y Node. Revalidar con la mensajería que haya quedado integrada. Revisar sólo los cambios desde los commits auditados en los archivos que afectan cada hallazgo. No bloquear Q01 o Q02 por una migración independiente.
- [ ] Usar una copia aislada con índice Git disponible para los controles que llaman a `git ls-files`. Registrar los finales de línea de la migración antes de compilar. Separar fallas del entorno de defectos de producto.
- [ ] Guardar en la evidencia del corte el caso inicial, su prueba y los resultados finales. Para una corrección de lógica, reproducir el defecto primero. Para una refactorización pura, caracterizar previamente el comportamiento vigente.

**Salida.** Cada hallazgo sigue vigente, ya fue resuelto con una referencia verificable o requiere medición. Identificar trabajos ya cubiertos por otros planes antes de abrir cambios.

## Etapa 1 · Tres correcciones independientes

| Corte | Cambio mínimo | Prueba que decide el cierre | Esfuerzo |
| --- | --- | --- | --- |
| 1A · Q01 · Soporte | Distinguir una lectura de comentarios completa de una página sin progreso. Usar el resultado incierto existente en los dos consumidores. | Con total 1 y página vacía, o 100 de 101 y luego vacío, conservar el historial, no afirmar ausencia del marcador y no repetir el comentario. Con total 0 y vacío, aceptar el vacío. Probar dos páginas válidas, error HTTP y eliminación real. Verificar sincronización y reintento con el doble de Jira. | Mediano |
| 1B · Q02 · WhatsApp | Iniciar el contador con el plazo recibido y detenerlo al vencer. Mantener el control de la próxima lectura y el cambio de contacto. | Tras 60 s inactivo, un 429 de 30 s muestra 30 inicialmente. Al vencer marca cero y queda estable otros 5 s sin renders del reloj ni GET. Consulta manual habilitada al vencer. Repetir con 1 s, segundo 429, pestaña oculta y desmontaje. | Chico |
| 1C · Q10 · Migraciones | Hacer estable el SQL de `AddScheduledJobPolicies` con LF y CRLF. Examinar la convención existente antes de intervenir la migración. | `MigrationSqlPortabilityTests` pasa en las dos extracciones. Comparar el SQL normalizado y verificar la transformación de una política previa no predeterminada con PostgreSQL. No generar una segunda modificación de datos por un cambio de terminación de línea. | Chico |

**Salida.** Las pruebas quedan en los proyectos correspondientes y demuestran el fallo si se retira cada corrección. Verificar que un resultado incierto no produzca datos parciales, un aviso de éxito ni un segundo efecto externo.

## Etapa 2 · Reducir trabajo repetido con mediciones

Medir cada caso primero. Capturar los comandos SQL de la operación con datos de prueba propios. Distinguir consultas de datos, locks y llamadas externas. El tiempo local de una sola corrida no alcanza para justificar un cambio de contrato.

| Corte | Antes y después | Condición de aceptación |
| --- | --- | --- |
| 2A · Q03 · Retención de IA | Comparar 1, 10 y 100 dueños, con repetidos, algunos borrados y otros inactivos. Mantener las reservas y locks de la purga. | Una consulta de existencia por lote no vacío, o la misma información en una consulta ya necesaria. Igual conjunto de turnos cancelados, conversaciones y avisos. Mantener la prueba que cuenta herramientas. |
| 2B · Q04 · Documentos de WhatsApp | Medir cada recorrido con 0, 1 y el máximo permitido. Cargar metadatos de un contacto en bloque por paso. | Las consultas de metadatos dejan de crecer por archivo. Preservar orden, aislamiento, caducidad, archivos faltantes y verificación de integridad. Las comprobaciones del almacenamiento siguen por archivo. |
| 2C · Q05 · Catálogos | Comparar varias preguntas del mismo catálogo con filtros y grupos distintos, varias fuentes y una inactiva. | Una lectura de cabecera por catálogo distinto como máximo dentro del pedido. Mismas opciones, orden, idioma, límites, grupos y visibilidad. Medir la variante con muchas fuentes antes de decidir otra optimización. |
| 2D · Q06 · Soporte | Después de 1A, comparar 0, 1, 100 y 1.000 comentarios sintéticos repetidos, editados, nuevos y retirados. | Una indexación y un recorrido del conjunto. Mismas entidades seguidas, novedades, eliminaciones válidas y estados de cierre. Ningún recorte silencioso del historial. |

**Salida.** Adjuntar cantidad de consultas por tipo y equivalencia del resultado a cada corte. Si queda un techo funcional muy bajo y la mejora es irrelevante, documentar la medición y conservar el código simple. Evaluar paginar el detalle de Soporte sólo si el volumen medido lo requiere, separado de la sincronización.

## Etapa 3 · Limpiezas acotadas y orden estable

- [ ] **3A · Q07.** Centralizar el patrón de búsqueda en MCP y Bases externas. Integración con PostgreSQL para espacios, mayúsculas, barra inversa, porcentaje y guion bajo, con el mismo orden y paginado.
- [ ] **3B · Q08.** Reusar `useEntryColumns` en la carga de Formularios. Probar panel, ancho de 320 px, una, dos y tres columnas de preguntas, cambio del contenedor sin cambio de ventana, desconexión del observador y foco. Revisar escenas existentes sin cambiar el diseño.
- [ ] **3C · Q09.** Compartir la mezcla de mensajes sólo en Soporte. Probar unirse, confirmar y responder, sin duplicados ni pérdida de borrador. Verificar que sólo la confirmación ajuste su propio estado.
- [ ] **3D · Q14.** Desempatar en SQL las secuencias y los PDF de ARCA. Sembrar más claves empatadas que el lote, repetir selección y verificar orden, elegibilidad y avance al liberar una reserva.

**Salida.** Resultados observables iguales para casos válidos. Sin dependencias entre features ni cambios de DTO por conveniencia de implementación.

## Etapa 4 · Retirar piezas sin consumidor comprobado

- [ ] **4A · Q11 backend.** Verificar uno por uno los cuatro métodos del informe con referencias semánticas, inyección, reflexión, serialización, pruebas y consumidores conocidos. Empezar por adaptadores internos. Separar cualquier API pública que requiera decisión de compatibilidad.
- [ ] **4B · Q11 frontend.** Revisar `useResponseCount`, el prefijo de Perfil y la utilidad visual de grabación. Para los 34 tipos del anexo, revisar símbolos y reexportaciones. Eliminar por área sólo lo efectivamente prescindible. Preservar validadores, exportaciones de contrato y ejemplos consumidos por tests.
- [ ] Mantener los componentes de catálogo documentados y los dobles usados. Si un test cubre sólo un helper que se retira, trasladar primero la garantía al recorrido productivo.

**Salida.** Registro breve por candidato con su resolución y motivo. Ninguna ruta ni esquema eliminado por una búsqueda textual. TypeScript y contratos afectados en verde. No fijar una cuota de líneas eliminadas.

## Etapa 5 · Simplificar donde cambie el comportamiento con frecuencia

- [ ] **5A · Q12.** Empezar por los cambios ya motivados en Soporte y WhatsApp. Separar una operación por vez. En IA web, probar el ciclo del adjunto, cancelación y respuesta tardía antes de separarlo del envío.
- [ ] **5B · Q12.** En usuarios, roles, perfil y verificación, conservar los borradores tras 409 y fallas de red. En Formularios, preservar el foco al volver de un error de publicación. En navegación, probar ramas, permisos y foco. Intervenir sólo los recorridos con costo de cambio demostrado.
- [ ] **5C · Q13.** Continuar el [ADR 0043](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) en su seguimiento existente. Antes de quitar una consulta periódica, comprobar aviso, reconexión, resincronización y actualización ante eventos perdidos. Pasar de 11 archivos transitorios a cero por cortes LV2–LV5. Respetar excepciones técnicas del transporte.
- [ ] Repetir el análisis de arranques duplicados sobre la mensajería integrada. Descartar los resultados que pertenezcan a archivos retirados. No inventar una abstracción compartida para mecanismos diferentes.

**Salida.** Cerrar por responsabilidad demostrable. Una reducción de líneas por sí sola no acredita una mejora.

## Reversión

Separar las correcciones de comportamiento de las simplificaciones. Si una revisión de consultas cambia los resultados, volver al lector anterior y conservar la prueba que detectó la diferencia. Ante una regresión de UI, revertir el corte del componente conservando el contrato. Para Q01, si la recuperación sigue sin poder confirmar el efecto, mantener el estado incierto y revisar el marcador antes de volver a enviar. Para Q10, volver a comparar el SQL efectivo de ambos entornos sin correr una migración inversa sobre datos reales. El despliegue, las migraciones y la reversión operativa quedan fuera de este plan de limpieza.

## Verificación y cierre

En cada corte aplicar la [guía de validación](../guides/validar-un-cambio.md). Durante la implementación, build y tests rápidos del área. En el cierre de la tarea, backend sin advertencias, unitarios y arquitectura completos, integración de lo tocado. En front, TypeScript, lint, tests relacionados y escenas afectadas con revisión de capturas. Si se interviene UI compartida, arnés o configuración, aplicar las suites adicionales indicadas por la guía. Usar el [carril](../../harnesses/carril/README.md) con otras sesiones activas.

La corrida diaria completa confirma lo integrado. Si algo falla, repetir lo que falló y conservar el alcance pendiente. Si se levantó Aspire, cerrarlo con `aspire stop`. Revisar el diff de cada corte y conservar los cambios ajenos. Al terminar, consolidar decisiones permanentes en sus fuentes y retirar este plan según la [auditoría documental](../guides/auditar-documentacion.md).
