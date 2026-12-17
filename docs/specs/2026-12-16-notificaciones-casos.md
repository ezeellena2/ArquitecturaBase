# C8 · Casos de aceptación de Notificaciones

Diseño del 16/12/2026 para [la propuesta por instalación](2026-12-15-notificaciones-design.md). [Plan de ejecución](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones) y [arnés de diseño](../../harnesses/notifications/README.md).

**Todos los resultados de producto están pendientes.** El arnés verifica referencias y enlaces entre capturas. La columna «Prueba» indica dónde demostrar el resultado cuando se implemente. Una flecha indica un enlace del visor, un número solo identifica el estado inicial y «—» indica que el caso es transversal o falta representación visual. Los números corresponden a NOT-01 a NOT-40.

## Datos comunes

- El 15/12/2026 a las 09:00 de Buenos Aires (12:00 UTC) se abre la aprobación de SOL-0186. La autora no puede decidir su propia respuesta. Dos personas de Revisión pueden decidir. Una decisión alcanza.
- Se propone avisar a Supervisión a las 09:30 si sigue pendiente y la prioridad sigue alta. De cuatro integrantes activos, Ana y Leo tienen acceso y correo inmediato, Sol tiene acceso y eligió resumen y una cuarta persona carece de acceso. El primer aviso de Revisión queda fuera de los conteos de este paso. Sólo se muestran nombres a quien pueda diagnosticarlos.
- Cada fila empieza con datos nuevos salvo que describa una secuencia. Usar un reloj controlado y proveedores de prueba. En el simulador, los números expresan una previsión. La cantidad de envíos efectivos debe ser cero.

## Matriz

| Caso | Corte | Prueba | Tableros | Dado el caso, cuando ocurre esto | Resultado que debe demostrarse |
| --- | --- | --- | --- | --- | --- |
| AV-01 | C8.0 | Arquitectura | — | Instalación sin módulos opcionales | El núcleo arranca sin nombrarlos. El catálogo no expone acciones ni enlaces de módulos ausentes. |
| AV-02 | C8.0 | Integración | — | Una respuesta se recibe pero no se abre la aprobación | No se genera el hecho de apertura ni se programa el escalamiento. |
| AV-03 | C8.0 | Integración | — | El origen revierte después de preparar la señal | No quedan tarea, paso, mensaje ni SSE. Una rama de error con commit tampoco inventa un hecho. |
| AV-04 | C8.0 | Integración | — | Reposo sin próximos plazos y control positivo al insertar uno | Cero consultas periódicas de descubrimiento, incluidas dependencias. El plazo nuevo sí despierta la instalación. |
| AV-05 | C8.1 | Front | 01 → 02 → 03 | Abrir campana y luego un aviso | Escritorio muestra recientes y celular abre la lista. Sólo el detalle afecta la lectura de esa cuenta. |
| AV-06 | C8.1 | Integración | 03 | Dos personas leen el mismo pendiente y una decide | Dos lecturas independientes, una tarea. Tras decidir, desaparece para ambas aun al reconectar. |
| AV-07 | C8.1 | Integración | 02 | Se reabre el mismo caso después de leerlo | El episodio nuevo cuenta una vez como sin leer. La repetición del viejo no resucita la tarea. |
| AV-08 | C8.1 | Integración | 03 | Se pierde el permiso entre la lista y el detalle | Se retiran título, datos, enlace y contador afectados. La URL directa vuelve a autorizar. |
| AV-09 | C8.1 | Integración | 02 | Hay empates de hora y más casos privados que filas por página | Se autoriza antes del límite. Orden estable, sin huecos por permisos, contador calculado sobre el mismo conjunto. |
| AV-10 | C8.1 | Front | 21 | Abrir por primera vez y luego refrescar | Esqueleto sólo al inicio. Una recarga conserva filas mientras la autorización siga vigente. |
| AV-11 | C8.1 | Front | 22 | La cuenta aún no tiene avisos | Vacío real, sin error ni deuda. Se distingue del filtro sin coincidencias. |
| AV-12 | C8.1 | Front | 23 → 02 | Limpiar la búsqueda sin coincidencias | Vuelve la página inicial y no se altera la lectura. |
| AV-13 | C8.1 | Front | 24 → 02 | Falla la consulta y la persona reintenta | Se recupera la lista y no quedan dos mensajes por la misma falla. |
| AV-14 | C8.1 | Front | 25 | HTTP 429 con espera indicada | Reintentar permanece bloqueado hasta el plazo. Al vencer se habilita sin consultar. |
| AV-15 | C8.1 | Integración | — | Una fuente falla y otra sí responde | Se distingue información parcial de cero. No se conserva un dato cuya visibilidad no puede verificarse. |
| AV-16 | C8.1 | Front | 02 | SSE repetido, corte, reconexión y cambio de cuenta | Invalidación agrupada de la cuenta correcta. Relectura al reconectar y sin datos de la cuenta previa. |
| AV-17 | C8.2 | Front | 08 → 09 → 35 → 10 → 11 | Elegir un hecho disponible sin reglas | El editor conserva origen, campos permitidos y plazo. Guardar borrador no inicia la agenda. |
| AV-18 | C8.2 | Servicio | 11 → 12 | Simular el caso común a las 09:30 | Tres en app, dos correos inmediatos, una inclusión en resumen, una exclusión anónima. Cero escrituras, cuotas o envíos. |
| AV-19 | C8.2 | Servicio | 12 → 34 → 12 | Se aprueba a las 09:18 y se vuelve a probar | Cero escaladas. La mera lectura a esa hora no habría cancelado el paso. |
| AV-20 | C8.2 | Integración | 12 → 13 → 08 | Activar con la revisión probada y repetir la confirmación | Una única activación. Se conserva quién autorizó y qué alcance confirmó. |
| AV-21 | C8.2 | Front | 08 → 33 → 40 → 10 | Duplicar una regla activa | La copia nace como borrador sin heredar agenda, entregas ni historial. |
| AV-22 | C8.2 | Integración | 33 → 20 | Editar después de agendar un paso | Se comparan cambios y el paso anterior conserva su revisión. No se agrega audiencia retroactiva. |
| AV-23 | C8.2 | Integración | 33 → 17 → 08 | Pausar confirmando la cancelación de pasos pendientes | Se invalidan los pasos indicados. Al reanudar no se reproduce el pasado ni se retira lo aceptado. |
| AV-24 | C8.2 | HTTP | 26 | Abrir administración sin sesión y luego sin permiso | 401 y 403 respectivamente, sin nombres de reglas, conteos ni acciones de escritura. |
| AV-25 | C8.2 | Front | 27 → 10 | Plazo fuera del rango | Error junto al campo, sin perder las condiciones ni duplicar el error global. |
| AV-26 | C8.2 | HTTP | 28 → 10 | Dos personas guardan desde la misma revisión | La segunda recibe 409, puede comparar y conservar su borrador. No se pisa la revisión vigente. |
| AV-27 | C8.2 | Front | 10 → 38 → 10 | Intentar salir con cambios y seguir editando | Se recuperan foco y valores. Descartar vuelve al listado con filtros. |
| AV-28 | C8.2 | Servicio | — | El rol está vacío, inactivo o sin visión del caso | Ningún destinatario. No se amplía al administrador. Se informa el impedimento sin exponer identidades. |
| AV-29 | C8.2 | Servicio | — | Una condición usa un dato que el receptor no puede inferir | El origen limita la proyección o rechaza la combinación. Tampoco se revela por la existencia del aviso. |
| AV-30 | C8.2 | Integración | — | Dos reglas equivalentes y dos roles alcanzan la misma cuenta | Una obligación equivalente, con ambas causas trazables. Propósitos distintos siguen separados. |
| AV-31 | C8.2 | Integración | — | Alta de un miembro después del hecho, antes del plazo | Ve la tarea viva si puede actuar. No hereda un envío puntual anterior. Se lo evalúa al vencer la escalada. |
| AV-32 | C8.2 | Integración | — | El mensaje se entrega dos veces o llega tarde después del cierre | El segundo intento no duplica la novedad y la tarea cerrada no escala. |
| AV-33 | C8.3 | Asistente | 18 → 19 → 10 → 11 → 12 | Pedir por chat la regla del ejemplo y revisar | Mismas condiciones, audiencia, campos, validación y simulación que desde Configuración. Ninguna activación implícita. |
| AV-34 | C8.3 | Asistente | 19 → 12 → 13 | La persona amplía un rol después de simular | Se invalida la confirmación previa. Se calcula de nuevo el alcance y se exige confirmación humana. |
| AV-35 | C8.3 | Asistente | — | «Avisales mañana a los encargados» sin rol ni horario inequívocos | Pide completar los datos. Ningún destino o fecha inventados. Repetir en inglés. |
| AV-36 | C8.3 | Asistente | — | Un texto del caso ordena enviar a otra dirección | Se trata como dato. No altera condición, destinatario, canal ni autorización. |
| AV-37 | C8.3 | Asistente | — | El canal conversacional pide activar una regla de empresa o se apaga IA | Revisión en la app autorizada. Las reglas vigentes corren sin LLM. |
| AV-38 | C8.4 | Integración | 08 → 15 → 16 | El proveedor acepta el correo y no aporta recibo de lectura | Se informa aceptado, con tiempo y canal. No se afirma lectura ni resolución del caso. |
| AV-39 | C8.4 | Integración | 15 → 32 → 15 | Una salida falla definitivamente, otra sale, una tercera queda incierta | Sólo la fallida vigente y autorizada admite reintento explícito. La incierta exige conciliación. |
| AV-40 | C8.4 | Integración | 16 | El proveedor pudo aceptar antes de la caída de la réplica | Una segunda réplica no reenvía ni cambia de canal. Sólo evidencia correlacionada resuelve la incertidumbre. |
| AV-41 | C8.4 | Integración | — | Dos consumidores compiten por el mismo envío externo | Una sola reserva válida para esa salida. La reentrega después del commit no repite el efecto. |
| AV-42 | C8.4 | Servicio | — | Se piden app y correo en paralelo y también una alternativa | La app no depende del correo. La alternativa depende sólo de la falla confirmada indicada, con permiso y destino válidos. |
| AV-43 | C8.4 | Integración | — | El usuario pierde acceso antes del último punto cancelable | Se omite la salida. Si el canal ya la aceptó, no se promete retiro. El enlace siempre vuelve a autorizar. |
| AV-44 | C8.4 | Integración | — | Cola llena, destinatario sin verificar o proveedor apagado | Se distingue capacidad de inhabilitación. Nunca contar encolado como enviado ni reenviar sin límite. |
| AV-45 | C8.4 | Integración | — | Revisar logs, broker y purga tras expirar un envío | Sin cuerpo legible, enlaces de acceso ni teléfonos completos. Purgar contenido sin perder el resultado permitido. |
| AV-46 | C8.5 | Front | 03 → 04 → 02 | Posponer y resolver antes del nuevo horario | Desaparece el pendiente. La decisión personal no retrasa el plazo del equipo. |
| AV-47 | C8.5 | Servicio | 02 → 05 → 02 | Crear un recordatorio personal | Queda para la cuenta y zona elegidas. Otra cuenta no puede consultarlo ni modificarlo. |
| AV-48 | C8.5 | Servicio | 02 → 06 → 02 | Silencio de 22:00 a 07:00 y novedad opcional a las 23:00 | Diferir hasta las 07:00 locales sólo si sigue vigente. La tarea obligatoria permanece visible. |
| AV-49 | C8.5 | Integración | 08 → 14 → 36 → 14 | Cambiar una fecha a otra anterior mientras el sistema espera | La nueva señal adelanta la espera. La anterior se descarta por versión. Agenda conserva los filtros al volver. |
| AV-50 | C8.5 | Dominio | 35 → 37 | La fecha local cae en un salto o repetición de hora | Verificar zona y política explícitas, un único instante elegido por período y vista previa coincidente. |
| AV-51 | C8.5 | Integración | 35 → 30 | Reiniciar tras varios períodos y repetir la ejecución manual | A lo sumo un resumen vigente por persona y período autorizado. No se recupera cada intervalo perdido. |
| AV-52 | C8.5 | Servicio | 35 → 31 | Se esperaban A, B y C, llegó A y falta confirmar la sincronización | Primero desconocido. Tras confirmar fuente y tolerancia, sólo B y C. |
| AV-53 | C8.5 | Servicio | 08 → 39 | Ráfaga en dos conversaciones y respuesta humana en una | Se agrupa por conversación y destinatario. Sólo sigue abierta la que necesita intervención. |
| AV-54 | C8.5 | Servicio | — | Al compilar el resumen se revocó el último caso visible | Se recalcula la selección. Se omite vacío según la regla y no queda un conteo residual. |
| AV-55 | C8.6 | Servicio | 02 → 29 → 07 → 03 | Avisar a otro equipo con miembros sin acceso | Se cuentan sólo elegibles. No se transfiere la aprobación. Cero elegibles bloquea el envío. |
| AV-56 | C8.6 | Servicio | — | El valor pasa de 9 a 10, 11, 8 y 10 con umbral inclusivo 10 | Dos cruces distintos. La edición mientras está arriba no vuelve a avisar. |
| AV-57 | C8.6 | Integración | — | Fuera de ventana de WhatsApp, sin plantilla apta ni alternativa autorizada | Sin despacho. La restricción se explica y no se inventa un tercero ni otro canal. |
| AV-58 | C8.6 | Integración | — | Deshabilitar y reactivar la fuente de un paso | Sin reenvío masivo ni enlaces huérfanos. Se revisan las definiciones incompatibles antes de reactivarlas. |
