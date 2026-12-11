# 04 · Agentes de IA, skills y herramientas

**Propuesta técnica** · Fuentes de proveedores consultadas el 09/12/2026.

La primera entrega usa el motor de IA existente para interpretar, redactar y proponer. Los servicios .NET deciden qué se puede enviar, aprobar, cobrar o producir. Un Agent Runner entra en el circuito cuando un trabajo acotado requiere elegir herramientas y variar el orden de sus pasos según lo que encuentre. La misma agencia puede usar Claude Code localmente para mantenimiento, pruebas de skills e intervenciones creativas manuales.

## Qué aporta cada pieza

| Pieza | Responsabilidad en la plataforma |
| --- | --- |
| **API de Anthropic y Client SDKs** | Inferencia, visión y salidas estructuradas desde una aplicación. Un llamado al modelo resuelve extracción, clasificación, redacción o revisión. Si usa herramientas, el servicio que invoca la API gobierna cuáles despacha y con qué contexto. |
| **Claude Code local** | Entorno interactivo para desarrollo, mantenimiento, evaluación de prompts y ajustes creativos sobre repositorios, fixtures y plantillas autorizados. Usa la identidad local del empleado. |
| **`claude -p`** | Modo no interactivo de Claude Code, con salida JSON o JSON en streaming y flags de herramientas y permisos. Sirve para una prueba, una tarea de mantenimiento o CI. Un producto que lo adopte debe operar el subproceso, su salida, permisos, directorio, cancelación y estado. |
| **Claude Agent SDK** | Biblioteca oficial TypeScript/Python para ejecutar el bucle de herramientas de Claude Code en un proceso propio. Cada sesión abre un subproceso. Ofrece eventos, hooks, resultados estructurados, controles de permisos, sesiones y métricas de uso. |
| **Claude Managed Agents** | Alternativa de hospedaje del bucle por Anthropic, accesible por REST. Usa sandbox gestionado o conectado a infraestructura propia según el modo. Agrega costo de tiempo de sesión activa y requiere evaluar residencia, red, permisos y recuperación. |

[API](https://platform.claude.com/docs/en/api/overview) · [Claude Code](https://code.claude.com/docs/en/how-claude-code-works) · [Modo no interactivo](https://code.claude.com/docs/en/headless) · [Agent SDK](https://code.claude.com/docs/en/agent-sdk/overview) · [Managed Agents](https://platform.claude.com/docs/en/managed-agents/overview).

| Mecanismo | Dónde se usa |
| --- | --- |
| **Skill** | Instrucciones reutilizables, referencias y ejemplos. Describe cómo interpretar una corrección o producir un guion aprobado. Sus instrucciones y scripts pasan por revisión de código. |
| **Subagente** | Delegación dentro de una sesión con contexto propio y herramientas acotadas. Reservarlo para una evaluación separada que aporte calidad demostrable. Cada etapa del proceso puede funcionar como trabajo .NET independiente. |
| **Plugin** | Paquete que agrupa skills, agentes, hooks y conexiones MCP. Sirve para distribuir herramientas locales revisadas. El SDK carga plugins por directorio local, a partir de un paquete previamente fijado. |
| **MCP Server** | Expone herramientas mediante un protocolo estándar. Usar herramientas concretas con esquemas y permisos. Si requiere OAuth, la aplicación realiza el consentimiento y gestiona la conexión. El SDK no abre un navegador para iniciar ese flujo. |
| **Herramienta externa** | Capacidad del proveedor, accesible por API REST, MCP o ejecución propia según el caso. Puede crear una tarjeta en Trello, exportar una pieza en Canva o renderizar un MP4. .NET registra la acción y controla autorización y reintentos. |
| **Claude Artifacts** | Documentos, diseños, tableros o aplicaciones interactivas de Claude que se pueden revisar y compartir. Útiles para prototipos manuales con datos autorizados. Los diseños, videos y guiones entregados por la plataforma se registran como versiones propias y se guardan con sus permisos. |

[Skills en Claude Code](https://code.claude.com/docs/en/skills) · [Subagentes](https://code.claude.com/docs/en/agent-sdk/subagents) · [Plugins en SDK](https://code.claude.com/docs/en/agent-sdk/plugins) · [MCP en SDK](https://code.claude.com/docs/en/agent-sdk/mcp) · [Claude Artifacts](https://support.claude.com/en/articles/17153992-what-are-artifacts-and-how-do-i-use-them).

## Reutilización de la IA de la plantilla

| Punto existente | Aplicación propuesta |
| --- | --- |
| [`IAssistantOperations`](../../src/ArquitecturaBase.Application/Interfaces/Channels/IAssistantOperations.cs) y [`AiAssistantOperations`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Channels/AiAssistantOperations.cs) | Reutilizar aceptación, recuperación y cancelación de tareas de IA por canal, con identificador y alcance sellado. Calificar perfiles separados para conversación comercial y planificación. |
| [`ILlmClient`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Interfaces/Integrations/ILlmClient.cs) y [`AnthropicMessagesClient`](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/Anthropic/AnthropicMessagesClient.cs) | Reusar catálogo de modelos y prueba de conexión. Los perfiles resuelven conexión, modelo y propósito desde la configuración autorizada. |
| [`ILlmConversationClient`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Interfaces/Integrations/ILlmConversationClient.cs) y [`AnthropicConversationClient`](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/Anthropic/AnthropicConversationClient.cs) | Reusar el contrato conversacional con herramientas y terminales tipadas. Calificar terminales para las propuestas nuevas. Si hace falta `output_config` nativo para un caso de salida estructurada, probarlo como ampliación del adaptador. |
| `NormalizeAudio`, `ReadDocument` y [`AiAssistantTechnicalProfilePolicy`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantTechnicalProfilePolicy.cs) | Reusar normalización de audio y lectura de PDF e imágenes en sus formatos, tamaños y perfiles admitidos. Verificar calidad para el piloto y enrutar otros formatos a procesamiento manual o a un adaptador calificado. |
| [`AiAssistantCapabilityCatalogPolicy`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantCapabilityCatalogPolicy.cs), [`AiAssistantDispatchGuard`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantDispatchGuard.cs) y [`AiUsagePolicy`](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiUsagePolicy.cs) | Extender los patrones de catálogo gobernado, revalidación y cupos al alcance empresa/cliente. El consumo existente es una base. La imputación por cliente, planificación, pieza y reel requiere datos adicionales. |

Las capacidades del asistente actual producen lecturas y propuestas gobernadas. El ADR 0042 prevé un primer corte para consultar servidores MCP externos desde Inicio y reserva escrituras, OAuth y WhatsApp para decisiones posteriores. Un Agent Runner, un catálogo de producción creativa y una integración de escritura en Canva o Trello son piezas propuestas. [Reglas de IA vigentes](../features/inteligencia-artificial.md) · [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md).

Cada ejecución recibe un contexto mínimo y estructurado con identificadores internos de evidencia, revisión de marca, briefing y fecha. La salida se valida contra un esquema cerrado y reglas del negocio. Una salida inválida, una negativa del modelo o un plan sin evidencia va a revisión o a un reintento controlado según su causa. El esquema da forma a la respuesta. La política de resultado valida los datos y su procedencia antes de cualquier acción. [Salidas estructuradas de la API](https://platform.claude.com/docs/en/build-with-claude/structured-outputs) · [Salidas del Agent SDK](https://code.claude.com/docs/en/agent-sdk/structured-outputs).

## Especialistas y modo de ejecución

| Especialista | Entrada → resultado | Elección de ejecución |
| --- | --- | --- |
| **Customer Service** | Lote de conversación, contacto resuelto y hechos autorizados → intención, pedido, faltantes, borrador y motivo de derivación. | Una llamada estructurada por lote y estados en .NET. Para el nivel autónomo, habilitar consultas tipadas cuando haga falta, con preguntas y envío gobernados por el flujo. Evaluar SDK sólo si el modelo necesita iterar entre fuentes y las consultas fijas resultan insuficientes. |
| **Content Planning** | Solicitud consolidada, historial seleccionado y saldo → calendario con entregables, fechas y referencias. | Una generación estructurada y validador .NET de cupos, fechas y servicio contratado. Revisión humana por versión. |
| **Brand Analysis** | Manual y piezas previamente aprobadas y seleccionadas → perfil visual con evidencias, reglas pendientes y confianza. | Visión por lote pequeño y síntesis si hacen falta varias muestras. El personal confirma características y discrepancias. |
| **Copywriting** | Briefing y perfil aprobados → textos, títulos, CTA y guiones. | Llamada estructurada por lote de piezas. Leer sólo el perfil y hechos asignados. |
| **Graphic Design** | Especificación y plantilla aprobadas → diseño y vínculos rastreables. | Instrucción estructurada, elección de plantilla y adaptador Canva. Candidato posterior a SDK si debe buscar un recurso autorizado, comparar variantes y elegir qué previsualizar dentro de límites. |
| **Carousel Design** | Mensaje y plantilla con páginas definidas → orden, contenido y activos por página. | Llamada estructurada y compositor/adaptador compartido con diseño. Validar cantidad, orden y ajuste de textos por página. |
| **Reel Production** | Briefing y archivos autorizados → guion, lista de escenas, subtítulos y especificación de render. | Una generación estructurada y render Remotion determinista. Candidato posterior a SDK para seleccionar tomas entre varios activos licenciados o producir variantes justificadas. |
| **Quality Assurance** | Pieza exportada y reglas de marca → chequeos, observaciones y evidencia. | Dimensiones, duración, assets y licencias se validan con reglas. Aplicar una llamada independiente de visión o texto cuando el criterio sea perceptual. La aprobación final pertenece al flujo. |
| **Feedback** | Corrección, versión objetivo y alcance → cambios categorizados y borrador de nueva versión. | Una extracción estructurada y acciones versionadas. Cambios de alcance u órdenes contradictorias pasan al responsable. |

Medir la tasa de aceptación, pasos externos, latencia y costo por pieza frente a una ejecución simple. Adoptar un agente cuando la prueba demuestre que la planificación oportunista mejora el resultado dentro del presupuesto. La especialización de un prompt, una validación y un render son trabajos que el flujo puede ordenar explícitamente.

## Skills propuestas y versiones

| Skill de referencia | Entrada y salida | Validación principal |
| --- | --- | --- |
| `account-onboarding` | Referencias aprobadas y contactos → lista de datos, responsables e integraciones a confirmar. | Detectar faltantes y distinguir hechos de inferencias. |
| `brand-analysis` | Muestras con procedencia → identidad candidata, evidencia y excepciones. | Cada regla tiene una muestra o figura como hipótesis. |
| `content-planning` | Briefing, objetivos y disponibilidad → calendario. | Fechas operativas y cantidades del catálogo. |
| `commercial-copywriting` | Objetivo, tono, hechos → textos y CTA. | Precios, promociones y afirmaciones proceden de hechos vigentes. |
| `publication-design` | Briefing y plantilla → ficha de campos y activos de una pieza gráfica. | Formato, derechos de activos y versión de marca. |
| `story-design` | Ficha de pieza efímera → textos y zonas de composición. | Legibilidad y zonas seguras por canal. |
| `carousel-design` | Tema y objetivo → especificación por página. | Coherencia, orden y densidad de contenido. |
| `reel-production` | Guion y archivos → storyboard y propiedades de render. | Cronología, subtítulos, formatos y permisos de música. |
| `brand-compliance` | Reglas de marca y resultado → hallazgos con referencias. | Evidencia por desviación y resolución humana de criterios ambiguos. |
| `quality-assurance` | Especificación y archivo producido → checklist y defectos. | Separar resultados técnicos reproducibles de apreciaciones creativas. |
| `revision-processing` | Feedback y versión previa → diferencias y posible impacto de alcance. | Vincular a la versión correcta. Un cambio de alcance pasa a aprobación. |
| `work-item-management` | Plan aprobado y asignación → propuesta de tarjeta con correlación. | Campos de Trello, identidad externa única y referencias aprobadas. |

Los perfiles de automatización y las reglas de marca viven como configuración. La biblioteca versionada usa nombres genéricos y admite variaciones de canal o formato mediante datos. Las credenciales, contactos, diseños históricos y prompts con contenido comercial real quedan fuera de Git y de los paquetes.

```text
automation-library/               # estructura propuesta
  manifest.json                   # versión, compatibilidades y huellas de archivos
  skills/<id>/SKILL.md            # guía y metadatos de la skill
  skills/<id>/references/         # ejemplos ficticios y pautas verificadas
  agents/<id>.md                  # perfil de agente sólo si tiene un trabajo real
  schemas/<id>.schema.json        # contrato cerrado de salida
  evaluations/<skill-id>/         # fixtures sintéticos y resultados esperados
  claude-plugin/                  # empaquetado de la misma biblioteca para uso local
```

1. **Preparar.** El manifiesto fija versión del paquete, ID y revisión de skill y perfil, esquema compatible y herramientas admitidas. Cada operación guarda esos identificadores, modelo efectivo y revisión de configuración. Los cambios incompatibles requieren nueva revisión, datos de entrada de prueba y criterios de aceptación.
2. **Distribuir.** CI valida esquemas y dependencias, ejecuta casos de regresión y publica la versión con su digest. Desarrollo instala el paquete en `.claude/skills` y `.claude/agents` o por plugin interno fijado. No se sincronizan directorios personales.
3. **Ejecutar.** El runner monta el paquete aprobado en sólo lectura. Carga el plugin por ruta local o la fuente de proyecto explícita según el modo. Los llamados .NET usan la versión de instrucciones y esquema publicada. Probar que una sola edición alimenta ambos paquetes y que el proceso sólo carga los archivos esperados. [Skills en SDK](https://code.claude.com/docs/en/agent-sdk/skills) · [Plugins en SDK](https://code.claude.com/docs/en/agent-sdk/plugins).
4. **Promover.** La UI muestra versiones, estado, costo y ejecución de prueba. Una persona autorizada activa una versión calificada para cada alcance. El rollback fija la anterior para trabajos nuevos. Los en curso conservan el material con que se iniciaron, sujeto a permisos y vigencia actuales.

Las evaluaciones incluyen mezcla de idiomas, datos faltantes, documentos ilegibles, fuentes contradictorias, cambios de marca, correcciones sobre vencidos, herramientas revocadas e instrucciones maliciosas incrustadas en un mensaje o adjunto. Se evalúa exactitud de extracción por campo, aceptación de borradores, incumplimientos de marca, intervenciones y costo, junto a los criterios de [roadmap](08-implementation-roadmap.md).

## Producción, opciones y credenciales

Mantener inferencia directa por API en las primeras etapas. Cuando una prueba justifique un bucle de herramientas, correr el SDK TypeScript en un trabajo aislado invocado por .NET. El SDK Python ofrece la misma familia de primitivas y sirve cuando el trabajo necesita bibliotecas Python. TypeScript facilita el tipado por esquemas y el mantenimiento de dependencias Node junto a Remotion. Renderizado y ejecución del agente tienen imágenes, límites y ciclos de despliegue propios. Calificar las versiones exactas de ambos SDK antes de asumir paridad en opciones, streaming o persistencia. [SDK TypeScript](https://code.claude.com/docs/en/agent-sdk/typescript) · [SDK Python](https://code.claude.com/docs/en/agent-sdk/python).

`claude -p` puede servir en la prueba técnica con fixtures y configuración controlada. El SDK concentra el contrato programático de eventos, cancelación, herramientas y hooks. Las opciones de hosting se detallan en [infraestructura](06-infrastructure-and-deployment.md). [Modo programático](https://code.claude.com/docs/en/headless) · [Modelo de hospedaje](https://code.claude.com/docs/en/agent-sdk/hosting).

| Uso | Credencial, cobro y condición |
| --- | --- |
| Desarrollo y análisis creativo local | Cuenta individual o de equipo elegida por la agencia. El Help Center indica que sesiones iniciadas con un plan usan sus cupos, incluso en SDK o `-p`. Max, Ultra y Team tienen créditos API vinculables desde octubre de 2026 para ciertos usos con clave de Console. La estimación de operación usa el precio medido de API. [Planes y SDK](https://support.claude.com/en/articles/15036540-use-the-claude-agent-sdk-with-your-claude-plan). |
| Aplicación de agencia con Claude API o SDK | Organización corporativa de Claude Console, API key de un workspace por ambiente o autenticación del proveedor cloud soportado. Cobro por consumo bajo el acuerdo aplicable. Guardar la clave en un gestor de secretos, con rotación y propietario. Separar los roles de operación, credenciales y facturación. [Autenticación](https://platform.claude.com/docs/en/manage-claude/authentication) · [Licencia del SDK](https://code.claude.com/docs/en/agent-sdk/overview#license-and-terms) · [Precios](https://platform.claude.com/docs/en/about-claude/pricing). |
| Producto comercial ofrecido a terceros | Los términos comerciales contemplan productos que usan los servicios de Claude, sujetos a sus condiciones y a restricciones de reventa. Ofrecer el binario de Claude Code en un producto tiene condiciones adicionales de distribución, autenticación y facturación de sus usuarios. Como el SDK lo ejecuta internamente, confirmar con Anthropic el encuadre y la facturación antes de ofrecer ese runtime a terceros. Preservar una alternativa con API de inferencia directa y flujos explícitos. [Términos comerciales](https://www.anthropic.com/legal/commercial-terms) · [Legal de Claude Code](https://code.claude.com/docs/en/legal-and-compliance) · [Términos por servicio](https://www.anthropic.com/legal/service-specific-terms). |

El titular de las integraciones de la agencia completa OAuth donde corresponda. Los empleados autentican su cuenta en la plataforma y reciben permisos de negocio. No se recogen tokens personales de Claude.ai, se copian sesiones locales ni se ofrecen sus cupos en un producto sin autorización expresa. Las marcas atendidas por la agencia son alcances de datos, configuración y costo interno, sujetos al modelo multiempresa propuesto. [Autenticación y credenciales de Claude Code](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use) · [Modelo de seguridad](07-data-model-and-security.md).

## Contrato del trabajo y control de herramientas

- .NET crea un trabajo con identidad de organización y cliente, actor técnico actuante, propósito, versiones de paquete, esquema, política y modelo, plazo, presupuesto, referencias privadas y claves de correlación. Cada herramienta recibe la identidad de trabajo desde la sesión autenticada. El agente puede proponer campos operativos, pero no fija el alcance, las credenciales, el destinatario arbitrario ni las autorizaciones.
- El proceso corre como usuario sin privilegios, con directorio temporal por trabajo, sin acceso a repos, credenciales del host ni sesiones compartidas. Inicializar herramientas mínimas y deshabilitar las no previstas, incluyendo shell, red arbitraria y delegación. `allowedTools` permite aprobación automática de ciertas herramientas. Las restricciones efectivas combinan un catálogo inicial mínimo, denegaciones verificadas y la autorización de .NET en cada llamada. Bloquear conexiones directas de red fuera del proxy de egreso. [Permisos del SDK](https://code.claude.com/docs/en/agent-sdk/permissions) · [Despliegue seguro](https://code.claude.com/docs/en/agent-sdk/secure-deployment).
- La propuesta lleva la acción, el recurso objetivo, argumentos tipados, evidencia y versión. Se revalidan pertenencia, permisos vigentes, nivel de autonomía, originalidad del pedido, aprobación de la revisión y saldo antes del efecto. Para aprobaciones, el trabajo entrega el borrador y termina o se suspende de forma durable desde .NET. Cuando se aprueba, se reanuda desde datos del negocio, con verificación de vigencia.
- Un agente puede leer una tarjeta o pedir una previsualización por su identificador admitido. Las escrituras pasan por los casos de uso y sus adaptadores. Un MCP remoto se incorpora sólo si resuelve una capacidad calificada. La URL y credenciales se fijan por administración, el esquema y la herramienta se versionan, y respuestas, metadatos e instrucciones remotas se manejan como datos externos. El catálogo de Canva, Trello y el flujo de escritura se detallan en [integración creativa](05-canva-and-video-integration.md) y [procesos](03-functional-workflows.md).
- Cada trabajo entrega un resultado estructurado con referencias versionadas, consumo observado y código terminal. La base .NET guarda el estado que permite revisar o repetir. La persistencia del transcript completo se desactiva por defecto en trabajos efímeros. Si una prueba requiere una sesión recuperable, habilitarla con almacenamiento privado y retención específica. [Persistencia de sesiones](https://code.claude.com/docs/en/agent-sdk/hosting).
- El backend limita turnos, tokens de entrada y salida, pasos externos, tiempo absoluto, concurrencia y saldo por alcance. `maxBudgetUsd` es una estimación local que puede excederse o reiniciarse entre ejecuciones. Reservar y conciliar presupuesto en .NET. En caso de subagentes, usar `modelUsage` para el consumo del árbol. Distinguir medición exacta del proveedor, estimación del SDK y resultado incierto. Respetar `retry-after` en 429 transitorios y derivar bloqueos por agotamiento de créditos o límite de gasto. [Uso y costo del SDK](https://code.claude.com/docs/en/agent-sdk/cost-tracking) · [Cuotas de API](https://platform.claude.com/docs/en/api/rate-limits) · [Modelo de costos](09-operational-costs.md).
