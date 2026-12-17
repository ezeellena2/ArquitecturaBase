# Evaluar un aviso antes de desarrollarlo

Guía de diseño de [C8](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones). Sirve tanto para decidir qué omitir como para preparar una regla. El inventario de capacidades implementadas está en [Avisos existentes](../features/notificaciones.md).

## Preparar una ficha por propósito

1. **Decisión.** ¿Qué necesita saber o hacer alguien? Si sólo confirma su propia operación, aplicar el mensaje de la pantalla. Si sólo debe actualizar una lista, evaluar SSE. Si ya hay un aviso del origen, identificar su dueño antes de proponer otro.
2. **Hecho verificable.** Nombrar el cambio confirmado, la clave estable del episodio, la fecha del hecho y qué lo cierra. Identificar el caso de uso que lo guarda y la rama de error que no lo debe producir. Una ausencia requiere población esperada, corte, tolerancia y fuente al día.
3. **Destinatarios.** Documentar candidatos, momento de resolución, exclusiones, permiso por acción, alcance por registro y datos mínimos. Verificar por separado la posibilidad de conocer la condición, recibir el texto, abrir el destino y actuar. Identificar qué se informa si nadie es elegible.
4. **Canal y finalidad.** Especificar obligatorio u opcional, valor heredado, silencio, vencimiento, capacidad, contenido y alternativa admisible. Aclarar cuándo deja de poder cancelarse, quién acredita la aceptación y cómo se investiga la incertidumbre.
5. **Tiempo.** Indicar fecha local, zona, próxima ocurrencia, política de atraso y señal que la despierta. Cambiar una fecha invalida la espera anterior. Comprobar que el último cierre no deja consultas de descubrimiento. Ver [medición de reposo](mensajeria-rabbitmq.md#medir-en-reposo).
6. **Administración.** Mostrar una simulación con incluidos, excluidos y causas visibles. Registrar qué cambia con la revisión, qué ocurre con los pasos en curso y qué puede proponer el asistente. Volver a validar al confirmar y ejecutar.

## Ejemplo de evaluación

| Pregunta | Aprobación urgente sin resolver |
| --- | --- |
| ¿Qué se omite? | El guardado exitoso del autor y el alta que no llegó a abrir tarea. No repetir por cada modificación posterior. |
| ¿Qué pertenece al módulo? | La tarea compartida, la autorización para decidir, la revisión y la decisión. Ver [Formularios](../features/formularios-borde-http.md). |
| ¿Qué decide la regla? | Avisar del atraso sólo si sigue urgente y abierta al vencer el plazo. En la simulación de 30 minutos, resolver a las 09:18 impide el aviso de las 09:30. |
| ¿Cómo se explica? | «Recibís este aviso porque integrás el equipo de Revisión». Para Supervisión se usa otro motivo y sólo datos autorizados. Si el destinatario no puede ver el caso, se excluye. |
| ¿Qué comprobar primero? | [AV-02 a AV-09 y AV-18 a AV-20](../specs/2026-12-16-notificaciones-casos.md). Agregar AV-39 a AV-45 antes del primer correo real. |

## Evidencia para revisar

En la revisión anotar origen y revisión elegidos, instante y zona, disparador del ensayo, número de casos evaluados, destinos previstos, salidas observadas, omisiones y motivo. Separar previsión de constatación. Usar datos ficticios y evidencia mínima sin contenido privado ni identificadores de contacto. Si falta una condición exigible, dejar la opción en diseño o inhabilitada, con su dependencia visible.

Cerrar el corte con la [rutina del repositorio](validar-un-cambio.md). Reutilizar los controles de [mensajería](mensajeria-rabbitmq.md), [permisos](permiso-nuevo.md) y [calificación del asistente](../../harnesses/assistant-qualification/README.md) sólo en el ámbito que prueban.
