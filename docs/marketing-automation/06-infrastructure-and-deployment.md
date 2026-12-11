# Infraestructura y ejecución automática

[Índice](README.md) · [Arquitectura](02-proposed-architecture.md) · [Costos](09-operational-costs.md)

## Opciones

| Opción | Costo, latencia y escala | Aislamiento, secretos y duración | Persistencia, reintentos y operación |
| --- | --- | --- | --- |
| A · GitHub Actions por trabajo | Minutos y almacenamiento facturables; cola y arranque variables; concurrencia por plan. | Runner externo y credenciales CI/CD; hasta 6 h por job hospedado. Malo para datos privados, eventos interactivos y cancelación de negocio. | Runs y logs de CI, sin estado transaccional de negocio. Imponer deduplicación y recuperación agrega una segunda capa operativa. Usar para builds, tests y deploy. |
| B · Workers Docker permanentes | Costo base y respuesta rápida; concurrencia limitada por réplicas y CPU. | Credenciales de servicio de larga vida si se configura mal. Aislamiento por contenedor y límites por ejecución. | Monitoreo y apagado del host. Adecuado para decisiones rápidas .NET y PoC; un worker Node permanente requiere higiene entre trabajos. |
| C · Contenedores bajo demanda | Cómputo por consumo, escalado separado y arranque en frío. | Identidad de servicio, directorio efímero, límites y deadline por trabajo. | El runtime reporta ejecución; la aplicación conserva el estado. Arranques ambiguos y callbacks deben reconciliarse. Adecuado para render y agentes esporádicos. |
| D · Híbrida | Backend listo para webhooks y tareas cortas, workers puntuales para picos. | .NET conserva la frontera de negocio; cada contenedor externo recibe alcance mínimo. | Estado durable y observabilidad común, con un solo salto adicional al ejecutar trabajo pesado. |

**Recomendación.** Adoptar D progresivamente sobre el despliegue Azure que ya documenta la plantilla. Etapas 1–3 con API/SPA en origen único, recursos privados y Wolverine dentro del proceso. Comenzar gráficos con llamadas a Canva REST. En etapas 4–5, activar Agent Runner sólo para trabajos calificados y Render Worker para video, aislados por ejecución. Los jobs por trigger manual de Azure Container Apps permiten invocación desde un despachador; medir arranque y reconciliar la ejecución del proveedor. Para capacidad sostenida y baja latencia, un worker Docker permanente acotado es una opción de operación del mismo contrato. [Deploy por cliente](../deploy/produccion-por-cliente.md) · [Jobs en Container Apps](https://learn.microsoft.com/azure/container-apps/jobs) · [Facturación de Container Apps](https://learn.microsoft.com/azure/container-apps/billing) · [Límites de GitHub Actions](https://docs.github.com/en/actions/reference/limits) · [Tarifas de runners](https://docs.github.com/en/billing/reference/actions-runner-pricing).

Wolverine en PostgreSQL es el punto de partida por su integración con la UoW, soporte durable, programación, dead letters y observabilidad. Mantener mensajes internos con ids y patrón de barrido de arranque. Hangfire sirve para retención, reconciliación periódica acotada o mantenimiento por reloj; cada vencimiento puntual usa el mecanismo de programación de la cola. Redis conserva su función de caché y coordinación ya definida. Considerar RabbitMQ y un relay con outbox cuando exista una necesidad medida de routing entre servicios, presión persistente sobre PostgreSQL o procesos distribuidos con consumidores independientes; medir edad de cola, I/O, backlog y carga de failover. Los contenedores Node no consumen tablas internas de Wolverine. [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md).

```mermaid
flowchart TB
    GH["GitHub Actions · CI/CD"] --> Reg["Registro de imágenes"]
    Reg --> Web["Container App pública · .NET MVC + React"]
    Reg --> Agent["Job privado · Agent Runner"]
    Reg --> Render["Job privado · Render Worker"]
    Meta["Webhook Meta"] --> Web
    Web <--> PG[("PostgreSQL privado · negocio y colas")]
    Web <--> Redis[("Redis privado")]
    Web <--> Blob[("Azure Blob privado")]
    Web -->|Identidad administrada y arranque| Jobs["Control plane de jobs"]
    Jobs --> Agent
    Jobs --> Render
    Agent -->|Progreso y resultado| Work["Interfaz interna de ejecución .NET"]
    Render -->|Progreso y artefactos| Work
    Work --> Web
```

La interfaz interna puede vivir en el mismo servicio .NET si el despliegue verifica una entrada privada y deniega sus rutas en la entrada pública. El diagrama la muestra como frontera lógica. Cada llamada requiere autenticación de servicio. Para archivos grandes, usar transferencia interna acotada por id de trabajo, streaming y verificación hash/tamaño. Mantener el acceso externo por API autorizada. Si hay un requisito probado de carga directa, diseñar un canal exclusivo de trabajo con alcances y expiración, revisar el ADR de archivos y validar las restricciones de Azure o S3 compatible. Redis, PostgreSQL y archivos privados quedan fuera del alcance de agentes. El control plane y telemetría reciben sólo identificadores de ejecución y estados técnicos.

## Contrato de ejecución propuesto

| Interacción | Campos y comportamiento |
| --- | --- |
| Mensaje interno `AutomationWorkReady` | `workId` únicamente; el receptor lee registro, revisionado y alcance. |
| Inicio de contenedor | `workId`, `attemptId`, `deadlineUtc` y versión del contrato. Arranque por identidad del despachador. La identidad del contenedor toma la asignación por interfaz interna. Un claim duplicado pierde ante la lease activa. |
| `POST /internal/automation/work/{id}/claim` | Concede ejecución para tipo y revisión compatibles. Respuesta: versión de receta/skill, entradas y referencias autorizadas, herramientas habilitadas, plazo, límite de tokens y costo, y credencial de alcance corto ligada al intento. |
| `POST .../heartbeat` y progreso | Idempotentes por intento y secuencia. Devuelven instrucción de cancelación si corresponde. Lease vence, por ejemplo, tras 90 s sin renovación de 30 s, sujeto a la latencia medida. |
| `POST .../complete` | Estado, salida validable, referencias de archivo, hash, MIME, metadatos técnicos, consumo discriminado por proveedor y código de error. Repetir el mismo final produce el mismo acuse. Rechazar resultados de intentos obsoletos y limpiar sus archivos temporales. |
| Herramientas con efecto | `workId`, `attemptId`, capacidad y operación lógica, revisión autorizada, argumentos tipados. Backend resuelve credencial y recurso, autoriza y registra estado. El modelo recibe una respuesta filtrada. |

Versionar JSON y publicar esquemas y ejemplos junto con pruebas de contrato. DTO y OpenAPI para consumo HTTP. Todas las escrituras comprobables usan id de correlación y una UoW. La entidad que reclama trabajo cambia con comparación de estado/revisión y un fencing token. Nunca sostener una transacción PostgreSQL durante una llamada externa.

## Operación y recuperación

- **Idempotencia y estado incierto.** Dedupe de recepción usando id del proveedor más conexión, y de efecto usando cliente, destino, paso y revisión lógica. Las reejecuciones varias veces no implican varios envíos. Persistir claves y referencias externas. Si una llamada supera el plazo después de emitir un efecto, guardar `Uncertain`, consultar al proveedor con la referencia o marcador y derivar si no puede comprobarse. Trello, Canva y envíos tienen reconciliación específica.
- **Errores y cola.** Reintentar con espera exponencial y jitter a partir de 429 o fallas transitorias cuando sea seguro, respetando `Retry-After` y tope por proveedor. Errores permanentes (401 revocado, 403/alcance, formato, presupuesto) quedan bloqueados con motivo visible. Los errores que agotan intentos quedan en dead letters y se vinculan al trabajo. Recuperación operativa valida revisión, permisos y presupuesto; evitar replay masivo sin revisar el efecto.
- **Capacidad y cancelación.** Separar prioridad interactiva, normal y render y limitar cupos concomitantes por organización, cliente y proveedor con justicia entre clientes. Presupuestos y slots se reservan al reclamar y se liberan al finalizar o reconciliar. Límites iniciales a medir: IA 45 s, agente 5 min, render 10 min. Cancelar solicitudes nuevas de herramientas y avisar al worker. Registrar efectos ya confirmados. Vencimientos y resultados tardíos se evalúan por intento.
- **Operación.** Instrumentar logs estructurados, métricas de latencia, edad de cola, cantidad por estado, retries, leases vencidas, 429, tiempos rendidos y costo, con trazas correlacionadas por trabajo. Evitar ids de cliente en labels de alta cardinalidad. Alertar por operación incierta, caída en recepción, presupuesto, tasa de dead letters y credencial próxima a caducar. Revisar `Solo` y leases/limpieza de la base antes de usar varias réplicas de .NET.
- **CI/CD y recuperación.** GitHub Actions valida, construye, analiza y firma imágenes fijadas por digest, aplica bundle EF según el esquema actual y despliega con identidad federada, ambientes y rollback de imágenes. Usar cambios compatibles con trabajos pendientes y restauración de PostgreSQL y Blob ensayada en un ambiente aislado. Objetivos iniciales para acordar: RPO ≤1 h y RTO ≤4 h del piloto, sujetos a prueba de restore, servicios contratados y topología.
