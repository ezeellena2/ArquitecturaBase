# Automatización para agencias de marketing

**Propuesta comercial y técnica · 09/12/2026**

## Resumen ejecutivo

La plataforma convierte pedidos que llegan por WhatsApp en solicitudes claras, planes de contenido y tareas de producción. Los diseñadores y productores reciben instrucciones con la identidad de cada marca, trabajan con Canva y Trello y revisan las piezas antes de entregarlas. La agencia decide qué tareas se automatizan y quién autoriza cada acción.

Empezamos con una prueba acotada sobre diseños reales. Validamos que la integración de Canva produzca piezas fieles a la marca y que el equipo pueda abrirlas, editarlas y exportarlas. Con esa evidencia incorporamos WhatsApp, planificación, producción gráfica y reels. La respuesta automática se activa al final, en los casos autorizados.

## Objetivos y beneficios esperados

- Reducir el tiempo entre el pedido y el brief. Los mensajes, audios, imágenes y documentos se reúnen en el mismo expediente.
- Disminuir correcciones por datos faltantes o marca equivocada. Cada solicitud conserva contexto, manual de marca, referencias y servicios contratados.
- Coordinar producción y aprobación desde un plan visible. El equipo ve responsables, fechas, cambios, piezas pendientes y tareas en Trello.
- Medir calidad y costo por entrega. La agencia puede comparar tiempos, aprobaciones, correcciones y consumo por cliente.

## Circuito de trabajo

![Siete pasos desde el pedido por WhatsApp hasta la entrega. La revisión devuelve las correcciones al bot de producción.](circuito-de-trabajo.png)

<details>
<summary>Pasos en texto</summary>

1. **WhatsApp.** El cliente manda su pedido por mensaje, audio o con archivos adjuntos.
2. **Formulario o IA.** El formulario guía al cliente para completar datos. La IA interpreta el chat y detecta qué falta.
3. **Planificación.** Se arma el calendario, se valida el paquete y se aprueba el plan.
4. **Trello.** Se crea una tarjeta por tarea con instrucciones, fecha y responsable.
5. **Bot de producción.** Toma la tarea de Trello y prepara el diseño en Canva o compone el reel con Remotion.
6. **Revisión humana.** El equipo aprueba la pieza o pide ajustes. Si hay cambios, el bot prepara una nueva versión.
7. **Entrega final.** Se guarda la pieza aprobada, se actualiza Trello y se avisa al responsable.

</details>

<details>
<summary>Secuencia de operación</summary>

```mermaid
sequenceDiagram
    participant C as Cliente
    participant W as WhatsApp
    participant P as Plataforma
    participant E as Equipo de la agencia
    participant T as Trello
    C->>W: Envía pedido y adjuntos
    W->>P: Registra el pedido
    P->>E: Entrega resumen y plan para revisar
    E->>P: Ajusta y autoriza la producción
    P->>T: Crea o actualiza tareas
    P->>E: Entrega piezas para revisión
    E->>P: Aprueba o pide una corrección
    P->>T: Refleja el estado y la versión
```

</details>

## Herramientas y responsabilidades

| Herramienta | Uso en la agencia |
| --- | --- |
| WhatsApp | Canal de entrada de pedidos y de respuestas autorizadas. Se conservan los mensajes y el vínculo con la solicitud. |
| Panel de la plataforma | Bandeja, clientes y marcas, paquetes, calendario, aprobaciones, versiones y costos. |
| Trello | Tableros y tarjetas de producción, asignaciones, fechas y enlaces al resultado. |
| Canva | Selección de referencias, preparación de variantes en plantillas compatibles y edición creativa. La prueba confirma carpetas, permisos, enlace editable y exportación. |
| Remotion | Composición de reels en formato vertical con plantillas, textos, música licenciada y subtítulos. |
| Claude Code | Herramienta local para desarrollo, para mejorar instrucciones reutilizables y para intervención creativa manual. |

Los agentes automáticos funcionan en servidores con credenciales de la plataforma y límites de tiempo, costo y herramientas. La ejecución no requiere que un empleado deje su computadora o su sesión de Claude Code abierta. Los diseñadores perfeccionan plantillas y piezas, los productores coordinan fechas y los responsables deciden sobre calidad, excepciones y entrega.

### Arquitectura general

```mermaid
flowchart LR
    W["WhatsApp"] --> P["Plataforma de la agencia"]
    E["Equipo y aprobadores"] <--> P
    P --> T["Trello"]
    P --> M["Canva / Remotion"]
    P --> A["Archivos y versiones"]
```

### Componentes de la plataforma

```mermaid
flowchart LR
    B["Bandeja y contexto"] --> C["Solicitudes y calendario"]
    C --> P["Aprobaciones"]
    P --> X["Producción creativa"]
    X --> Q["Calidad y entrega"]
    B -.-> H["Historial y costos"]
    Q --> H
```

### Despliegue

```mermaid
flowchart LR
    U["Equipo y WhatsApp"] --> S["Aplicación en la nube"]
    S <--> D["Datos y archivos privados"]
    S --> J["Trabajos automáticos aislados"]
    J --> S
```

## Niveles de automatización

| Nivel | Forma de trabajo |
| --- | --- |
| **1 · Asistente interno** | Resume conversaciones y prepara planes. Los empleados redactan y envían las respuestas. |
| **2 · Copiloto** | Sugiere respuestas y acciones. Los responsables pueden editar, aprobar y controlar los efectos importantes. |
| **3 · Agente autónomo** | Responde y ejecuta acciones autorizadas. Pide datos, respeta los límites y deriva lo que necesita una decisión humana. |

La agencia fija el máximo por organización y puede reducirlo por cliente. Las excepciones comerciales y la liberación pública de piezas continúan bajo aprobación en este alcance. La agencia puede pausar acciones automáticas y retomar la atención manual.

## Alcance, requisitos y seguridad

- **Alcance inicial.** Una agencia con varios clientes y marcas, bandeja de WhatsApp, planes, Trello, Canva, producción gráfica y reels de formatos acordados. Las piezas se entregan para revisión. La publicación automática en redes y una plataforma compartida entre agencias quedan para una evolución posterior.
- **Canva.** La automatización depende del plan, permisos y plantillas disponibles. El piloto prueba también quién puede editar el resultado. Si una pieza requiere edición manual, el equipo recibe el archivo, la referencia y la tarea correspondiente.
- **Material y accesos.** La agencia aporta una marca piloto y otra de contraste, manual, logos, tipografías y diseños autorizados, ejemplos de conversaciones con permiso, catálogo de servicios, paquete de prueba y accesos a WhatsApp, Trello y Canva. Designa responsables y aprobadores.
- **Seguridad.** Cada cliente conserva su propio ámbito de trabajo. El panel aplica permisos; credenciales y archivos permanecen privados. Se registran acciones, versiones, costos y aprobaciones, y se acuerdan retención y tratamiento de datos.
- **Presupuesto.** Las licencias y el consumo dependen del plan y del volumen. El piloto mide el costo por entrega y las horas de trabajo antes de cerrar una cotización de producción.

## Etapas y criterios de aceptación

| Etapa | Qué debe comprobar la agencia |
| --- | --- |
| 1. Prueba con Canva | Un post, una historia y un carrusel respetan la marca. El equipo puede revisar, corregir y exportar. Se valida el acceso de edición y un camino asistido para las excepciones. |
| 2. IA en WhatsApp | Los mensajes se reúnen con sus adjuntos. La bandeja muestra el pedido, faltantes y derivaciones en casos ambiguos. El nivel 1 queda sin envíos automáticos. |
| 3. Planificación y Trello | El plan considera el paquete, registra quién lo aprobó y crea las tarjetas correspondientes. Las excepciones y cambios requieren una nueva decisión. |
| 4. Producción gráfica | El equipo revisa piezas de dos marcas, sus versiones, enlaces y archivos. Las correcciones conservan el trabajo anterior. |
| 5. Reels | Se entregan MP4 verticales de 1080 × 1920 con subtítulos, miniatura, música autorizada y revisión humana. |
| 6. Autonomía avanzada | Los casos habilitados responden y actúan dentro de los permisos. El equipo puede asumir la conversación y pausar la automatización. |

Al cierre del piloto, la agencia compara tiempo hasta el brief, porcentaje de piezas aprobadas, correcciones y costo por entrega. Esos resultados orientan el alcance y presupuesto de la implementación.
