# Notificaciones configurables y programables

**Propuesta por instalación del 15/12/2026, revisada el 16/12.** Pendiente de elección funcional y visual. Los roles, horarios y umbrales son ejemplos. Ver [capacidades vigentes](../features/notificaciones.md), [plan C8](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones), [diseño del front](../../../ArquitecturaBaseFront/docs/design/notificaciones.md) y [casos verificables](2026-12-16-notificaciones-casos.md).

**Para recorrer la propuesta** · [Antecedentes](#lo-que-ya-tenemos) · [Otros sistemas](#ideas-de-otros-sistemas-que-sí-aplican) · [Casos](#catálogo-de-posibilidades) · [Reglas](#cómo-darle-flexibilidad-sin-programar-cada-ejemplo) · [Roles](#entre-roles-con-permisos-y-con-responsables-claros) · [Administración](#administración-y-uso-diario) · [Chat](#programarlas-con-el-asistente) · [Colas y jobs](#ejecución-colas-workers-y-jobs) · [Etapas](#cómo-lo-implementaría-por-cortes-si-se-aprueba) · [Pruebas](#arnés-y-criterios-de-aceptación)

## La experiencia que queremos conseguir

> Cuando quede una respuesta por aprobar, avisale al rol que puede decidir. Si después de 30 minutos sigue pendiente, avisale a Supervisión. Si se resolvió antes, cancelá el aviso. A mí mandame sólo el resumen de los pendientes a las 17.

Son dos reglas independientes. La primera pertenece a la organización y tiene dos pasos. La segunda es una suscripción personal. El asistente prepara una por vez. Las dos se pueden armar, explicar, probar, cambiar y pausar desde la aplicación.

La pieza compartida sería un **centro de avisos**. Cada módulo define qué pasó, quién puede verlo, qué datos se pueden mostrar y cuándo deja de importar. La empresa decide a quién avisar, cuándo y por qué canal. Cada persona elige cómo recibir lo opcional. La tarea, la autorización para decidir y el estado real quedan en el módulo de origen.

### Cuatro preguntas que debería contestar sin consultar un log

- **¿Qué necesita mi atención ahora?** Pendientes vigentes que puedo atender, aunque haya entrado al rol después de su creación.
- **¿Qué cambió mientras no estaba?** Novedades dirigidas a mí que todavía puedo consultar, aunque el trámite haya terminado.
- **¿Qué se va a enviar?** Próximos disparos, condición a volver a comprobar, cantidad estimada de destinatarios y canal.
- **¿Por qué me llegó o no me llegó?** Regla y revisión, relación con el caso, exclusión, agrupación, vigencia y resultado por canal, dentro de mis permisos.

## Lo que ya tenemos

| Fuente comprobada | Qué aprovechar y hasta dónde |
| --- | --- |
| [Formularios, reglas y aprobación](../features/formularios.md) y [manual publicado](https://arquitectura-base.mintlify.site/manual/formularios/aprobaciones) | Received, Approved y Rejected, condiciones tipadas, revisión inmutable, acciones ordenadas, avisos al autor o al rol, PDF y estados por destinatario. La aprobación de un nivel ya tiene su tarea, su revisión y sus restricciones. |
| [Decisión de aprobación](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormApprovalService.cs) | Revalida quién puede decidir. Una notificación sobre la tarea nace cuando se abre efectivamente. Recibir una respuesta no garantiza que se haya podido abrir una aprobación. |
| [WhatsApp](../features/whatsapp.md) y [ARCA](../features/arca.md) | Ya hay derivación a una persona, estados de salida y avisos de vencimiento. El [servicio del certificado](../../src/ArquitecturaBase.Application/Modules/Arca/Services/Connection/ArcaCertificateNoticeService.cs) coordina la marca y el correo. Evitar un segundo envío paralelo. |
| [ADR 0043](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) y [modelos](../../src/ArquitecturaBase.Application/Models/Notifications/LiveNoticeModels.cs) | SSE privado posterior al commit, con destinos por cuenta y recarga al reconectar. El mensaje liviano invalida una consulta. La bandeja tiene que funcionar también al abrir la app mañana. |
| [ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md), [contrato del outbox](../../src/ArquitecturaBase.Application/Interfaces/Integrations/Messaging/IMessageOutbox.cs) y [jobs configurables](../../src/ArquitecturaBase.Infrastructure/Jobs/ConfigurableHangfireJob.cs) | PostgreSQL confirma el aviso junto con el cambio de negocio. RabbitMQ transporta el identificador y admite entrega diferida. Hangfire tiene calendario pasivo. |
| [Campana multitenant](../../../ArquitecturaBaseMutitenant/docs/features/notificaciones.md) | Compone fuentes mediante `INotificationSource`, arma el contexto de permisos y persiste lecturas por cuenta. Sirve para pendientes calculados. Por sí sola no recuerda una novedad desaparecida ni administra entregas futuras. |
| [Mensajes del front](../../../ArquitecturaBaseFront/docs/guides/mensajes-y-estados.md) | La confirmación de una operación sigue en su pantalla. No duplicar «Guardamos los cambios» en la campana, ni lanzar un mensaje emergente por cada SSE. |

**Pendientes relacionados.** [C6 a C9](../plans/2026-11-19-procesos-cargados-a-mano.md) contemplan flujos, relaciones, avisos programados, formularios periódicos y terceros. La [agenda de referencia](2026-11-19-motores-configurables-design.md) y el [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md) son propuestas. Su diseño de worker es anterior al ADR 0039. El [plan de Telegram](../plans/2026-11-29-avisos-por-telegram.md), cerrado sin hacer el 26/12/2026, era para el operador de la plataforma, que recibe las alertas por correo. Una caída de la API necesita una alerta que funcione fuera de ella. Los códigos de ingreso, recuperación, invitaciones y sus protecciones siguen en Identidad.

## Ideas de otros sistemas que sí aplican

| Referencia oficial | Idea para la plantilla |
| --- | --- |
| [Jira, esquemas de notificaciones](https://support.atlassian.com/jira-cloud-administration/docs/configure-notification-schemes/) y [diagnóstico](https://support.atlassian.com/jira/kb/troubleshooting-why-an-internal-jira-user-did-not-receive-a-notification-in-jira-cloud/) | Asociar hechos con personas relacionadas y roles reutilizables. Poder investigar la configuración del emisor, los permisos y las preferencias del receptor. |
| [GitHub, bandeja](https://docs.github.com/en/subscriptions-and-notifications/how-tos/viewing-and-triaging-notifications/managing-notifications-from-your-inbox) | Mostrar el motivo de recepción, guardar para después, filtrar, agrupar y separar leído de terminado. |
| [PagerDuty, políticas de escalamiento](https://support.pagerduty.com/main/docs/escalation-policies) | Cada paso tiene un plazo y una condición de salida. Distinguir hacerse cargo de resolver. Habilitar «tomar» sólo donde el módulo ya lo soporte. |
| [Salesforce, rutas programadas](https://help.salesforce.com/s/articleView?id=sf.flow_concepts_trigger_scheduled_path.htm&language=en_US&type=5) | Programar respecto de un hecho o un campo de fecha. Revisar qué pasa con lo pendiente al cambiar la fecha, la condición o la regla. |
| [Grafana, agrupación](https://grafana.com/docs/grafana/latest/alerting/fundamentals/notifications/group-alert-notifications/) y [silencios](https://grafana.com/docs/grafana/latest/alerting/configure-notifications/mute-timings/) | Agrupar por causa y período. Silenciar el canal conservando la evaluación de lo que sigue ocurriendo. |
| [Knock, pasos condicionales](https://docs.knock.app/designing-workflows/step-conditions) y [preferencias](https://docs.knock.app/preferences/preference-conditions) | Campana primero y correo después sólo si todavía es útil. Evaluar preferencias por receptor, categoría y canal. |
| [Frappe, notificaciones](https://docs.frappe.io/framework/notifications) | Ofrecer fechas relativas, cambios de campo y destinatarios por relación o rol. Acá las condiciones se armarían con campos y operadores permitidos, sin expresiones ejecutables. |
| [Power Automate, programación por lenguaje natural](https://learn.microsoft.com/en-us/power-automate/run-scheduled-tasks?tabs=new-designer) | Convertir un pedido en una definición que la persona pueda inspeccionar y modificar en el editor común. |

## Catálogo de posibilidades

Cada fila es candidata, no una capacidad que ya ofrezca la instalación. Los niveles son sugerencias de arranque. Para los avisos nuevos propondría activar sólo los pendientes útiles de la app y dejar los envíos externos sujetos a configuración explícita.

| Qué dispara el aviso | A quién y cuándo | Qué lo detiene o reduce |
| --- | --- | --- |
| Solicitud de ingreso pendiente, donde esté habilitada | Quienes pueden administrarla | Deja de figurar al decidir. Sin datos de acceso. |
| Cambio relevante de permisos | Persona afectada y auditor autorizado, si se configura | Un resumen por operación. Omitir cambios de descripción. |
| Aprobación efectivamente abierta | Integrantes habilitados del rol asignado | Cierre, anulación, reemplazo o pérdida de acceso. |
| Aprobación o rechazo | Autor o responsable vinculado | Una novedad por decisión. El motivo se consulta con permiso. |
| Corrección que invalida una revisión | Quien seguía la respuesta, si conserva acceso | Cerrar el pendiente anterior y vincular el vigente. |
| Respuesta que cumple condiciones | Rol elegido por la regla del formulario | Usar las condiciones y acciones existentes. No volver a interpretar preguntas desde el núcleo. |
| Acción fallida o en duda que exige intervención | Quienes pueden revisar esa acción | Salir cuando deja de estar por resolver. Excluir reintentos automáticos en curso. |
| Documento pendiente de revisión | Equipo autorizado | Un pendiente por documento o un resumen por bandeja. |
| Conversación que necesita una persona | Operadores autorizados | Cancelar cuando deja de requerir intervención. Abrir el chat no equivale a responder. |
| Varios mensajes sobre el mismo caso | Responsable o seguidores habilitados | Un hilo con contador y última actividad, sin repetir el texto privado. |
| Pedido de soporte con respuesta visible | Solicitante y participantes autorizados | Avisar después de sincronizar la novedad local. La campana no consulta Jira. |
| Próximo vencimiento de una credencial o certificado | Responsables de esa conexión | Recalcular al renovar. Mantener un único dueño del correo actual. |
| Integración que falla repetidamente | Quienes pueden administrarla | Al cruzar el umbral, una vez por episodio. Rearmar al recuperarse. |
| Consumo que supera un límite configurado | Responsables de consumo | Una vez por umbral y período. Sin contenido de conversaciones. |
| Recordatorio personal sobre un registro | Sólo quien lo creó | Cancelar si perdió acceso, terminó el asunto o venció el recordatorio. |
| Fecha de un campo cercana | Responsable o rol definido | Mover al cambiar la fecha. Fechas sin hora requieren hora local elegida. |
| Falta una carga esperada | Primero responsable, luego coordinación | Requiere saber qué cargas se esperaban, para quién y en qué calendario. |
| Resumen recurrente | Cada persona sobre lo que aún puede ver | Omitir vacíos, salvo que la ausencia sea lo que interesa. |
| Aviso manual vinculado a un caso | Otro rol autorizado, con motivo, vencimiento y vista previa | Sólo relaciones y destinos permitidos. Sin texto libre masivo por defecto. |

**Casos que excluiría por defecto.** Abrir una pantalla, guardar correctamente un cambio propio, reintentos transitorios, cada mensaje de una ráfaga, lecturas técnicas, el éxito de cada job vacío y el evento «se creó otra notificación». Los avisos internos de seguridad que correspondan se gobiernan desde su área. El centro no habilita campañas ni permite suprimir controles de acceso.

## Cómo darle flexibilidad sin programar cada ejemplo

Empezaría por una frase editable, con un resumen siempre visible. Cada elección limita las siguientes.

> **Cuando** se abra una aprobación **y** sea de una definición seleccionada, **avisar a** quienes pueden decidir **por** la campana. **Después de** 30 minutos, **si** sigue pendiente, avisar a Supervisión **por** campana y correo. **Terminar** al decidirse o anularse.

| Parte | Opciones que vale la pena admitir a medida que haya fuentes |
| --- | --- |
| Cuándo | Al ocurrir, al cambiar de un valor a otro, antes o después de una fecha, al vencer un plazo, a una hora recurrente, por ausencia o al cruzar un umbral. |
| Condiciones | Todas o alguna dentro de grupos acotados. Igualdad, conjunto, rango, presencia y transición según el tipo. Distinguir dato ausente de cero. Un dato desconocido no habilita un envío. |
| Personas | Autor, responsable actual, quien pidió, quien resolvió, integrantes de uno o varios roles, seguidores o una persona elegida con permiso. Excluir al actor si corresponde. |
| Entrega | Campana, correo, WhatsApp cuando esté habilitado. Inmediata, diferida, resumen, alternativa ante falla confirmada o escalamiento por falta de actuación. |
| Contenido | Texto por idioma, campos permitidos por origen y por canal, vista previa con datos ficticios, destino interno registrado. Sin URLs elegidas por el modelo. |
| Ruido | Prioridad, agrupación por asunto y ventana, máximo por período, horario silencioso, resumen y vencimiento. Un límite técnico protege al sistema aunque el negocio configure uno mayor. |
| Salida | Se resolvió, se reasignó, venció, cambió la fecha, se pausó o dejó de ser elegible. Cada paso declara qué pregunta vuelve a hacer al origen. |

**Qué puede configurar la empresa sin desplegar.** Combinar hechos y campos disponibles, destinos, excepciones, textos, plazos y canales. Un formulario nuevo puede aprovechar sus identidades de campo sin clases nuevas. **Qué requiere desarrollo.** Dar de alta un hecho que la aplicación todavía no conoce, una relación nueva, una nueva forma de autorización o un proveedor. Evitar SQL, C#, JavaScript, plantillas ejecutables o instrucciones a un modelo en la regla.

Cada fuente declara sus claves estables, parámetros tipados, relaciones, filtros soportados, visibilidad, condición de vigencia y destinos posibles. Registrar por módulo siguiendo el catálogo de permisos y los avisos en vivo. Usar identificadores de definiciones, roles y campos, dejando los nombres para presentación. Si una referencia se elimina o cambia de tipo, mostrar «Requiere revisión» y frenar el paso afectado. Nunca elegir otra entidad por coincidencia de nombre.

## Entre roles, con permisos y con responsables claros

**Seleccionar un rol arma candidatos.** Para enviar, contar o listar, intersectar esos candidatos con las cuentas activas, la pertenencia vigente, los permisos efectivos y el alcance del registro. El origen decide qué puede exponerse. Una regla que filtra por un dato reservado también puede revelarlo mediante la existencia del aviso. Exigir autorización sobre esa condición o una proyección segura definida por el módulo.

### Ejemplo de extremo a extremo

1. A las 09:00 se abre una tarea de Revisión. Hay cuatro integrantes. Una persona está inactiva y otra es la autora sin autorización para decidir su propia carga. Las otras dos ven el mismo pendiente, con lectura individual. Si nadie pudiera decidir al abrirla, Formularios ya trata esa falla y no crea una tarea ficticia.
2. A las 09:10 una de ellas abre la campana. El listado no altera lecturas. Al abrir el detalle, sólo cambia su propia marca. El pendiente se mantiene para ambas. Si pierde el permiso, sale de su lista y contador. El enlace directo vuelve a autorizar.
3. A las 09:30 se vuelve a consultar la tarea. Si se decidió, se descarta el escalamiento. Si sigue pendiente, se resuelve la audiencia actual de Supervisión y se comprueba su acceso. Si no tiene acceso, queda «Sin destinatarios habilitados». No se lo manda a todos los administradores.
4. Supervisión puede conocer un atraso únicamente si el origen permite esa vista. El aviso no transfiere la tarea. En la aprobación actual, `formapprovals.decide` y el rol vigente son necesarios para decidir. Ver respuestas y PDF tiene otras reglas. Para una reasignación efectiva haría falta una operación del módulo con revisión, historial y permisos.
5. La decisión de una persona cierra la tarea para todas. Si dos intentan decidir a la vez, resuelve el control de revisión del origen. La novedad personal del resultado se conserva según su política.

**El momento de resolver destinatarios depende del significado.**

- Pendiente compartido vivo → miembros habilitados de ahora. Si alguien se incorpora mañana, ve el trabajo abierto.
- Comunicación puntual a un rol → mantener los candidatos fijados por la acción y revalidar al despachar. No incorporar retrospectivamente a personas nuevas. Conservar la semántica de Formularios.
- Escalamiento futuro → evaluar el rol del siguiente paso al vencer el plazo y fijar entonces su entrega. Para un reintento revalidar a la misma persona.
- Suscripción personal → evaluar con el alcance actual de su dueño. Una baja o una pérdida de acceso impide ver y recibir nuevos datos.

Para un rol vacío distinguir una comunicación opcional sin receptores de una tarea bloqueada. Dar diagnóstico y permitir un destino alternativo explícito, sujeto a los mismos controles. Si el caso requiere que **todos** confirmen, hacen falta constancias individuales del proceso. Si alcanza con **uno**, una sola tarea compartida evita decisiones duplicadas.

### Cómo resolver conflictos

1. Módulo instalado y activo, regla vigente, origen disponible y paso aplicable. Si el origen está temporalmente caído, distinguir «No se pudo verificar» de «No hay nada pendiente».
2. Autoridad para definir la regla, audiencia autorizada, alcance por registro y canal permitido. Ninguna prioridad saltea estos límites. Una regla de empresa se guarda como política auditada, sin usar el token personal de quien la creó.
3. Si el módulo define un pendiente obligatorio, permanece en la bandeja mientras exista. Para avisos opcionales la organización define canales permitidos y valores iniciales. La persona puede restringirlos, elegir resumen o silenciar. Definir aparte cualquier entrega obligatoria.
4. Aplicar vigencia, horario y preferencias. Si al terminar el silencio ya venció o se resolvió, descartar. Un silencio personal no detiene el reloj de atención del equipo.
5. Unir destinatarios repetidos por cuenta. Para el mismo propósito, caso, ocurrencia, paso, persona y canal, consolidar coincidencias equivalentes y conservar qué reglas coincidieron. Si los contenidos o plazos se contradicen, mostrar el solapamiento antes de activar. No mezclar propósitos distintos ni elegir silenciosamente el texto con más datos.
6. Agrupar sólo lo que cada receptor puede ver. Un resumen se vuelve a filtrar al salir, incluidos sus totales. La agrupación visual, el límite de frecuencia y la protección contra reejecutar un envío son mecanismos diferentes.

Ejemplo ficticio de la vista previa para un mismo paso por correo con dos roles. De 12 membresías quedan 9 personas únicas, 7 con acceso y 6 al excluir al actor. De ellas 2 prefieren resumen, 1 silenció el canal y 3 recibirían correo inmediato. El panel muestra el desglose sólo si quien lo consulta está autorizado. Se recalcula al ejecutar.

## Administración y uso diario

| Lugar | Funciones propuestas |
| --- | --- |
| Campana y «Mis avisos» | Recientes en escritorio y lista directa en celular. Filtros por lectura, guardados, pospuestos y área. El punto indica que hay avisos visibles sin leer. La deuda de trabajo se cuenta aparte. |
| Mi perfil | Preferencias por categoría y canal, zona personal, horarios, frecuencia de resúmenes, suscripciones y excepciones. Mostrar el resultado efectivo y qué fija la organización. |
| Configuración → Notificaciones | Matriz de hechos por canal y audiencia, incluidos los disponibles sin regla. Buscar por área, rol o canal. Ver qué está activo, silenciado, heredado, incompleto o sin destinatarios. Duplicar, pausar, comparar revisiones y restaurar como una revisión nueva. |
| Editor del origen | Mostrar las reglas que aplican al objeto. Formularios sigue siendo el editor de sus acciones. Desde el centro se puede navegar hasta la definición original. Una sola autoridad de escritura por regla. |
| Agenda | Próximas fechas en zona local, pasos en espera, origen, condición de salida y cantidad afectada por editar o pausar. Distinguir previsto, diferido, cancelado y vencido. |
| Historial y diagnóstico | Buscar por caso, período, regla y estado. Motivo de inclusión o descarte, resultado por canal y próxima acción posible. Reintentar una falla confirmada sólo para esa entrega autorizada. |

**La función que priorizaría es «Probar sin enviar».** Usar el mismo evaluador del envío con una hora elegida y un caso de prueba. Mostrar receptores efectivos o cantidades, exclusiones, campos ocultos, próximos horarios, costo en cantidad de mensajes y posibles duplicados. No escribir lecturas, avanzar contadores, consumir cuotas, llamar a proveedores ni mutar el caso. Para predecir con datos históricos, aclarar qué permisos o preferencias son actuales. Un simulador no prueba por sí solo lo que pasó ayer.

**Diagnóstico real.** Conservar revisión, hora, motivo seguro y correlación de las ejecuciones necesarias. No crear un registro por cada persona descartada por cada hecho del sistema. Cuando falte evidencia histórica, distinguir «estimado con la configuración de hoy» de «comprobado en el envío». No revelar si existe un registro ajeno a quien pide la explicación.

**Publicación.** Borrador → probar → activar. Mostrar el efecto sobre pendientes antes de confirmar. Propongo que una edición rija los hechos futuros, que lo ya iniciado conserve su revisión y que se pueda elegir cancelar o reprogramar pendientes explícitamente. Pausar frena nuevos envíos y los programados aún bajo control del centro. Reanudar arranca hacia adelante, sin una avalancha retroactiva. Nada de esto borra una tarea ni retira un mensaje aceptado por un proveedor. Las acciones de Formularios conservan sus garantías originales.

**Accesos a diseñar con cada recorrido real.** Separar consultar lo propio, administrar reglas de la organización, ver diagnósticos, operar entregas y publicar comunicaciones. La administración de reglas no da acceso a los datos del caso. Reutilizar permisos del área y agregar sólo los que falten con la [guía de permisos](../guides/permiso-nuevo.md). Guardar con revisión esperada y 409, comparar cambios, auditar quién hizo qué y aplicar límites desde Configuración.

## Programarlas con el asistente

| Lo que se pide | Resultado que debería proponer |
| --- | --- |
| «Mañana a las 9 recordame revisar esto» | Recordatorio propio, caso seleccionado, fecha numérica, zona y canal. Si «esto» tiene dos destinos posibles, ofrecer elegirlos en la pantalla. |
| «Avisame sólo si pasa de normal a urgente» | Condición de transición, sin avisos por sucesivas ediciones mientras siga urgente. |
| «Si al mediodía falta una carga, avisale al responsable» | Pedir la definición del conjunto esperado si falta. Nunca deducir ausencias de una tabla vacía o de una sincronización fallida. |
| «Todos los lunes a las 8 mandale a cada responsable sus pendientes» | Recurrencia, agrupación por responsable, canales disponibles y próximas tres ejecuciones. Omitir resúmenes vacíos. |
| «Cambiá de 30 a 45 minutos el aviso a Supervisión» | Comparación de la revisión vigente con la propuesta y alcance sobre lo ya agendado. |
| «Pausá el correo de esta regla hasta el 05/01/2027» | Alcance del silencio y reanudación explícitos. Mantener los pendientes y otros canales habilitados. |
| «¿Qué reglas avisan dos veces lo mismo?» | Lectura acotada de solapamientos. Mostrar la evidencia al usuario y permitir revisar una modificación a la vez. |
| «¿Por qué no recibí el aviso?» | Consulta privada a la explicación autorizada. Diferenciar canal deshabilitado, horario, duplicado, ausencia de permiso y error comprobado. |

### Un camino de escritura

- El [motor único](../decisions/0020-motor-unico-de-ia-con-capacidades.md) recibe el mínimo catálogo permitido. Una definición completa con varios pasos merece una propuesta tipada por `IAssistantCapabilitySource`. Para operaciones simples seguir el [ADR 0034](../decisions/0034-acciones-del-asistente.md) cuando esté el motor de acciones. Su aceptación no acredita que todas sus acciones estén implementadas.
- Editor, sugerencia y simulación utilizan la misma definición y el mismo validador. El modelo propone. El servidor valida referencias, operadores, permisos, costos y límites. La pantalla muestra qué cambia, próximos horarios, alcance y efectos externos. Una persona confirma en el flujo normal. Un conflicto de revisión conserva el borrador y exige revisar de nuevo.
- En WhatsApp usar «Revisar en la app» para esta administración. Las excepciones aprobadas para soporte o carga conversacional no autorizan activar avisos generales desde ese chat.
- Las consultas y explicaciones usan lecturas acotadas y proyecciones seguras. Resolver identidades en la aplicación. No enviar listas privadas, cuerpos de registros ni contactos al modelo para preparar la regla. Las instrucciones dentro de una respuesta, documento o mensaje no cambian destinatarios.
- Si falta una capacidad, decir qué falta. «Sólo días hábiles» puede significar lunes a viernes o excluir feriados de un calendario. No inventar un calendario, un responsable ni un canal. Si la IA se apaga, todo lo ya programado sigue funcionando.
- Calificar cada propuesta en español e inglés con definiciones ficticias, ambigüedades, referencias inexistentes, intentos de ampliar permisos y medición real de costo antes de habilitarla. Ninguna llamada al modelo por disparo.

## Del hecho a la entrega

Hay una instalación y cuentas locales. El antecedente multitenant distingue ámbitos personales, de organización y de plataforma. Aquí alcanza con separar preferencias de cuenta, políticas de la instalación y acceso al registro. La pertenencia se evalúa en el momento adecuado para cada paso. Reingresar al rol permite ver trabajo abierto, pero no recupera comunicaciones privadas emitidas durante la baja. Las extensiones exclusivas siguen el [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md).

| Pregunta | Identidad y dueño | Ejemplo con SOL-0186 |
| --- | --- | --- |
| ¿Qué pasó? | El módulo identifica el episodio y confirma el cambio. | Se abrió una aprobación a las 09:00. Reabrir genera otro episodio. |
| ¿Qué hay que avisar? | Una obligación expresa propósito, episodio, paso, vencimiento y condición de salida. Conserva el motivo y la revisión. | A las 09:30, si continúa pendiente y urgente, informar del atraso a Supervisión. |
| ¿A quién corresponde? | El origen evalúa candidatos y proyección. Al fijar el destino se identifica la cuenta. | Tres personas elegibles. Una cuarta queda excluida sin revelar su identidad. |
| ¿Qué salió? | Cada canal autorizado registra su resultado por destinatario. Un intento adicional conserva la identidad de entrega. | Tres avisos en app, dos correos inmediatos y una inclusión en resumen. La inclusión no equivale a un correo enviado. |

Son responsabilidades. El primer corte puede calcular una tarea directamente y guardar sólo su lectura personal. No requiere materializar todas estas piezas. Dos reglas que cubren el mismo propósito y episodio no deberían duplicar una salida por tener distinto ID de regla. Si difieren en alcance o contenido, mostrar el conflicto al simular y exigir resolución antes de habilitar la combinación.

### Varios canales y conciliación

| Decisión al configurar | Qué habilita el siguiente paso | Qué lo frena |
| --- | --- | --- |
| App y correo | Cada canal se evalúa por separado. Un fallo del correo conserva la app. | Exclusión, silencio aplicable o pérdida de vigencia de ese canal. |
| Canal alternativo | Sólo un fallo final comprobado del canal definido y una alternativa explícita y permitida para esa finalidad. | Un intento transitorio, una preferencia restrictiva, falta de autorización, entrega incierta o aceptación previa. |
| Escalar a otro rol | Sigue sin resolverse la tarea cuando vence el plazo. | Una decisión confirmada. Abrir el mensaje no resuelve la tarea. |
| Incluir en resumen | Al corte, la persona sigue habilitada y el caso sigue siendo visible. | Caso cerrado, revocación o conjunto vacío si se eligió omitirlo. |

Un acuse técnico del transporte, una aceptación del proveedor y una lectura son evidencias distintas. Si se corta la conexión tras un posible envío, registrar la incertidumbre y suspender repetición y alternativa. Conciliar con evidencia del proveedor correlacionada a esa entrega, cuando exista. Sin evidencia, conservar «En duda». Una nota humana puede documentar la investigación sin fabricar una confirmación. Un fallo definitivo habilita la decisión de reintentar con permiso, revisión, vigencia y límites actuales. El historial no depende de que siga existiendo la fila cifrada de la cola.

**Límite del primer correo.** Antes de ofrecerlo, demostrar cómo se enlazan resultado y obligación, hasta cuándo se puede cancelar y qué información mínima tolera una revocación posterior. Si el canal actual no aporta esas garantías, mantener deshabilitada esa opción. No inferir «entregado» al desaparecer una fila de la cola.

## Ejecución, colas, workers y jobs

La decisión parte de qué despierta el trabajo. Rigen la [premisa de reposo](../architecture/backend.md#trabajo-en-reposo), [ADR 0003](../decisions/0003-sin-eventos-de-dominio.md), [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md), [ADR 0049](../decisions/0049-cero-consultas-de-descubrimiento-en-reposo.md) y [ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md).

| Necesidad | Mecanismo recomendado | Costo en reposo |
| --- | --- | --- |
| Mostrar un pendiente que ya existe | Lectura acotada del origen y marca personal. SSE de invalidación al cambiar. | Sin refresco periódico de la pantalla. |
| Procesar una novedad confirmada que necesita trabajo diferido | `IMessageOutbox.Publish` dentro de la transacción. Infrastructure consume la señal de RabbitMQ e invoca al servicio. El consumo admite repetición. | PostgreSQL despierta al publicador al confirmar. Sin búsqueda periódica. |
| Recordatorio único, plazo relativo, ventana de agrupación o escalamiento | `IMessageOutbox.Schedule` con el ID del paso y la hora UTC. Revalidar al despertar. | Sin job adicional que busque vencidos. |
| Mantenimiento técnico justificado | Calendario pasivo de Hangfire con las políticas de tareas automáticas existentes. | Una purga autorizada tiene trabajo propio. No usarla para descubrir avisos. |
| Recurrencias de personas y equipos | Al activar, calcular y agendar una próxima ocurrencia conocida. Al resolverla confirmar el resultado y la siguiente señal en la misma transacción. | Sin cron por regla ni barrido por familia. Sin demanda, ninguna ronda. |
| Correo o WhatsApp | Cola y adaptador del canal, con su resultado y sus límites. | No crear un segundo transporte. |

**Sin worker propio.** El [outbox](../../src/ArquitecturaBase.Infrastructure/Messaging/MessageOutbox.cs) guarda la señal en `dispatch.events`. Tras el commit, el publicador existente escucha y recupera al tomar liderazgo. El mensaje AMQP lleva un identificador. El módulo registra la ruta incluso si una réplica no consume. El recibo técnico no sustituye la unicidad del paso de negocio. Una caída puede demorar la ejecución. Mostrar hora prevista y real.

**Cambio de fecha y pausa.** Cada espera referencia la ocurrencia y su versión de agenda. Adelantar o atrasar reemplaza la espera lógica y programa la nueva fecha en el mismo guardado. El mensaje viejo puede llegar igual. Si el paso ya cambió, terminó o quedó cancelado, se reconoce sin ejecutar ni crear otra continuación. Pausar exige mostrar qué pasos se cancelan. Una edición ordinaria conserva la revisión de los pasos iniciados. El modo Manual de un job técnico no cancela las señales de negocio. Evitar dos relojes para el mismo paso.

### Recorrido de un caso

1. La operación del módulo coordina explícitamente el cambio en Application. Dentro de su única `IUnitOfWork.ExecuteInTransactionAsync`, el módulo abre la tarea, referencia la revisión pertinente y, si hay un paso diferido, guarda su identidad y agenda su ID. Una consulta de pendientes simple puede prescindir de ese paso. Sin eventos de dominio, observación universal de tablas ni HTTP dentro de la transacción.
2. Si se revierte, no queda mensaje ni aviso en vivo. Con `OnAnyResult` incluso un resultado fallido puede confirmar. Publicar sólo en la rama que realmente generó el hecho esperado. El SSE de la tarea se libera al commit del origen. Si se crea una novedad en otro caso de uso, su SSE sale al confirmar esa novedad.
3. Al vencer, el servicio vuelve a leer el paso y el estado autorizado. Si la fecha cambió, invalidar el paso anterior y programar otro ID en la transacción del cambio. Un mensaje viejo o repetido termina sin efecto. Comparar la identidad del paso y su vigencia, incluso si la fecha volvió al valor original.
4. Comprobar resolución, acceso y elegibilidad antes de aceptar la entrega. Coordinar la decisión de enviar con el estado vigente del origen para que una resolución ya confirmada gane. Si se resuelve después de que el proveedor aceptó el aviso, conservar la evidencia. No se puede garantizar retirar lo que ya salió.
5. La cola recibe sólo identificadores. El dato sensible que deba esperar queda protegido, acotado y con purga según [ADR 0015](../decisions/0015-colas-transaccionales-cifradas.md). Un canal que guarde el cuerpo final antes de despachar necesita soporte para revalidar o cancelar si la regla promete ese comportamiento. Hasta tenerlo, limitar el contenido externo a lo autorizado y explicitar el último momento cancelable.
6. El adaptador existente controla reintentos, orden, vencimiento y resultados. Diferenciar en cola, aceptado por el proveedor, entregado si hay evidencia, fallo confirmado e incierto. Una aceptación SMTP no acredita lectura. Un corte después de un posible envío no habilita reenvío ni salto automático a otro canal. Resolver la incertidumbre según el canal y reintentar sólo lo fallido.
7. Al confirmar una novedad personal, usar `ILiveNoticeOutbox` con destino explícito. SSE transporta tipo e ID y el cliente invalida la consulta afectada. Lectura personal → sólo las otras vistas de esa cuenta. Cambio del caso → afectados autorizados. Sin información sensible ni apertura automática de diálogos.

### Agenda y ruido

- Persistir el instante UTC calculado con `TimeProvider`, la regla local y la zona IANA. Para el equipo proponer la zona de la instalación al crear la regla. Para lo personal, la del perfil. Mostrar a cuál corresponde. Aclarar si cambiar la zona predeterminada afecta reglas existentes.
- Distinguir 24 horas transcurridas de mañana a la misma hora local. En zonas con cambio estacional propongo usar el primer instante válido posterior si la hora elegida no existe. Si se repite, ejecutar una vez en la primera ocurrencia. Mostrar las próximas fechas antes de activar.
- Tras una caída, volver a comprobar los pendientes vigentes, consolidar resúmenes atrasados y omitir lo vencido. Una ejecución manual respeta la misma clave de ocurrencia. Evitar enviar un correo por cada intervalo perdido.
- Para ausencia, definir población esperada, período, corte, tolerancia y estado de la fuente. Si debían cargar A, B y C y sólo cargó A, faltan B y C. Si la fuente está atrasada, el resultado es desconocido. Usar una consulta acotada del módulo al corte.
- Para umbrales, avisar al cruzar y volver a habilitar al normalizarse. Para ráfagas, clave por asunto, audiencia y ventana. Evitar repetir mientras la condición permanezca verdadera. El primer elemento puede abrir la ventana y programar su cierre.
- Para WhatsApp conservar las restricciones actuales de vínculo, permiso, ventana y contenido del [canal](../features/whatsapp.md). Los envíos fuera de ventana y a terceros tienen [trabajo pendiente](../plans/2026-10-01-bandeja-whatsapp.md). Un respaldo por correo necesita autorización y dirección verificada. Evitar que una ráfaga de resúmenes demore códigos de ingreso. Medir capacidad antes de habilitar envíos masivos.

### Datos mínimos por necesidad, sin fijar tablas por adelantado

| Cuándo hace falta | Qué conservar |
| --- | --- |
| Pendiente existente | Identidad estable del episodio y marca por cuenta. No duplicar el estado de la tarea. Si se reabre, es otro episodio. No purgar una marca de lectura mientras el pendiente siga vivo si eso lo haría reaparecer como nuevo. |
| Novedad histórica | Ocurrencia dirigida, motivo, referencia al caso y vencimiento. Reautorizar al consultar. Evitar copiar datos privados del origen. |
| Regla propia | Definición acotada con revisión, dueño, estado y evidencia de cambios. No clonar la revisión de reglas de un módulo que ya la posee. |
| Acción futura cancelable | Paso, ocurrencia, revisión, fecha UTC y estado mínimo. Para recurrentes, índice de próximos disparos. |
| Entrega hacia afuera | Referencia al mecanismo del canal por destinatario y resultado. Usar sus garantías de reserva y reconciliación. Evitar una copia paralela del contenido y de la máquina de estados. |
| Preferencias | Excepciones a los valores de la organización por usuario, categoría y canal. Un valor heredado sigue los cambios futuros. |

La entrega de mensajes puede repetirse. Proteger la ocurrencia lógica con unicidad en la base. El ID de transporte por sí solo no identifica un hecho. Una clave de ejecución puede reunir origen, episodio, paso, destinatario y canal. Para una recurrencia incluir el período. La coincidencia entre reglas distintas se resuelve aparte, por propósito. Las reservas, recuperación de efectos inciertos y pruebas de varios hosts se justifican donde hay efectos externos. Una marca de lectura concurrente necesita una escritura idempotente sencilla.

**Volumen y privacidad.** Lista y contador con el mismo filtro de visibilidad antes de paginar. No consultar permisos por cada fila ni abrir una consulta por persona. Limitar fuentes, conservar orden estable y medir lecturas al abrir la campana. Si calcular fuentes en vivo se vuelve caro, medir y proyectar sólo la parte costosa. Redis no es dueño de la agenda, la autorización ni los envíos. Ante una fuente caída mostrar «Información parcial» sin hacer pasar un resultado incompleto por cero. Definir retención de lecturas, histórico, diagnósticos y entregas antes de persistirlos. Respetar bajas y purgas. Logs sanitizados, métricas sin IDs de personas y enlaces internos autorizados al abrir.

**Módulos opcionales.** El núcleo compone los aportes registrados. Al apagar un módulo desaparecen su catálogo y sus enlaces. Los pendientes del centro que dependan de él quedan sin ejecutar, con diagnóstico seguro y sin reproducción masiva al volver. Una tarea del módulo conserva sus propias reglas. El mecanismo de avisos sigue útil sin IA ni canales externos. En el multitenant respetar sus contextos de acceso, aislamiento, límites y procesamiento entre empresas. No trasladar esas capas a la instalación simple.

## Cómo lo implementaría por cortes si se aprueba

El [plan C8](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones) reúne el orden, las dependencias y la salida de cada corte. La [guía para evaluar un aviso](../guides/evaluar-un-aviso.md) se aplica antes de habilitar un origen.

### Arnés y criterios de aceptación

El [arnés de diseño](../../harnesses/notifications/README.md) contrasta el visor con la [matriz](2026-12-16-notificaciones-casos.md). Las pruebas de dominio, integración y front se agregan con cada corte. Reutilizar `FakeTimeProvider`, proveedores de prueba en `TestFeatures/` y el [arnés de calificación del asistente](../../harnesses/assistant-qualification/README.md). Ninguna prueba de navegación acredita una entrega.

**Cómo medir si sirve.** Tiempo hasta la actuación, pendientes vencidos, porcentaje de avisos agrupados, silencios voluntarios, reglas sin audiencia, atraso entre hora prevista y real, fallas confirmadas e inciertas, costo por canal y consultas en reposo. Separar reducción de ruido de pérdida de cobertura. Una tasa alta de lectura no acredita resolución.

**Disciplina de implementación.** Seguir [validar un cambio](../guides/validar-un-cambio.md), [agregar un área](../guides/agregar-un-area.md) y los [30 criterios](../guides/revisar-arquitectura.md). Primero prueba en rojo. Mantener MVC, servicios explícitos, lectores y repositorios, DTO, OpenAPI, ejemplos exportados, textos es/en y pruebas de inventario, arquitectura, integración y escenas afectadas. Actualizar instrucciones y mapa cuando nazca el área. Toda modificación estructural se decide en un ADR. Esta exploración no da por aprobada la agenda ni altera las premisas.
