# Cómo montar el ecosistema de trabajo de la agencia

[Índice](README.md) · [Circuito funcional](03-functional-workflows.md) · [Propuesta para presentar](10-client-proposal.pdf)

La agencia trabaja todos los días en WhatsApp, ArquitecturaBase, Trello y Canva. ArquitecturaBase conserva el pedido, el plan y la ejecución del bot. Trello muestra el trabajo y ofrece una columna para iniciarlo. Canva conserva los diseños editables. GitHub guarda las herramientas y plantillas que el equipo reutiliza. Claude Code es el puesto de trabajo de quienes mejoran esas herramientas o necesitan una intervención creativa asistida.

## Qué ya tenemos en ArquitecturaBase

Revisión estática del backend en `c183b14c` y del front en `80a5eb67`, el 09/12/2026.

| Capacidad | Qué hace el código actual | Aplicación a la agencia |
| --- | --- | --- |
| WhatsApp y asistente | El webhook persiste la conversación. El asistente maneja contexto, puede seleccionar un formulario publicado entre candidatos autorizados y proponer valores de los datos que la persona expresó. Si hay más de una opción plausible, puede pedir una aclaración. | Configurar el formulario «Solicitud de contenido», el caso del asistente y los usuarios/contactos habilitados. Volver a probar el circuito con un pedido de agencia que combine texto y audio. [Webhook](../../src/ArquitecturaBase.Api/Modules/WhatsApp/Controllers/WhatsAppWebhookController.cs) · [Capacidades del asistente](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Channels/BusinessFormAssistantCapabilitySource.cs). |
| Formulario publicado y respuesta | El cliente puede confirmar el Flow prellenado. `WhatsAppFlowReplyService` entrega esa respuesta a `IStructuredRecordSink`, que usa `BusinessFormRecordRecorder`. También existe la carga por un operador. Para documentos legibles hay extracción y «Pasar al formulario» por un revisor bajo sus permisos. | Las tres entradas pueden usar la misma definición. Conservar la autoría y el vínculo con los mensajes o el documento. La propuesta del asistente contiene valores sugeridos. La respuesta guardada resulta de una captura válida. [Captura del Flow](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowReplyService.cs) · [Carga interna](../../src/ArquitecturaBase.Api/Modules/BusinessForms/Controllers/FormEntriesController.cs) · [Captura desde documento](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormReceivedDocumentRecordService.cs). |
| Reglas, aprobación y cola | Una respuesta puede disparar reglas configuradas. BusinessForms tiene aprobación por rol, continuidad luego de la decisión, avisos, PDF y acciones de documento. Las acciones durables usan Wolverine y un worker. | Reusar la aprobación del **pedido** y el mecanismo de eventos de negocio. Conectar el formulario elegido con la planificación al capturar o aprobar según política. Agregar ese disparador acotado, dado que el catálogo actual de acciones tiene tipos explícitos. [Acciones disponibles](../../src/ArquitecturaBase.Domain/Modules/BusinessForms/FormActionKinds.cs) · [Aprobación](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormApprovalService.cs) · [Procesador](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormActionProcessor.cs). |
| Planificador de IA y agentes de código | El bot de desarrollo del repositorio ya tiene Jira → GitHub Actions: un ticket asignado pasa por «Para planificar», se revisa el plan, y «En curso» habilita un agente que trabaja sobre el repo y abre PR. Existe además un cliente Jira de Helpdesk orientado a soporte. | Reutilizar el patrón de una transición autorizada y un resultado revisable. El planificador editorial necesita su propio contrato y destinos. El cliente Jira sirve como referencia para un adaptador de producción si la agencia prefiere Jira. [Bot de desarrollo](../guides/bot-de-desarrollo.md) · [Acción de planificar](../../.github/workflows/bot-planificar.yml) · [Acción de programar](../../.github/workflows/bot-programar.yml) · [Cliente Jira de soporte](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs). |

El corte nuevo es **planificación editorial y producción**: paquete y marca por cliente, plan versionado, tarjetas del plan y su disparo, recetas creativas, revisión de versiones y entrega. Aprovecha la capa de modelos existente, incluido el adaptador Anthropic. [Reutilización de IA](04-ai-agents-and-skills.md#reutilización-de-la-ia-de-la-plantilla).

## 1. Entrada del pedido y planificación

Crear **una definición publicada** de «Solicitud de contenido» para el piloto. Campos sugeridos: marca, objetivo, fecha, servicio o formatos, promoción, restricciones y adjuntos. Derivar organización y cliente de la vinculación autorizada. Usar selección explícita de marca si hay varias. Agregar formularios separados cuando un tipo de pedido tenga datos o decisiones genuinamente distintos.

La selección y el prellenado existentes exigen un destinatario activo y permiso de crear respuestas. En el piloto, dar de alta y vincular a los contactos habilitados. Para un número nuevo o una vinculación ambigua, atención identifica al cliente y puede cargar desde la app con su propio permiso. Ampliar la captura a contactos sin cuenta requiere una decisión sobre identidad y permisos.

1. **Pedido guiado.** El operador o el asistente envía el Flow existente al contacto habilitado. La persona completa y confirma. BusinessForms guarda su respuesta.
2. **Pedido escrito o por audio.** La IA aprovecha el flujo existente de selección y prellenado. Cuando faltan datos, deja pendientes, pregunta o envía el Flow. En el piloto, cliente u operador confirma. La carga de operador sirve cuando la persona pide atención por chat y prefiere que la agencia registre el pedido.
3. **Pedido con documento.** Usar el circuito existente de documentos para extraer, revisar y pasar al formulario cuando el tipo y los permisos lo permiten. Mantener referencia al archivo original.
4. **Pedido listo.** Una señal durable entrega el id de la respuesta confirmada a un servicio de planificación. Si el formulario exige aprobación, despertar el planificador al aprobarla. Dedupe por respuesta y revisión. Una corrección vincula la revisión posterior con el mismo pedido.
5. **Propuesta automática.** Una ejecución de modelo en ArquitecturaBase recibe la respuesta, la marca, paquete y saldo del mes, fechas y plan vigente. Devuelve un calendario editable, entregables, briefs y advertencias. .NET valida cupos y fechas. El coordinador ajusta o aprueba. Esa decisión crea o actualiza **una tarjeta por pieza**, ligada a la revisión del plan. Para autonomía posterior, habilitar aprobación de casos simples mediante una regla explícita.

Si más adelante se quiere guardar un pedido completo directamente desde el chat, agregar un **caso de uso autorizado de captura**, con destinatario resuelto, origen, revisión y validación de BusinessForms. La capacidad `forms.propose-registration` se mantiene como propuesta. Antes del guardado automático se evalúan campos requeridos, evidencia de cada valor, duplicados y permiso del contacto. Un dato ambiguo queda en borrador o se deriva. Los formularios guardan los valores del pedido. El módulo editorial guarda su vínculo, estado y versiones de planificación.

## 2. Qué hace mover la tarjeta

Usar **Trello como tablero editorial del piloto**, porque es el que ya conoce la agencia. Si el cliente opera con Jira, se configura un adaptador para ese tablero bajo el mismo contrato de trabajo. Dar de alta un solo tablero por flujo y mapear sus listas por id. Una tarjeta tiene id interno de pieza, brief breve, formato, fecha, responsable y link al detalle de la plataforma.

| Lista | Qué hace el equipo | Qué hace la plataforma |
| --- | --- | --- |
| **Planificado** | Revisa fechas y ordena prioridades. | La tarjeta queda ligada a un plan aprobado. |
| **Listo para producir** | El coordinador mueve la tarjeta cuando quiere arrancar. | El webhook valida firma, origen, actor vinculado y tarjeta. Relee la lista y verifica revisión, cliente, permisos y presupuesto. Registra una ejecución idempotente y encola su id. |
| **En producción** | Puede ver el avance y acceder a la pieza. | El bot reclama el trabajo, aplica la receta y reporta estado. La plataforma mueve la tarjeta y actualiza datos de progreso. |
| **En revisión** | El revisor abre la pieza, aprueba o deja un ajuste. | Publica miniatura y enlace autenticado a la versión y registra quién decidió. Aprobación y solicitud de corrección se toman en el panel. |
| **A corregir** | Especifica el cambio sobre la versión exacta. | Registra una revisión sucesora y relanza sólo la pieza afectada. La versión anterior queda en el historial. |
| **Entregado** | Accede al máster aprobado y sus enlaces. | Guarda la versión final, actualiza la tarjeta y notifica al responsable. |

La regla de activación escucha el movimiento de la tarjeta vinculada a «Listo para producir». Identifica al miembro que movió la tarjeta y lo cruza con coordinadores permitidos. Si no puede atribuirlo o la tarjeta ingresó a otra lista antes de procesar, no inicia: deja un motivo y permite iniciar desde el panel. Distinguir eventos propios para evitar ciclos y deduplicar por evento más pieza/revisión. Una tarjeta creada manualmente se vincula desde el panel antes de adquirir capacidad de ejecución. La API REST de Trello documenta OAuth 2.0 confidencial con PKCE y callbacks. Si se usa Jira, el equivalente es una transición identificada del ticket y su webhook. [OAuth de Trello](https://developer.atlassian.com/cloud/trello/guides/rest-api/oauth-2-confidential-client-usage/) · [Webhooks de Trello](https://developer.atlassian.com/cloud/trello/guides/rest-api/webhooks/) · [Webhooks de Jira](https://developer.atlassian.com/cloud/jira/platform/webhooks/).

## 3. Dónde corre el bot y qué devuelve

| Trabajo | Dónde corre | Qué devuelve |
| --- | --- | --- |
| Interpretar el pedido, sugerir el plan, escribir el copy o interpretar una corrección | Worker .NET en el despliegue de ArquitecturaBase, con Wolverine y la API del modelo. | Datos, texto y decisiones propuestas en el panel. |
| Generar post, historia o carrusel | Worker .NET ejecuta la receta con una plantilla y Canva REST. Para el piloto, probar una app de servicio y el acceso del diseñador al resultado. Hay fallback asistido. | Diseño Canva editable si la cuenta lo permite, export privado, preview y revisión. El link en Trello lleva al detalle autorizado de la pieza. |
| Renderizar reel | ArquitecturaBase despacha un contenedor Node/Remotion en la nube, por ejemplo Azure Container Apps Jobs. El worker recibe una plantilla publicada, parámetros y archivos autorizados. | MP4, miniatura y un manifiesto con textos, clips, subtítulos y versión de plantilla, asociado a la pieza. |
| Resolver una tarea creativa que necesita varios pasos con herramientas | Agent Runner separado, bajo demanda, cuando la prueba demuestre que mejora la producción y el uso esté habilitado. | Propuestas y resultados bajo el mismo registro de ejecución. La plataforma autoriza herramientas y destinos. |
| Cambiar una plantilla reutilizable, una skill o código | Claude Code local con Git y PR de revisión. Si el cambio de código se delega, un Action de repositorio de trabajo acotado puede ejecutar el agente y abrir un PR de borrador, con el patrón del bot Jira actual. | PR con diff y preview de prueba. GitHub Actions valida y empaqueta la nueva versión. El equipo decide qué versión se habilita. |

**Implantación inicial.** Mantener el bot de producción como trabajo de ArquitecturaBase y mover a un contenedor sólo el render o la ejecución agéntica que lo necesite. GitHub Actions se aprovecha donde el resultado es un cambio en Git o un paquete publicado. Una tarjeta de contenido termina con un diseño o video versionado. Una tarea de ingeniería termina con un PR. Los dos tipos admiten un botón o transición de inicio y una revisión operativa.

```mermaid
flowchart LR
    W["WhatsApp"] --> F["BusinessForms · solicitud confirmada"]
    F --> P["ArquitecturaBase · propone y valida el plan"]
    P -->|Coordinador aprueba| T["Trello · tarjetas"]
    T -->|Mover a Listo para producir| Q["Webhook .NET y cola Wolverine"]
    Q --> C["Canva REST · diseño"]
    Q --> R["Job Remotion · reel"]
    C --> V["Revisión en el panel"]
    R --> V
    V -->|Ajustes| Q
    V -->|Aprobación| D["Entrega privada y tarjeta actualizada"]
    G["Claude Code + GitHub · plantillas y skills"] -->|Versión publicada| Q
```

## 4. Qué les instalamos

| Persona | Puesto de trabajo |
| --- | --- |
| **Atención y coordinación** | Navegador con acceso al panel y a Trello. Bandeja para confirmar pedidos, planificador para aprobar, tablero para iniciar. WhatsApp continúa como canal de los clientes. |
| **Diseño y revisión** | Navegador con panel, Trello y Canva con permisos por equipo/carpeta. El diseñador abre el editable, corrige, vuelve al panel y registra esa versión para revisar. Puede habilitarse Claude Code para intervención asistida. |
| **Responsable creativo o de plantillas** | Claude Code con cuenta de la agencia, Git, editor, acceso al repo privado y conexiones Canva/Trello autorizadas. GitHub Desktop es una opción de interfaz para Git. Para plantillas de video, instalar la versión de Node fijada por el proyecto y dependencias de Remotion; validar preview local con recursos de prueba. |
| **Administrador técnico** | Acceso al despliegue, integraciones, credenciales de producción, observabilidad, catálogo de recetas y publicaciones desde GitHub Actions. Las identidades de aplicación quedan bajo operación delegada y rotación. |

### Cómo se prepara la estación creativa

1. Crear un repo privado de la agencia para `CLAUDE.md`, `.claude/skills/`, plantillas Remotion, esquemas, demos con material de prueba y automatizaciones de validación. Mantener el repo de ArquitecturaBase como el proyecto técnico de la plataforma. Los manuales privados, medios, exportables y manifiestos por pieza se gestionan en el panel y el almacén privado. Los proyectos editables de Canva viven en Canva.
2. Instalar Claude Code y Git en los puestos que van a trabajar con las plantillas. Clonar el repo y abrir Claude Code desde su raíz. Versionar tres skills iniciales: interpretar un brief, preparar una pieza/reel, y revisar o corregir una versión. Agregar QA y planificación a medida que se acuerden las rutinas. [Instalación de Claude Code](https://code.claude.com/docs/en/setup) · [Skills del proyecto](https://code.claude.com/docs/en/skills).
3. Instalar el plugin oficial de Canva desde el marketplace de Claude Code y autorizar la cuenta individual con acceso a sus diseños. Agregar el MCP oficial de Trello al proyecto con el endpoint público, y completar OAuth en `/mcp` con la cuenta de cada empleado. Probar lectura antes de habilitar escritura. Si la organización usa Jira, el conector correspondiente es Atlassian Rovo MCP. Usar Git para archivos, ramas y commits, y GitHub para revisar PR. [Canva en Claude Code](https://claude.com/marketplace/plugins/canva) · [Trello MCP](https://trello.com/mcp) · [MCP en Claude Code](https://code.claude.com/docs/en/mcp) · [Atlassian Rovo MCP](https://support.atlassian.com/atlassian-ai-gateway/docs/use-atlassian-mcp-server/).

```sh
# Ejecutar desde el repositorio creativo. La autenticación se completa en /mcp.
claude mcp add --transport http --scope project trello https://mcp.trello.com/v1
```

El repo comparte la configuración de endpoint y las skills. Cada empleado autoriza su conexión. Producción despliega las recetas aprobadas por versión, de forma que un cambio local en una skill o plantilla pasa por revisión antes de afectar el trabajo automático. Las cuentas productivas de Canva y Trello se conectan en ArquitecturaBase con sus propios permisos y credenciales. [Integración creativa y permisos](05-canva-and-video-integration.md).

### Qué abre la persona cuando corrige

- **Post de Canva.** Desde la tarjeta abre la pieza en el panel y usa «Abrir en Canva». Edita en Canva, o pide un ajuste con el plugin de Claude Code y revisa el cambio. Registra/exporta la nueva versión y la envía a revisión.
- **Reel puntual.** Abre preview y manifiesto de la pieza. Cambia texto, corte, recursos o subtítulos en el panel, si ese control existe, o en una copia de trabajo autorizada con Remotion. Pide un render de la revisión. El MP4 previo conserva su versión.
- **Mejora repetible.** Si el problema se repite en todas las piezas, cambia la plantilla o skill en el repo. El PR lleva un ejemplo antes/después. Con la versión aprobada, los trabajos nuevos la pueden usar. La pieza actual se vuelve a renderizar sólo si se solicita.

## Entrega operativa del piloto

Configurar a la agencia una instalación con dos clientes de prueba separados, un formulario publicado, un perfil de marca por cliente, un tablero de prueba y usuarios reales de coordinación y revisión. Preparar un repo de plantillas con una skill de brief y una receta de post. Acompañar al responsable creativo a autorizar Canva y Trello en su estación. El primer recorrido de aceptación usa un pedido escrito, un Flow confirmado, una propuesta de plan, una tarjeta, un movimiento a producción, una pieza editable y una devolución. Repetir el movimiento y comprobar una sola ejecución. Probar con la estación creativa desconectada. Acreditado el circuito, sumar un reel y después autonomía por cliente.
