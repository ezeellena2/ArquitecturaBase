# Arquitectura técnica propuesta

[Índice](README.md) · [Inventario de la base](01-current-architecture-analysis.md)

## Alcance y componentes

El piloto usa **una instalación de ArquitecturaBase por agencia**. Cada cliente de la agencia es un ámbito de negocio con sus contactos, usuarios autorizados, paquetes, integraciones y una o más marcas. Varias agencias en una misma instalación constituyen otro alcance: partir de ArquitecturaBaseMultitenant si supera la prueba comparativa del roadmap. Una sucursal o marca no se convierte automáticamente en tenant. La decisión evita portar dos modelos de acceso a la vez y permite entregar un piloto con aislamiento comprobable.

| Componente | Responsabilidad propuesta | Punto de apoyo |
| --- | --- | --- |
| Núcleo y panel React | Identidad, permisos, navegación, archivos privados, notificaciones y operación de la instalación. | API MVC, OpenIddict, permisos, componentes del front, avisos existentes. |
| Módulo opcional de Automatización | Procesos versionados, turnos agrupados, pasos y ejecuciones durables, aprobaciones, invocación de capacidades, límites y consumo. | UoW, Wolverine, Hangfire, módulo IA y contratos de canal. |
| Producto de la agencia | Solicitudes, marcas, servicios, cuotas, calendarios y revisiones creativas. Configuración de procesos y políticas de negocio sobre la capacidad genérica. | Servicios de Application y entidades en el módulo. Las reglas del rubro quedan fuera del núcleo. |
| Adaptadores de integración | Claude Messages, transcripción, Trello, Canva, almacenamiento y notificación. Correlación de ids y estados externos. | Registro por capa. Puertos y adaptadores con contratos acotados; reutilizar proveedores IA ya habilitados si califican. |
| Agent Runner y Render Worker | Contenedores TypeScript para herramientas en varios pasos, y Remotion/Chromium para video. Sólo cuando los justifique el piloto. | Consumen asignaciones autorizadas de .NET sin credenciales de PostgreSQL. |

Dos áreas lógicas pueden vivir en un único módulo opcional durante el piloto. Mantener el motor y los tipos de paso independientes de conceptos como «reel» o «tablero» basta para reutilizarlos. La API, el front React y la ejecución de negocio conservan el despliegue conjunto. El panel de configuración inicial edita perfiles y políticas y elige procesos aprobados. Un editor gráfico se justifica si los operadores necesitan componer procesos de forma recurrente.

## Arquitectura

```mermaid
flowchart LR
    Meta["Meta / WhatsApp Cloud API"] --> WA["Módulo WhatsApp"]
    UI["Panel React"] --> API["API MVC .NET"]
    WA -->|Mensajes confirmados| Auto["Automatización y reglas de negocio"]
    API --> Auto
    Auto <--> DB[("PostgreSQL")]
    Auto --> Q["Wolverine / cola durable"]
    Q --> Auto
    Auto --> AI["API de modelos y transcripción"]
    Auto --> Trello["Trello REST"]
    Auto --> Canva["Canva Connect REST"]
    Auto --> Run["Agent Runner opcional"]
    Auto --> Render["Render Worker"]
    Auto <--> Blob[("Almacén privado")]
    Render -->|Resultados al backend| Auto
    Auto -->|Envíos autorizados| WA
```

## Procesos internos y Meta Flows

Los **Meta Flows** son formularios de WhatsApp publicados en Meta. La base publica y captura respuestas por webhook. El asistente ya elige entre formularios publicados autorizados y propone valores de lo dicho para prellenarlos. BusinessForms ya aplica reglas y aprobaciones por rol a sus respuestas. La nueva orquestación arranca mediante una señal durable cuando queda confirmada o aprobada la respuesta configurada para el planificador. [Mapa de reutilización y operación](11-agency-operating-model.md#qué-ya-tenemos-en-arquitecturabase).

Implementar primero procesos declarativos de estados finitos y plantillas versionadas, con pasos registrados por código, condiciones tipadas y salidas enumeradas. En cada confirmación, persistir estado y publicar un aviso por id. La definición publicada queda inmutable por ejecución. Si se cambia una política de permisos, presupuesto o autonomía, se vuelve a comprobar la política vigente antes de cada efecto. Las esperas y aprobaciones liberan el worker. Crear una transición alternativa explícita para «falta información», «requiere operador», «presupuesto alcanzado» y «proveedor no disponible».

| Nodo solicitado | Primitiva propuesta y alcance |
| --- | --- |
| AIClassifier, AIExtractor, AIPlanner | Un paso `ModelCall` con perfiles de entrada/salida, intención, campo extraído o plan estructurado. Validador de esquema y validación de negocio posteriores. |
| AIConversation | El mismo `ModelCall` para redactar, con memoria acotada y salidas sugerir, pedir dato o transferir. Envío mediante la política y el canal del backend. |
| AIValidator, AIImageAnalysis | `ModelCall` con texto o visión para criterios cualitativos. Límites mensuales, dimensiones, audio, requisitos y permisos se verifican con código. |
| AITranscription | `IntegrationAction` con capacidad de transcribir y salida tipada con idioma/segmentos. |
| HumanApproval | Paso durable `Approval`, aprobado, devuelto, rechazado o vencido. Fija actor, alcance, revisión, acción y destino. |
| AgentExecution | `AgentRun` con manifiesto publicado, contrato de resultado y presupuesto. Optativo por flujo. |
| MCPToolExecution | `IntegrationAction` con herramienta registrada de lectura o efecto autorizado. Declarar servidor, versión, esquema, clasificación y destinatarios. |
| TrelloAction, CanvaAction, NotificationAction | Adaptadores de `IntegrationAction`. Parámetros referencian destinos configurados por cliente y resueltos del lado del servidor. |
| WaitForResponse, ConversationDebounce | Señal y reloj durables. Ampliar la ventana de ráfaga del asistente WhatsApp para formar un lote completo de mensajes. La espera guarda tipo de evento y vencimiento; el lote, revisión, punto de corte y plazo máximo. |

Cada perfil versiona **proveedor, modelo, system prompt, prompt/tarea, variables permitidas, receta de contexto, esquema JSON, salida y permisos declarados**. Cada paso aplica **plazo, máximo de turnos y tokens, presupuesto, clase de reintento, reglas de ejecución y aprobación, caminos de error y salida**. Secretos y herramientas viven en el servidor. Validar referencias, ciclos no acotados, esquema y tamaños al publicar. Las variables son datos, los prompts y configuraciones publicados son artefactos gobernados. Capturar respuesta y versión efectivamente ejecutada en auditoría con retención.

## Decisiones que conviene comprobar antes de fijarlas

| Decisión | Preferencia | Condición para la alternativa |
| --- | --- | --- |
| Tenancy | Instalación por agencia, ámbitos internos por cliente. | SaaS compartido sólo con paridad, aislamiento en la base y migración definida. |
| Orquestación | Estado en PostgreSQL, Wolverine y agenda existente. | Motor externo si aparecen procesos editables complejos con una necesidad probada de interoperabilidad. |
| Persistencia creativa | Blob privado, referencias versionadas de Canva; Azure como primer adaptador. | S3 compatible por requisito de región, costo medido o infraestructura. |
| IA | Llamadas directas por defecto, Claude vía proveedor calificado. | Runner sólo si la misma tarea obtiene mejores resultados con herramientas en varios pasos y el contrato habilita el uso. |
| Canva | Service app REST para operaciones soportadas y OAuth delegado para selección histórica. | Integración asistida si plan, cuota, permisos, colaboración o contrato bloquean automatización. |

La [infraestructura](06-infrastructure-and-deployment.md) define la ejecución, y el [modelo y controles](07-data-model-and-security.md) fijan las comprobaciones por acción.
