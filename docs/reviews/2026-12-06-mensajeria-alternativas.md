# Mensajería y trabajo en segundo plano: cómo está y qué se usa en sistemas reales — 2026-12-06

Investigación pedida el 6/12, después de medir en Azure que los workers le preguntan a la base cada 0,5 a 2 s
([AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271)) y de aceptar el
[ADR 0038](../decisions/0038-los-workers-esperan-un-aviso.md)
([AB-288](https://ezequielellena0003.atlassian.net/browse/AB-288)). El titular quiere saber qué se hace en proyectos
reales antes de seguir con el primer corte, que quedó en pausa.

- **Alcance:** lectura del back en `ab2c18cd` y del multitenant en `b2334284`, sin ejecutar nada. Las alternativas
  salen de la documentación oficial y de casos reales, con las fuentes [al final](#fuentes).
- **Independencia:** Antigravity investiga lo mismo por su cuenta, sin leer este informe
  ([AB-289](https://ezequielellena0003.atlassian.net/browse/AB-289)). El pedido está en la
  [parte 4](#4-pedido-para-antigravity).
- **Rutas:** `<Capa>/` es `src/ArquitecturaBase.<Capa>/`, y `MT/<Capa>/` es `src/ArquitecturaBaseMultitenant.<Capa>/`
  en el repo del multitenant.

## Resumen

- **La cola en la base está bien y se queda.** Lo que sale se guarda en la transacción del caso de uso, se reserva
  antes de llamar afuera y se confirma después ([ADR 0015](../decisions/0015-colas-transaccionales-cifradas.md)). Es
  el *transactional outbox* que describen microservices.io y el Azure Architecture Center. Ningún broker lo reemplaza:
  con Service Bus, RabbitMQ o colas de Storage igual hace falta la tabla, porque ninguna transacción abarca a la vez
  PostgreSQL y el broker.
- **Lo que está mal es cómo se entera cada worker.** Son 24 bucles, cada uno con su espera fija. Sin gente suman unas
  13 transacciones por segundo, así que la Api nunca queda quieta: con 0,5 vCPU y 1 GiB cuesta USD 39,42 por mes en vez
  de 11,83. Además, cada salto de una respuesta de WhatsApp espera la vuelta del worker siguiente. El multitenant repite
  el problema: su cola despierta cada 10 s y los turnos del asistente se buscan cada 100 ms.
- **Los sistemas reales sobre PostgreSQL hacen una de dos cosas:**
  - sondean rápido con `SKIP LOCKED` cuando pagan un servidor siempre prendido, como Solid Queue en 37signals;
  - o avisan con `LISTEN/NOTIFY` y dejan un sondeo lento de respaldo, como River, GoodJob y Graphile Worker. Wolverine
    y el transporte SQL de MassTransit lo ofrecen como opción.

  Las bibliotecas .NET, con su configuración por defecto, y los receptores de Service Bus y de las colas de Storage
  también preguntan en reposo. RabbitMQ empuja los mensajes, pero es otro servidor para operar.
- **Para una instalación por empresa, el ADR 0038 queda.** El aviso de PostgreSQL más la hora exacta de lo programado
  da latencia de milisegundos y no suma ningún recurso. Además, deja a la Api en condiciones de cobrarse quieta. Le
  sumo cinco precisiones ([3.3](#33-el-adr-0038-queda-con-cinco-precisiones)).
- **Para el multitenant, la misma pieza más un reparto justo en la reserva.** Hace falta:
  - la empresa en cada fila;
  - un tope de trabajos en curso por empresa y un turno rotativo entre ellas;
  - las respuestas antes que las difusiones;
  - el orden por chat y los 6 s por contacto, que hoy no tiene.

  Service Bus, con sesiones por chat, recién cuando una base no alcance, y sin sacar la tabla.
- **Queda una decisión tuya.** Todos los que usan `LISTEN/NOTIFY` mantienen un sondeo de respaldo. El ADR 0038 cubre sin
  él los avisos perdidos y lo programado. Lo que no cubre es un error de programación que guarde trabajo sin avisar.
  Propongo colgar ese control de la limpieza que ya corre cada 15 minutos o más, sin sumar despertares
  ([3.4](#34-una-decisión-tuya-la-red-de-seguridad)).

## 1. Cómo funciona hoy

### 1.1 Un WhatsApp entrante y su respuesta

1. **Llega el webhook.** `Api/Modules/WhatsApp/Controllers/WhatsAppWebhookController.cs:46-61` lee el cuerpo firmado y
   llama a `WhatsAppWebhookService.ReceiveAsync` (`Application/Modules/WhatsApp/Services/WhatsAppWebhookService.cs:20-54`).
2. **Se guarda en una transacción.** `WhatsAppWebhookPersistence.PersistAsync`
   (`Application/Modules/WhatsApp/Services/WhatsAppWebhookPersistence.cs:38-48`). Si otro pedido guardó parte del lote
   al mismo tiempo (23505), lo repite en otro scope (`WhatsAppWebhookService.cs:36-42`).
3. **Avisa en memoria, después del commit.** `inboundSignal.Notify()` (`WhatsAppWebhookService.cs:44-50`). El aviso es un
   `Channel` acotado a uno (`Infrastructure/Modules/WhatsApp/WhatsAppInboundSignal.cs:7-37`): se pierde con un reinicio
   y no llega a otra copia. Por eso el comentario de la línea 44 aclara que el worker también sondea.
4. **La entrada.** `WhatsAppInboundProcessor.ExecuteAsync`
   (`Infrastructure/Modules/WhatsApp/WhatsAppInboundProcessor.cs:61-92`) espera el aviso o 30 s (`InboundPollSeconds`).
   Si hay algo por vencer en los próximos 30 s, espera 2 s; eso lo decide `ExistsPendingAsync` con cuatro consultas
   (:94-106). Cada vuelta une siete consultas (:108-129) y atiende contacto por contacto (:137-171).
5. **El turno de la IA.** La entrada prepara el trabajo y lo manda al motor (`RunOperationAsync`, :346-364, con
   `SubmitAsync` en :360). El motor guarda un turno `Pending`
   (`Application/Modules/ArtificialIntelligence/Services/AiAssistantSubmissionPolicy.cs:212-226`).
6. **Los carriles del asistente.** Son cuatro (`RunningCapacity`,
   `Application/Modules/ArtificialIntelligence/Configuration/AiAssistantLimits.cs:32`), en
   `Infrastructure/Modules/ArtificialIntelligence/Workers/AiAssistantBackgroundService.cs:37-51`.
   - Cada uno espera 1 s después de cada vuelta, también cuando trabajó (:48).
   - Cada vuelta es una transacción con el lock de toda la instalación (`AiAssistantDispatchService.ClaimAsync`,
     `Application/Modules/ArtificialIntelligence/Services/AiAssistantDispatchService.cs:20-52`, el lock en :25).
7. **La vuelta a la entrada.** Al cerrar el turno, `WhatsAppAssistantOperationCompletionSignal`
   (`Application/Modules/WhatsApp/Channels/WhatsAppAssistantOperationCompletionSignal.cs:6`) despierta la entrada en
   memoria. La entrada lee el resultado y deja la respuesta como un `WhatsAppOutgoingMessage` pendiente, en su
   transacción: `WhatsAppAssistantDispatchService.CompleteAsync`
   (`Application/Modules/WhatsApp/Services/WhatsAppAssistantDispatchService.cs:242`, con su transacción en :299), y el
   alta queda en `Infrastructure/Modules/WhatsApp/Persistence/Repositories/WhatsAppConversationRepository.cs:116`.
8. **La salida.** `WhatsAppOutgoingBackgroundService`
   (`Infrastructure/Modules/WhatsApp/WhatsAppOutgoingBackgroundService.cs:216-232`) recupera las reservas vencidas y
   reserva mientras haya progreso. Sin trabajo, espera 2 s (:230).
   - La reserva (`WhatsAppChatDispatchService.ReserveAsync`,
     `Application/Modules/WhatsApp/Services/WhatsAppChatDispatchService.cs:16-48`) elige el chat con
     `FOR NO KEY UPDATE … SKIP LOCKED` (`WhatsAppConversationRepository.cs:62-105`).
   - Deja un solo envío en curso por chat, en orden, y lo que contesta sale antes que los avisos (:78).
   - Respeta el ritmo de 6 s por contacto (`Application/Modules/WhatsApp/Models/WhatsAppDispatchPacing.cs:9`), con un
     lease por destinatario en Redis (`Infrastructure/Modules/WhatsApp/WhatsAppDispatchCoordinator.cs:14-79`).
   - Llama a Meta fuera de la transacción y confirma en otra (`WhatsAppChatDispatchService.cs:50`).

En este camino hay tres esperas fijas: hasta 1 s en el carril, hasta 2 s en la salida y el repaso de la entrada, de 2
o 30 s. El 21/10, con la IA simulada, un texto tardaba 6,56 s en salir
([medición](../features/whatsapp.md#espera-del-asistente-y-avisos-locales--2026-10-21)). Esa medición no separa
cuánto de eso es espera.

### 1.2 Un correo

1. **Se encola en la transacción del caso de uso.** Por ejemplo, el código de ingreso
   (`Application/Services/Auth/DestinationCodeIssuer.cs:90`) o la invitación
   (`Application/Channels/EmailInvitationChannel.cs:54`) llaman a `EmailQueue.TryEnqueue`
   (`Infrastructure/Emails/EmailQueue.cs:39-47`). `DurableMessageStore.TryEnqueue`
   (`Infrastructure/Delivery/DurableMessageStore.cs:12-23`) hace lo siguiente:
   - exige la transacción y toma el lock `delivery:email`;
   - cuenta la capacidad;
   - cifra con Data Protection y agrega la fila a `QueuedDeliveries`.
2. **El worker pregunta cada medio segundo.** `EmailBackgroundService` (`Infrastructure/Emails/EmailBackgroundService.cs:51-68`)
   lee de `DurableMessageSource.ReadAllAsync` (`Infrastructure/Delivery/DurableMessageSource.cs:56-110`).
   - Cada vuelta es una transacción (`DeliveryQueueService.ClaimNextAsync`,
     `Application/Services/Delivery/DeliveryQueueService.cs:14-26`) con dos locks, un borrado de vencidos y la consulta
     del siguiente (`Infrastructure/Persistence/Repositories/DeliveryRepository.cs:12-21`).
   - Sin correo espera 500 ms (`DurableMessageSource.cs:75`), y 1 s después de un error (:70). Las dos esperas van sin
     el `TimeProvider`.
3. **Sale y se confirma.** La reserva se confirma antes de llamar a SMTP (:78). Después se completa, o vuelve a la cola
   con una espera que se duplica en cada intento (`RetryLaterAsync`, `DeliveryQueueService.cs:36-44`).
4. **El acceso por WhatsApp** (el canal `whatsapp-access`, `Infrastructure/Modules/WhatsApp/WhatsAppMessageSource.cs:10`)
   usa la misma fuente: es otra transacción cada medio segundo.

### 1.3 Una acción de formulario

1. **Se crea en la transacción de la respuesta.** Al guardar o aprobar una respuesta, `FormActionRunRecorder` crea cada
   corrida (`BusinessFormActionRun`) en la misma transacción
   (`Application/Modules/BusinessForms/Services/FormActionRunRecorder.cs:55-57`). Una corrida puede ser un PDF, un
   comprobante o un aviso al autor o a un rol.
2. **El worker espera 2 s, siempre.** `FormActionBackgroundService`
   (`Infrastructure/Modules/BusinessForms/Workers/FormActionBackgroundService.cs:38-46`) espera 2 s haya hecho algo o no
   (:45). Cada vuelta:
   - lista lo vencido (:15);
   - reserva cada corrida en su scope (:23);
   - corre el efecto fuera de la transacción (`FormActionEffectService`, :31);
   - y confirma (:33).
3. **Un aviso por WhatsApp suma otra espera.** Si el efecto es un aviso, deja un `WhatsAppOutgoingMessage`
   (`Infrastructure/Modules/WhatsApp/Persistence/Repositories/WhatsAppFormActionRepository.cs:45`), que sigue el paso 8
   de 1.1: otra espera de hasta 2 s.

### 1.4 Los demás workers

Según el mapa de workers armado para AB-288:

| Worker | Cómo espera hoy |
|---|---|
| Publicación y retiro de Flows, publicaciones de formularios | 2 s |
| Comprobantes de ARCA | 2 s después de una vuelta sin trabajo |
| Relectura de documentos | 5 s |
| Retención del asistente | 1 s para los vencidos, métricas cada 30 s y purga cada 60 min |
| Respuestas de Flow y Soporte | aviso en memoria o 30 s (Soporte, 3 s si espera a la IA) |
| Robot de ARCA de la plataforma | 30 s |
| Catálogos externos de formularios | 5 min |
| Alta de un pedido de Soporte | relee su fila cada 500 ms hasta 5 s (`Application/Modules/Helpdesk/Services/HelpdeskRequestService.cs:33-35` y :75) |
| Retenciones: identidad, archivos, borradores, documentos, mensajes, Soporte y certificado de ARCA | `PeriodicTimer` de 15 min a 1 día |
| Robot de ARCA de la empresa y fallas de Soporte | cola en memoria, a propósito: lleva la clave fiscal o es del logger |

### 1.5 Cuánto pregunta sin gente

Es un estimado leído del código, con todos los módulos prendidos:

| Quién | Transacciones por segundo |
|---|---:|
| Correo y acceso por WhatsApp, cada 500 ms | 4 |
| Carriles del asistente, cuatro cada 1 s, con el lock de la instalación | 4 |
| Retención del asistente, cada 1 s | 1 |
| Salida de WhatsApp, dos cada 2 s | 1 |
| Flows, retiro de Flows, publicaciones y acciones de formularios, cada 2 s | 2 |
| Comprobantes de ARCA (2 s) y relectura de documentos (5 s) | 0,7 |
| Entrada de WhatsApp (11 consultas cada 30 s) y el resto | 0,5 |
| **Total** | **unas 13** |

Sin WhatsApp quedan unas 9. La proporción coincide con lo medido el 6/12: unos 20 KB/s recibidos en una instalación con
WhatsApp y 14 KB/s en una sin él.

### 1.6 Lo mismo en el multitenant

1. **La cola.** `Outbox.Enqueue` exige la transacción, cifra y agrega la fila a `platform."OutboxMessages"`
   (`MT/Infrastructure/Messaging/Outbox.cs:19-31`). Correo y WhatsApp pasan todos por ahí; por ejemplo, la respuesta de
   WhatsApp (`MT/Application/Modules/WhatsApp/Services/WhatsAppReplyIssuer.cs:34`).
2. **El despachador despierta cada 10 s.** `OutboxDispatcher` hereda de `PeriodicWorker`
   (`MT/Infrastructure/Messaging/OutboxDispatcher.cs:11-25`; los 10 s, en
   `MT/Application/Configuration/Messaging/OutboxOptions.cs:14`).
   - Manda hasta 25 por vuelta, de a uno (`OutboxOptions.cs:11`).
   - Reserva con `FOR UPDATE SKIP LOCKED` (`MT/Infrastructure/Messaging/OutboxDispatchStore.cs:60`), llama afuera sin
     transacción y confirma en otra.
   - No hay aviso después del commit: una respuesta espera hasta 10 s.
3. **El bucle.** `PeriodicWorker` es un `PeriodicTimer` (`MT/Infrastructure/BackgroundJobs/PeriodicWorker.cs:23-41`).
4. **El asistente busca turnos cada 100 ms.** `AssistantTurnWorker`
   (`MT/Application/Modules/Assistant/Configuration/AssistantOptions.cs:12`;
   `MT/Infrastructure/Modules/Assistant/AssistantTurnWorker.cs:19-30`): son diez consultas por segundo sin gente.
5. **WhatsApp.**
   - El webhook guarda y avisa en memoria (`MT/Application/Modules/WhatsApp/Services/WhatsAppWebhookService.cs:47`).
   - La entrada espera el aviso o 30 s (`MT/Infrastructure/Modules/WhatsApp/Inbound/WhatsAppInboundProcessor.cs:61-63`).
   - La respuesta sale de reglas, no del asistente, va al outbox y espera la vuelta de 10 s.
6. **Las empresas.** La fila del outbox no tiene la empresa, que va dentro del contenido cifrado. Es una sola cola, la
   más vieja primero, sin reparto entre empresas. Los trabajos por empresa recorren las empresas en serie
   (`TenantJobRunner`, `MT/Infrastructure/BackgroundJobs/TenantJobRunner.cs:34-38`).
7. **Lo que falta frente a ArquitecturaBase:** el orden por chat y el ritmo de 6 s por contacto en la salida.
8. **Un dato viejo.** El ADR 0014 del multitenant (en el `docs/decisions/README.md` de ese repo, línea 24) dice que
   ArquitecturaBase tiene las colas en memoria. Ya no las tiene desde el ADR 0015 del 2026-10-03.

### 1.7 Qué está bien y qué está mal

**Bien:**
- **La cola en la base,** en la transacción del caso de uso: nada sale sin el commit y un reinicio no pierde lo
  pendiente (ADR 0015).
- **Reservar, llamar afuera sin transacción y confirmar en otra,** sin repetir lo incierto (ADR 0015 y ADR 0018). Es lo
  que piden microservices.io y el Azure Architecture Center: entrega al menos una vez y un consumidor que tolere el
  duplicado. Un envío incierto a Meta puede haber llegado, así que esta parte queda con cualquier opción.
- **`SKIP LOCKED`, leases y fences** para varias copias.
- **El orden por chat y el ritmo de 6 s por contacto.** Coincide con el límite de Meta: un mensaje cada 6 s al mismo
  usuario, y si no, el error 131056.

**Mal:**
- **24 bucles con su propia espera fija:** unas 13 transacciones por segundo sin gente. La Api nunca queda quieta y el
  log se llenaba de vueltas vacías.
- **Esperas en cadena:** cada salto suma la vuelta del worker siguiente.
- **Avisos en memoria** que no sobreviven a un reinicio ni cruzan a otra copia, y por eso necesitan repasos de 30 s.
- **Ningún lugar común:** cada worker resolvió a su manera su espera, la hora de su reintento y su repaso. Algunas horas
  ni siquiera son una columna: se calculan.
- **Detalles:**
  - `Task.Delay` sin `TimeProvider` en la fuente durable (`DurableMessageSource.cs:70` y :75);
  - el lock de toda la instalación, una vez por segundo por carril (`AiAssistantDispatchService.cs:25`);
  - cada vuelta vacía del correo también borra vencidos (`DeliveryQueueService.cs:18-19`).
- **En el multitenant, además:** 10 s de demora fija en cada envío, 100 ms en el asistente y nada de reparto entre
  empresas.

## 2. Alternativas que se usan en sistemas reales

Para cada opción van los mismos criterios: latencia, costo por instalación con la tarifa quieta, garantías, operación,
Aspire, tests y esfuerzo desde lo que hay.

### La tarifa quieta, con números

- **Precios minoristas de Central US, consultados el 6/12:**
  - la vCPU activa cuesta USD 0,000024 por segundo y la quieta, 0,000003;
  - la memoria cuesta 0,000003 por GiB y por segundo, en los dos casos.
- **Con 0,5 vCPU y 1 GiB todo el mes:** USD 39,42 activa y 11,83 quieta. Son USD 27,59 de diferencia, lo que se midió.
- **Cuándo es quieta.** Una réplica cuenta como quieta sólo si se cumplen todas estas condiciones a la vez:
  - está en el mínimo de réplicas;
  - no atiende pedidos;
  - usa menos de 0,01 vCPU;
  - recibe menos de 1.000 B/s.
- **Las sondas de salud no cuentan.** Las sondas internas no cuentan como pedidos ni como tráfico, así que la Readiness
  de `/health` cada 10 s (`docs/deploy/provision-azure.sh:245`) no lo impide por sí sola. Lo que sí entra son las
  respuestas de la base y de Redis que pide `/health`, que son pocos bytes.
- **El sondeo sí cuenta.** Microsoft nombra el sondeo a Service Bus o a Storage como causa típica de no quedar quieta, y
  recomienda patrones por eventos.
- **Cómo se verifica:** con cuatro métricas por minuto: réplicas en el mínimo, CPU por debajo de 0,01, Network In por
  debajo de 1.000 B/s y Requests en 0.
- **Los cupos gratis son por suscripción** (180.000 vCPU-s y 360.000 GiB-s por mes): valen una sola vez para todas las
  instalaciones de la suscripción.

### 2.1 Outbox con sondeo bien hecho

Es el *polling publisher* de microservices.io: un despachador que consulta la tabla con `FOR UPDATE SKIP LOCKED`, un
índice que mira sólo lo pendiente y una espera que crece cuando no encuentra nada.

**Casos reales:**
- **Solid Queue, en 37signals:** sondeo puro, cada 0,1 s en los workers y cada 1 s en los despachadores. Corre unos 5,6
  millones de trabajos por día con unas 1.300 consultas por segundo de 110 µs.
- **brandur** (ingeniero de Heroku y Stripe):
  - lo que rompe una cola en PostgreSQL son las transacciones largas, que no dejan limpiar las filas muertas;
  - su despachador duerme con una espera creciente cuando la tabla está vacía.

**Según los criterios:**
- **Latencia:** inmediata si el mismo proceso avisa al confirmar. Si no, hasta el intervalo.
- **Costo:** nada que sumar. Con una consulta cada 30 a 60 s, la Api probablemente quede quieta, pero hay que medirlo.
- **Garantías:** las de hoy.
- **Operación:** nada nuevo.
- **Aspire y tests:** como hoy, con reloj falso.
- **Esfuerzo:** bajo a medio. Tiene dos trabas:
  - para avisar en el proceso hace falta un gancho después del commit, que hoy no existe: `TransactionBoundaryTests` sólo
    deja confirmar a `UnitOfWork`;
  - lo que viene de otra copia (durante una publicación conviven dos) espera el intervalo.
- **En contra:** sigue preguntando, que es justo lo que el titular no quiere. 37signals puede sondear cada 0,1 s porque
  paga un servidor siempre prendido, no por actividad.

### 2.2 Outbox con LISTEN/NOTIFY

**Cómo funciona,** según la documentación de PostgreSQL:
- el aviso se entrega sólo si la transacción que lo emitió confirma;
- los avisos iguales de una misma transacción llegan como uno;
- el contenido tiene que ocupar menos de 8.000 bytes, y la cola de avisos es de 8 GB;
- sólo lo reciben las sesiones que estaban escuchando: quien no escuchaba, lo pierde.

**En .NET y en Azure:**
- Npgsql espera con `WaitAsync` y entrega por el evento `Notification`. Su latido (`Keepalive`) viene apagado.
- PgBouncer en modo transacción no admite `LISTEN`, y el PgBouncer integrado de Azure no existe en Burstable. B1MS va
  directo al 5432, que es lo que `LISTEN` necesita.
- El balanceador de Azure corta en silencio una conexión inactiva a los 4 minutos, así que la que escucha necesita un
  latido.

**Casos reales:**
- **River** (Go): avisa y, como respaldo, sondea cada 1 s.
- **GoodJob** (Ruby): sondea cada 10 s en producción «como salvaguarda».
- **Graphile Worker** (Node): sondea cada 2 s.
- **Oban** (Elixir): su aviso no anda detrás de PgBouncer en modo transacción.
- **Wolverine:** el aviso es opcional. En su benchmark, la mediana con la cola ociosa bajó de unos 650 ms a menos de
  3 ms.
- **El transporte SQL de MassTransit** usa el aviso, con un intervalo mínimo de 10 ms entre avisos.
- **Recall.ai:** un commit con `NOTIFY` toma un lock global. Con decenas de miles de escritores simultáneos los
  frenó, y lo sacaron.

**Según los criterios:**
- **Latencia:** milisegundos.
- **Costo:** nada que sumar. Una conexión que espera con un latido de 30 s manda unos pocos bytes por minuto; hay que
  medirlo.
- **Garantías:** las de hoy. El aviso sólo llega si la transacción confirma. Lo que se pierde mientras no se escucha se
  cubre revisando al arrancar y al reconectar, como fija el ADR 0038.
- **Operación:**
  - una conexión por copia, que cuenta contra el máximo de conexiones de B1MS;
  - un latido de menos de 4 minutos;
  - nada de PgBouncer en modo transacción en esa conexión.
- **Aspire y tests:** el mismo Postgres. Con Testcontainers los avisos llegan porque los tests confirman de verdad; con
  una transacción que se deshace no llegan, como advierte Oban.
- **Esfuerzo:** medio. Son los cortes AV1 a AV6 del plan, y el corte 1 ya tiene sus tests escritos. Cambian los tests
  que fijan los intervalos de hoy (`WhatsAppInboundPollingTests`, `WhatsAppAssistantWorkerFixture`,
  `WhatsAppFlowReplyWorkerFixture` y los dos de despacho de Soporte).
- **En contra:**
  - todos los que lo usan dejan un sondeo de respaldo ([3.4](#34-una-decisión-tuya-la-red-de-seguridad));
  - el lock global del commit, que sólo pesa con miles de commits por segundo.

### 2.3 Captura de cambios (replicación lógica o Debezium)

Es el *transaction log tailing* de microservices.io: en vez de consultar la tabla, se lee el WAL de PostgreSQL.

**En Azure:**
- Flexible Server la admite con `wal_level=logical` y `max_worker_processes` de al menos 16, y hay que reiniciar el
  servidor.
- Un slot que nadie lee retiene WAL. Con el 95 % del disco usado, el servidor pasa a sólo lectura.
- Hasta PostgreSQL 16, los slots no sobreviven a un failover.

**Las herramientas:**
- **Debezium** usa su *Outbox Event Router*, que es un conector de Kafka Connect o de Debezium Server: una JVM siempre
  prendida.
- **Npgsql** lee `pgoutput` desde el proceso, pero a mano: hay que confirmar cada LSN.

**Caso real:** Shopify usa Debezium sobre Kafka Connect, con MySQL, unos 150 conectores y 65.000 registros por segundo,
con p99 de menos de 10 s.

**Según los criterios:**
- **Latencia:** menos de un segundo.
- **Costo:**
  - con Npgsql, nada extra en Azure, aunque cambiar `wal_level` reinicia la base;
  - con Debezium, una Container App más con una JVM que nunca queda quieta.
- **Garantías:** las de hoy, más un riesgo nuevo: si el lector se cae, el slot puede dejar la base en sólo lectura.
- **Operación:** alta: el slot, las alarmas de disco y el failover.
- **Aspire y tests:** una base de pruebas con `wal_level=logical`.
- **Esfuerzo:** alto, para enterarse de lo mismo que avisa un `NOTIFY`.

### 2.4 Azure Service Bus

**Los niveles:**

| Nivel | Precio | Qué trae |
|---|---|---|
| Basic | USD 0,05 por millón de operaciones | Sólo colas: sin sesiones, sin detección de duplicados, sin transacciones |
| Standard | USD 10 por mes de base, por suscripción y no por namespace, con 13 millones de operaciones | Sesiones, detección de duplicados, transacciones y tópicos |
| Premium | unos USD 677 por mes por unidad | Capacidad dedicada |

Los mensajes programados están en los tres niveles.

**Cómo se comporta:**
- **Sesiones:** dan orden por clave con un lock exclusivo. Un mensaje que supera los 10 intentos va a la cola de
  descarte y la sesión sigue con el siguiente; al reencolarlo se pierde el orden.
- **Duplicados:** se detectan dentro de una ventana de 10 minutos por defecto, de 20 s a 7 días.
- **Recepción:** cada recepción espera hasta 60 s.
- **Emulador:** corre en Docker junto a un SQL Server, con 2 GB de memoria, mensajes de una hora como máximo y diez
  conexiones. Microsoft lo plantea para pruebas en secuencia.
- **Aspire:** se arma con `AddAzureServiceBus(...).RunAsEmulator()`.

**Según los criterios:**
- **Latencia:** milisegundos una vez que el mensaje está en el bus. El salto de la base al bus necesita enterarse igual,
  así que vuelve el mismo problema.
- **Costo:** USD 10 por mes si comparten suscripción, más centavos de operaciones. Si los receptores que esperan dejan
  quieta a la Api hay que medirlo: Microsoft cita ese sondeo como causa típica de no quedar quieta.
- **Garantías:**
  - al menos una vez, con cola de descarte y duplicados filtrados dentro de la ventana;
  - orden por chat con sesiones;
  - el ritmo de 6 s no lo da: hay que programarlo con mensajes programados;
  - la reserva y lo incierto de Meta siguen en la base.
- **Operación:** un recurso más en el script de Azure, con identidad, permisos y la cola de descarte para mirar.
- **Aspire y tests:** con el emulador.
- **Esfuerzo:** alto:
  - el que lleva de la base al bus;
  - un consumidor por cola;
  - el script de Azure;
  - los tests.

### 2.5 Colas de Storage con Azure Functions

**Cómo funciona el disparador:**
- consulta la cola con una espera que crece hasta un minuto por defecto (`maxPollingInterval`; 2 s en desarrollo);
- procesa de a 16 mensajes;
- a los cinco intentos manda el mensaje a la cola de venenosos;
- si el host se cae, el mensaje reaparece a los 10 minutos.

**Precio:** USD 0,004 por cada 10.000 operaciones.

**Según los criterios:**
- **Latencia:** hasta un minuto en reposo, salvo que se baje el máximo y se pague más sondeo.
- **Costo:** centavos, pero la app de Functions es otro recurso, y Microsoft cita este sondeo como causa de no quedar
  quieta.
- **Garantías:** al menos una vez, sin sesiones ni orden por chat.
- **Operación:** otra app más y la cola de venenosos.
- **Aspire y tests:** con Azurite.
- **Esfuerzo:** alto, y no cubre el orden ni el ritmo.

### 2.6 Container Apps Jobs con KEDA

**Cómo funciona:**
- KEDA consulta la fuente cada 30 s por defecto, y su escalador de PostgreSQL corre un `count` contra la base;
- un job se cobra a la tarifa activa, pero sólo mientras corre;
- el mantenimiento de la plataforma puede cortarlo, así que se diseña para al menos una vez.

**Según los criterios:**
- **Latencia:** 30 s o más, más el arranque del contenedor.
- **Costo:** casi nada por job. El que pregunta pasa a ser KEDA, desde la plataforma.
- **Garantías:** al menos una vez, sin orden por chat.
- **Operación:** los jobs, las reglas y el historial.
- **Aspire y tests:** KEDA no corre en Aspire; se prueba el job suelto.
- **Esfuerzo:** alto.

Sirve para lotes y limpiezas, no para contestar un chat. Es también lo que permitiría apagar la Api del todo (mínimo
de cero réplicas), a cambio de un arranque en frío en el primer pedido. Meta reintenta los webhooks hasta siete días,
pero la pantalla lo sufriría.

### 2.7 RabbitMQ

**Qué hay:**
- Azure no tiene un RabbitMQ propio administrado. Las opciones son un contenedor propio o CloudAMQP en el Marketplace,
  desde unos USD 19 por mes en su plan compartido (precio sin confirmar en la página oficial).
- **Entrega y orden:** empuja los mensajes al consumidor, y un solo consumidor activo por cola da el orden.
- **Réplicas:** las colas de quórum toleran fallas recién con tres nodos.
- **Demoras:** desde la versión 4.4 son nativas. El plugin que se usaba antes está archivado y sin mantenimiento.

**Según los criterios:**
- **Latencia:** milisegundos.
- **Costo:** con un contenedor propio, unos USD 10 a 40 por mes por instalación (estimado), más su disco. Con CloudAMQP,
  desde unos 19.
- **Garantías:** al menos una vez, el orden con un consumidor activo y las demoras nativas. Los 6 s hay que programarlos.
- **Operación:** la más alta de todas: el broker, su volumen y sus actualizaciones, y con un solo nodo no tolera fallas.
- **Aspire y tests:** un contenedor.
- **Esfuerzo:** alto, y el outbox sigue haciendo falta.

### 2.8 Bibliotecas .NET

| Biblioteca | Licencia y costo | Cómo despacha y cuánto pregunta en reposo | Orden por clave y demoras |
|---|---|---|---|
| MassTransit | v9 comercial: el objetivo publicado era USD 400 por mes o 4.000 por año para una pyme, sin precio final. v8 recibe parches hasta fin de 2026 | El outbox de EF avisa en el proceso al confirmar (`IBusOutboxNotification`). Además, el servicio de entrega consulta cada `QueryDelay` cuando está ocioso. Su transporte SQL usa `LISTEN/NOTIFY` con respaldo | Colas particionadas y ordenadas por clave; programador SQL |
| Wolverine | MIT. El monitor CritterWatch es pago | Despacha en el proceso después del commit, pero su agente de durabilidad consulta cada 5 s (programados, nodos y huérfanos) y cada 10 s (salud). El aviso de PostgreSQL es opcional | Particiones por `GroupId`; los programados se promueven cada 5 s |
| NServiceBus | Gratis hasta 3 endpoints y 10.000 mensajes por día; después, pago | El outbox despacha atado a un mensaje entrante. El transporte PostgreSQL consulta cada 1 s | No verificado |
| Rebus | MIT | El transporte PostgreSQL es un `DELETE … SKIP LOCKED` por recepción, sin aviso. El outbox está documentado sólo para SQL Server | Demoras con una columna de visibilidad; sin orden por clave |
| CAP | MIT (no verificado) | Publica en el proceso después del commit y reintenta cada 60 s. Necesita un transporte: RabbitMQ, Service Bus u otro | Sin orden por clave documentado |
| Hangfire | LGPL; Pro de USD 500 a 4.500 por año | Avisa en el proceso al encolar ahí mismo; si no, consulta cada 15 s. El aviso de PostgreSQL es opcional, con respaldo | Sin orden por clave; los programados se buscan por sondeo |
| Quartz.NET | Apache 2.0 (no verificado) | Espera ociosa de 30 s, y en clúster se anota cada 7,5 s | Disparadores con hora; no es una cola |

Lo que tienen en común:
- **Todas preguntan en reposo** con su configuración por defecto, así que la Api seguiría cobrándose activa salvo que se
  ajusten.
- **Ninguna da un ritmo por clave** como los 6 s por contacto: dan orden, no ritmo.
- **Todas giran alrededor de handlers o consumidores**, que las reglas del repo no admiten (`AGENTS.md`: «Sin `ICommand`,
  `IQuery`, handlers…»), así que cualquiera pide un ADR.
- **La cola propia ya resuelve** la reserva, lo incierto, el orden y el ritmo. Cambiarla por una biblioteca es reescribir
  los 24 workers para quedar en un lugar parecido.
- **Hangfire y Quartz** sirven para horarios, no para mensajería. Hangfire, además, sólo encola en la misma transacción a
  través de `TransactionScope`, que el repo no usa.

### 2.9 Tabla comparativa

| Opción | Latencia | Costo por instalación (USD por mes) | Garantías: no perder, no duplicar, orden por chat, 6 s | Operación | Aspire y tests | Esfuerzo |
|---|---|---|---|---|---|---|
| **Hoy:** 24 bucles con espera fija | Hasta 1 s más 2 s por salto, y repasos de 2 a 30 s; 6,56 s medidos con la IA simulada | Api activa todo el mes: 39,42 en vez de 11,83 (+27,59), más el log (parcheado) | Completas; el orden y los 6 s, en SQL | Nada nuevo; log ruidoso | Ya están | — |
| Sondeo bien hecho | Inmediata en la misma copia; de otra copia, hasta 30 a 60 s | Nada extra; probablemente quieta, a medir | Las de hoy | Nada nuevo | Como hoy | Bajo a medio, pero sigue preguntando y falta el gancho después del commit |
| **LISTEN/NOTIFY con hora exacta (ADR 0038)** | Milisegundos; lo programado, a su hora | Nada extra; puede quedar quieta, a medir | Las de hoy; revisa al arrancar y al reconectar | Una conexión por copia, con latido de menos de 4 min | El mismo Postgres; tests con commits reales | Medio: AV1 a AV6 |
| Captura de cambios | Menos de 1 s | Npgsql: nada extra pero reinicia la base. Debezium: otra app con una JVM siempre activa | Las de hoy, más el slot que puede llenar el disco | Alta | Base con `wal_level=logical` | Alto |
| Service Bus Standard, con el outbox | Milisegundos en el bus; el salto desde la base sigue | 10 por suscripción, más la incertidumbre de la tarifa quieta | Al menos una vez, cola de descarte, sesiones por chat; los 6 s, a programar | Un recurso más, identidad y cola de descarte | Emulador con SQL Server | Alto |
| Colas de Storage con Functions | Hasta 1 min en reposo | Centavos más otra app; sondea | Al menos una vez; sin orden por chat | Otra app | Azurite | Alto, y no cubre orden ni ritmo |
| Jobs con KEDA | 30 s o más, más el arranque | Casi nada por job; KEDA pregunta | Al menos una vez; sin orden | Jobs y reglas | No corre en Aspire | Alto; sólo para lotes |
| RabbitMQ, con el outbox | Milisegundos | 10 a 40 (contenedor) o desde 19 (CloudAMQP) | Al menos una vez; un consumidor activo para el orden; los 6 s, a programar | La más alta | Un contenedor | Alto |
| MassTransit, Wolverine, NServiceBus, Rebus o CAP | Inmediata en el proceso; el resto, por sondeo | Licencia (MassTransit, NServiceBus) o sondeo en reposo | Orden por clave en MassTransit y Wolverine; ninguna da los 6 s | Tablas y convenciones de la biblioteca | Arnés propio (MassTransit lo tiene) | Muy alto: un ADR y reescribir los workers |
| Hangfire o Quartz | 15 a 30 s, salvo que se encole en el mismo proceso | Sondeo en reposo | Sin orden por clave | Tablas propias | Postgres | Alto; sólo para horarios |

## 3. Recomendación

### 3.1 Una instalación por empresa

**Seguir con la cola en la base y despertar los workers con `LISTEN/NOTIFY`, como fija el ADR 0038.** Por qué:

1. **Es lo que hacen las colas reales sobre PostgreSQL** (River, GoodJob, Graphile Worker y Oban; Wolverine y MassTransit
   lo ofrecen) para bajar la latencia a milisegundos sin preguntar en reposo.
2. **No suma ningún recurso.** B1MS no tiene PgBouncer, y la conexión ya va directa al 5432, como pide `LISTEN`.
3. **Deja a la Api en condiciones de cobrarse quieta.** Una conexión que espera, con un latido de 30 s, queda muy por
   debajo de los 1.000 B/s y del 0,01 vCPU. Son USD 27,59 por mes por instalación, a confirmar con las cuatro métricas.
4. **El aviso viaja con la transacción.** Llega sólo si confirma, sin un gancho después del commit (que la regla de una
   sola forma de guardar no tiene), y llega también a otra copia y a la revisión nueva durante una publicación. El aviso
   en memoria de hoy no hace ninguna de las dos cosas.
5. **Un broker no ahorra la tabla.** Sigue haciendo falta el outbox para no mandar sin commit, y el salto de la base al
   broker tiene el mismo problema de enterarse. Suma un salto, un recurso, un emulador en las pruebas, y no da el ritmo
   de 6 s.
6. **Las bibliotecas preguntan en reposo o cuestan licencia,** y piden handlers que el repo no admite.

Cambiaría de opinión con miles de commits por segundo que avisan (el caso de Recall.ai), que no es el volumen de una
instalación por empresa.

### 3.2 El multitenant

1. **La misma pieza que en ArquitecturaBase:** un `LISTEN` por copia, un despertador por tipo de trabajo y la hora exacta
   de lo programado. Reemplaza al `OutboxDispatcher` de 10 s y al `AssistantTurnWorker` de 100 ms, que hoy hacen diez
   consultas por segundo sin gente.
2. **La empresa en la fila del outbox,** fuera del contenido cifrado. Hace falta para reservar con reparto y para medir
   la demora por empresa, que es lo que pide la guía de mensajería multitenant de Microsoft (el promedio esconde al
   vecino ruidoso, como advierte Inngest).
3. **Reparto justo en la reserva,** de lo simple a lo complejo:
   - **Un tope de trabajos en curso por empresa:** la consulta cuenta lo que cada empresa tiene en curso y salta a la
     que llegó al tope, con `SKIP LOCKED` (el patrón de Holistics).
   - **Un turno rotativo entre las empresas con trabajo:** primero la que hace más que no se atiende, como el
     `GROUP_ROUND_ROBIN` de Hatchet o las colas justas de SQS, que bajan la prioridad del que acapara sin descartarlo.
   - **Dos carriles:** lo que contesta a alguien sale antes que las difusiones y los avisos, como el H31 de
     ArquitecturaBase y el punto 6 del ADR 0066 del multitenant.

   Con pocas empresas alcanza una consulta con índice por empresa y hora. Hatchet midió que `PARTITION BY` y `LATERAL`
   se degradan con decenas de miles de filas en cola y pasó a ids por bloques; eso queda como plan B.
4. **Orden por chat y ritmo de 6 s por contacto,** que hoy no tiene: un envío en curso por conversación y el siguiente a
   los 6 s, como la reserva de ArquitecturaBase (`WhatsAppConversationRepository.cs:62-105`). Sin eso, Meta corta con el
   error 131056.
5. **Los límites de Meta por número:** 80 mensajes por segundo por número, y el cupo diario del portfolio para las
   difusiones (desde octubre de 2025 es por portfolio, no por número).
6. **Service Bus cuando una base no alcance.** Sería Standard, con sesiones por conversación y mensajes programados, sin
   sacar el outbox. No reparte justo por sí solo, porque sus sesiones no tienen una política de equidad documentada: el
   tope por empresa sigue en quien publica.
7. **Corregir el ADR 0014 del multitenant,** que todavía dice que ArquitecturaBase tiene las colas en memoria.

Esto conviene llevarlo como un traspaso al multitenant, junto con el ADR 0038.

### 3.3 El ADR 0038 queda, con cinco precisiones

1. **Una columna con la hora de cada cola** (`DueAtUtc` o similar), con un índice parcial. Hoy algunas horas se calculan:
   `FirstFailureAtUtc` más una función de los intentos, la ráfaga del agente, o `NextCheckAtUtc` más 15 o 300 s. Con la
   columna, «la próxima hora» es un `min()` por cola, y un test puede comprobarla.
2. **Un latido de menos de 4 minutos en la conexión que escucha.** Azure corta en silencio a los 4 minutos; el corte 1 usa
   30 s, que está bien.
3. **Avisar sólo cuando aparece trabajo o cambia su hora,** no en cada `UPDATE`. El lock global del commit no pesa a este
   volumen, pero el multitenant lo hereda.
4. **Las lecturas periódicas que no son trabajo también despiertan.** Las métricas de carga de la salida, cada minuto
   (`WhatsAppOutgoingBackgroundService.cs:222-227`), y las del asistente, cada 30 s, pasan a la vuelta de trabajo o a la
   limpieza.
5. **Medir con lo que mira Azure:** las cuatro métricas por minuto para la tarifa quieta, y
   `WhatsAppAssistantLatencyIntegrationTests` para la latencia, antes y después. AV2 y AV6 ya lo piden; falta nombrar las
   cuatro métricas.

### 3.4 Una decisión tuya: la red de seguridad

Todos los sistemas reales que usan `LISTEN/NOTIFY` dejan un sondeo de respaldo: River cada 1 s, Graphile Worker cada
2 s, GoodJob cada 10 s, y también Wolverine, MassTransit y Hangfire. Lo usan por tres motivos:

| Motivo | Cómo lo cubre el ADR 0038 |
|---|---|
| Avisos perdidos mientras no se escuchaba | Revisa al arrancar y al reconectar |
| Trabajo con hora futura, que ningún aviso dispara | Programa la hora exacta |
| Un error de programación: algo que guarda trabajo sin avisar, o una hora mal calculada | No lo cubre: ese mensaje queda trabado hasta el próximo reinicio, sin que nadie se entere |

El tercero se cubre de una de dos formas:
- **Sólo con tests:**
  - uno de arquitectura: toda entidad de trabajo, registrada con su aviso y su hora;
  - uno de integración por cola: guardar despierta al worker sin avanzar el reloj.

  No suma ninguna consulta, pero un caso que el test no prevé se escapa.
- **Con los tests más un control colgado de la limpieza que ya corre cada 15 minutos o más.** Esa vuelta ya despierta
  hoy; si además encuentra trabajo vencido sin reservar, despierta al worker y deja un Warning. No suma despertares ni
  cambia la tarifa quieta. Es el respaldo de los demás, pero cada 15 minutos y con aviso en el log.

**Mi recomendación es la segunda,** porque convierte un error silencioso en un Warning sin costo. Choca con la letra de
«nada de repasos por las dudas», pero no con su motivo, que es el costo y la demora. Si preferís la primera, el ADR queda
como está.

## 4. Pedido para Antigravity

Está en [AB-289](https://ezequielellena0003.atlassian.net/browse/AB-289), dentro de la épica AB-9, con las etiquetas
`antigravity` e `investigacion`. Pide lo mismo que este informe, sin la recomendación, y le prohíbe leer este archivo
para que su lectura sea independiente. Entrega en `docs/reviews/2026-12-06-antigravity-mensajeria.md`, sin tocar
código.

<details>
<summary>El texto del pedido</summary>

**Pedido para Antigravity.** Copiá todo este texto en una conversación nueva.

#### Contexto

Trabajás en el back de ArquitecturaBase, `C:\Users\ezequ\source\repos\ArquitecturaBase` (.NET 10, Aspire 13 y
PostgreSQL). También mirás su hermano multitenant, `C:\Users\ezequ\source\repos\ArquitecturaBaseMutitenant`. Es una
plantilla genérica, de ningún rubro.

Hoy cada empresa tiene su propia instalación en Azure:

- una Container App en el plan de consumo, con 0,5 vCPU, 1 GiB y una réplica siempre prendida;
- PostgreSQL Flexible Server B1MS;
- Redis en un contenedor.

El multitenant va a tener muchas empresas en una sola instalación.

Lo que sale del sistema (WhatsApp, correo, Jira, ARCA y la IA) se guarda en tablas de la base, dentro de la transacción
del caso de uso. Después lo mandan workers del mismo proceso. El 6/12 se midió en Azure:

- **Las consultas:** unos diez workers le preguntan a la base cada 0,5 a 2 s si hay trabajo.
- **El costo:** sin gente, la Api usa unos 0,05 núcleos y recibe unos 20 KB/s, así que Azure la cobra como activa las 24
  horas. La tarifa quieta pide menos de 0,01 núcleos y menos de 1.000 B/s. La diferencia es de unos USD 27 por mes por
  instalación.
- **El log:** esas consultas escribían unos 0,33 GB de log por día, que se bajaron por configuración.
- **La demora:** el 21/10, con la IA simulada, un texto recibido por WhatsApp tardaba 6,56 s en salir.

El titular lo considera un error de diseño. No quiere workers que pregunten «por las dudas», y antes de seguir quiere
saber qué se hace en proyectos reales. Ese mismo día se escribió el ADR 0038 (los workers esperan un aviso de
PostgreSQL, con LISTEN/NOTIFY), y su primer corte quedó en pausa.

**Tu papel: investigador independiente.** No programás. Otra investigación hace lo mismo por su lado y no tenés que
leerla: no abras `docs/reviews/2026-12-06-mensajeria-alternativas.md`.

Si algo no cierra, frená y avisale al titular.

#### Premisas de la plantilla (no se discuten)

Leé entera `docs/architecture/premisas-de-la-plantilla.md`. Las que más pesan acá:

- **La cola en la base** (ADR 0015): lo que sale se guarda cifrado, en la transacción del caso de uso. Nada sale sin el
  commit, y un reinicio no pierde lo pendiente.
- **Robustez proporcional al efecto** (ADR 0018): lo de afuera se reserva, se hace y se confirma. Lo incierto no se
  repite a ciegas.
- **Una sola forma de guardar** (ADR 0001). El recorrido es controller → servicio → repositorio, sin handlers,
  mediadores ni Minimal APIs de negocio (`AGENTS.md`). Una biblioteca que pida otra estructura necesita un ADR.
- **Producto genérico:** ni el informe ni el repo nombran clientes ni datos de una instalación.
- **Una instalación de Azure por empresa** hasta que esté el multitenant.

#### Qué leer

Por tu cuenta sólo leés el `AGENTS.md` de la raíz, así que leé cada uno de estos.

En ArquitecturaBase:

- `AGENTS.md` y `docs/AGENTS.md`.
- `src/ArquitecturaBase.Api/AGENTS.md` y `src/ArquitecturaBase.Api/Modules/WhatsApp/AGENTS.md`.
- `src/ArquitecturaBase.Application/AGENTS.md`, `src/ArquitecturaBase.Application/Services/AGENTS.md`,
  `src/ArquitecturaBase.Application/Modules/WhatsApp/AGENTS.md` y
  `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/AGENTS.md`.
- `src/ArquitecturaBase.Infrastructure/AGENTS.md`, `src/ArquitecturaBase.Infrastructure/Delivery/AGENTS.md`,
  `src/ArquitecturaBase.Infrastructure/Emails/AGENTS.md` y `src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md`.
- `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/AGENTS.md`,
  `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/AGENTS.md` y
  `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Workers/AGENTS.md`.
- `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/AGENTS.md`,
  `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/AGENTS.md`,
  `src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/AGENTS.md` y
  `src/ArquitecturaBase.Infrastructure/Modules/Arca/AGENTS.md`.
- `src/ArquitecturaBase.AppHost/AGENTS.md`.
- `tests/ArquitecturaBase.ArchitectureTests/AGENTS.md` y `tests/ArquitecturaBase.Api.IntegrationTests/AGENTS.md`.

En el multitenant:

- `AGENTS.md`.
- `src/ArquitecturaBaseMultitenant.Api/AGENTS.md` y `src/ArquitecturaBaseMultitenant.Api/Modules/WhatsApp/AGENTS.md`.
- `src/ArquitecturaBaseMultitenant.Application/AGENTS.md`,
  `src/ArquitecturaBaseMultitenant.Application/Services/Messaging/AGENTS.md`,
  `src/ArquitecturaBaseMultitenant.Application/Modules/WhatsApp/AGENTS.md` y
  `src/ArquitecturaBaseMultitenant.Application/Modules/Assistant/AGENTS.md`.
- `src/ArquitecturaBaseMultitenant.Domain/Messaging/AGENTS.md`.
- `src/ArquitecturaBaseMultitenant.Infrastructure/AGENTS.md`,
  `src/ArquitecturaBaseMultitenant.Infrastructure/BackgroundJobs/AGENTS.md`,
  `src/ArquitecturaBaseMultitenant.Infrastructure/Messaging/AGENTS.md`,
  `src/ArquitecturaBaseMultitenant.Infrastructure/Modules/Assistant/AGENTS.md` y
  `src/ArquitecturaBaseMultitenant.Infrastructure/Modules/WhatsApp/AGENTS.md`.
- `src/ArquitecturaBaseMultitenant.AppHost/AGENTS.md`.

Las fuentes de ArquitecturaBase:

- Los ADR `docs/decisions/0001-transaccion-explicita-por-caso-de-uso.md`, `0015-colas-transaccionales-cifradas.md`,
  `0018-robustez-proporcional-al-efecto.md`, `0036-soporte-como-modulo-opcional.md` (el punto 5: el aviso en memoria y
  la revisión periódica) y `0038-los-workers-esperan-un-aviso.md`.
- En `docs/architecture/backend.md`, «Una sola forma de guardar» y «Colas transaccionales».
- En `docs/features/whatsapp.md`, «Espera del asistente y avisos locales — 2026-10-21», con la latencia medida, y
  «Avisos de reglas de formularios — Etapa 4, G6», con el orden de la salida.
- En `docs/plans/2026-11-27-produccion-por-cliente.md`, «Los workers esperan un aviso (AV, 2026-12-06)».
- `docs/deploy/provision-azure.sh`, líneas 228 a 248: las réplicas y las sondas de salud.

Las fuentes del multitenant:

- `docs/decisions/README.md`, por el ADR 0014.
- `docs/decisions/0066-lo-que-no-se-sabe-si-salio.md` y `docs/features/whatsapp.md`.
- En `docs/plans/2026-10-16-etapa-10-despliegue.md`, la decisión P1.

Por dónde entrar al código, sólo para no perder tiempo buscando:

- **WhatsApp:** `WhatsAppWebhookController`, `WhatsAppWebhookService`, `WhatsAppInboundSignal`,
  `WhatsAppInboundProcessor`, `AiAssistantBackgroundService`, `AiAssistantDispatchService`,
  `WhatsAppAssistantDispatchService`, `WhatsAppOutgoingBackgroundService`, `WhatsAppChatDispatchService` y
  `WhatsAppConversationRepository`.
- **Correo:** `EmailQueue`, `DurableMessageStore`, `DurableMessageSource`, `DeliveryQueueService` y
  `EmailBackgroundService`.
- **Formularios:** `FormActionRunRecorder`, `FormActionBackgroundService` y `FormActionEffectService`.
- **Multitenant:** `Outbox`, `OutboxDispatcher`, `OutboxDispatchStore`, `PeriodicWorker`, `AssistantTurnWorker`,
  `TenantJobRunner` y el `WhatsAppInboundProcessor` de ese repo.

#### Qué hacer

1. **Cómo funciona hoy, de punta a punta,** con `archivo:línea`:
   - un WhatsApp entrante y su respuesta;
   - un correo;
   - una acción de formulario;
   - lo mismo en el multitenant.

   Decí qué está bien y qué está mal.
2. **Las alternativas que se usan en sistemas reales,** con fuentes: documentación oficial y casos reales, cada uno con
   su URL.
   - outbox con sondeo bien hecho;
   - outbox con LISTEN/NOTIFY de PostgreSQL;
   - captura de cambios (replicación lógica o Debezium);
   - Azure Service Bus (sesiones por chat para el orden, mensajes programados para los reintentos, dead-letter);
   - colas de Storage con Azure Functions, o Container Apps Jobs con KEDA;
   - RabbitMQ;
   - las bibliotecas .NET: MassTransit con el outbox de EF Core, Wolverine sobre PostgreSQL, NServiceBus, Rebus, CAP,
     Hangfire y Quartz.

   Para cada una, estos criterios:
   - latencia;
   - costo por instalación en Azure, contando la tarifa quieta;
   - garantías: no perder, no duplicar, el orden por chat y el ritmo de 6 s por contacto que ya respeta la salida de
     WhatsApp;
   - operación;
   - desarrollo local con Aspire;
   - tests;
   - esfuerzo de pasar desde lo que hay.
3. **Una tabla comparativa** con esos criterios.
4. **Tu recomendación,** por separado:
   - para una instalación por empresa, como hoy;
   - para el multitenant, con muchas empresas en una instalación y un reparto justo entre ellas.

   Decí si el ADR 0038 queda, cambia o se reemplaza, y por qué.

#### Lo que podés correr y lo que no

- Leer el código y la documentación de los dos repos, y buscar en la web.
- `dotnet build ArquitecturaBase.slnx`. Si la app está levantada, agregá `--artifacts-path .artifacts/antigravity` y
  borrá esa carpeta al terminar.
- **No cambies nada** en `src/` ni en `tests/` de ninguno de los dos repos, tampoco para probar algo y volverlo atrás.
  Otras sesiones trabajan y commitean en estos mismos checkouts.
- No entres a Azure ni cambies nada de una instalación.
- No commitees ni hagas push.

#### Entrega

Escribí el informe en `docs/reviews/2026-12-06-antigravity-mensajeria.md` y no lo commitees. Lleva las cuatro partes de
arriba, y además:

- al principio, el commit que leíste de cada repo (`git log -1 --oneline`);
- cada dato de afuera, con su URL;
- lo verificado, separado de lo que inferís;
- al final, una sección **No pude verificar**.

Al terminar, contale al titular en pocos renglones tu recomendación y qué quedó sin mirar.

Este pedido es AB-289 en Jira. Relacionados: AB-271 (el costo del sondeo) y AB-288 (el ADR 0038).

</details>

## Fuentes

**El patrón outbox**
- [microservices.io: Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html) y
  [Polling publisher](https://microservices.io/patterns/data/polling-publisher.html).
- [Azure Architecture Center: Transactional Outbox](https://learn.microsoft.com/en-us/azure/architecture/databases/guide/transactional-outbox-cosmos).
- brandur: [Transactionally Staged Job Drains](https://brandur.org/job-drain) y
  [Postgres Job Queues & Failure By MVCC](https://brandur.org/postgres-queues).

**PostgreSQL, Npgsql y Azure Database for PostgreSQL**
- PostgreSQL: [NOTIFY](https://www.postgresql.org/docs/current/sql-notify.html) y
  [SELECT … SKIP LOCKED](https://www.postgresql.org/docs/current/sql-select.html#SQL-FOR-UPDATE-SHARE).
- Npgsql: [Listen/Notify](https://www.npgsql.org/doc/wait.html), [Keepalive](https://www.npgsql.org/doc/keepalive.html)
  y [Replication](https://www.npgsql.org/doc/replication.html).
- [PgBouncer: features](https://www.pgbouncer.org/features.html).
- Azure: [PgBouncer en Flexible Server](https://learn.microsoft.com/en-us/azure/postgresql/connectivity/concepts-pgbouncer),
  [replicación y decodificación lógica](https://learn.microsoft.com/en-us/azure/postgresql/flexible-server/concepts-logical)
  y [Load Balancer: TCP reset e idle timeout](https://learn.microsoft.com/en-us/azure/load-balancer/load-balancer-tcp-reset).
- Recall.ai: [Postgres LISTEN/NOTIFY does not scale](https://www.recall.ai/blog/postgres-listen-notify-does-not-scale), y
  el [hilo de pgsql-hackers](https://www.postgresql.org/message-id/3095599.1758644879%40sss.pgh.pa.us) sobre ese lock.

**Colas reales sobre PostgreSQL**
- Solid Queue: [Introducing Solid Queue](https://dev.37signals.com/introducing-solid-queue/) y su
  [README](https://github.com/rails/solid_queue).
- [River: client.go](https://raw.githubusercontent.com/riverqueue/river/master/client.go).
- [GoodJob: README](https://github.com/bensheldon/good_job).
- [Graphile Worker: configuración](https://worker.graphile.org/docs/config).
- [Oban.Notifiers.Postgres](https://oban.hexdocs.pm/Oban.Notifiers.Postgres.html).

**Captura de cambios**
- Debezium: [Outbox Event Router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)
  y [conector de PostgreSQL](https://debezium.io/documentation/reference/stable/connectors/postgresql.html).
- Shopify: [Capturing Every Change From Shopify's Sharded Monolith](https://shopify.engineering/capturing-every-change-shopify-sharded-monolith).

**Azure Container Apps**
- [Billing](https://learn.microsoft.com/en-us/azure/container-apps/billing) y
  [Understanding idle usage](https://techcommunity.microsoft.com/blog/appsonazureblog/understanding-idle-usage-in-azure-container-apps/4419197).
- [Scaling](https://learn.microsoft.com/en-us/azure/container-apps/scale-app) y
  [Jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs).
- [Precios minoristas de Container Apps en Central US](https://prices.azure.com/api/retail/prices?$filter=serviceName%20eq%20'Azure%20Container%20Apps'%20and%20armRegionName%20eq%20'centralus').
- [KEDA: escalador de PostgreSQL](https://keda.sh/docs/2.16/scalers/postgresql/).

**Azure Service Bus**
- [Sesiones](https://learn.microsoft.com/en-us/azure/service-bus-messaging/message-sessions),
  [mensajes programados](https://learn.microsoft.com/en-us/azure/service-bus-messaging/message-sequencing),
  [detección de duplicados](https://learn.microsoft.com/en-us/azure/service-bus-messaging/duplicate-detection),
  [Premium](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-premium-messaging) y
  [FAQ](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-faq).
- Emulador: [overview](https://learn.microsoft.com/en-us/azure/service-bus-messaging/overview-emulator) y
  [pruebas locales](https://learn.microsoft.com/en-us/azure/service-bus-messaging/test-locally-with-service-bus-emulator).
- [Guía de problemas del SDK .NET](https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/servicebus/Azure.Messaging.ServiceBus/TROUBLESHOOTING.md)
  y [guía de problemas de Service Bus](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-troubleshooting-guide).
- [Aspire: Azure Service Bus](https://aspire.dev/integrations/cloud/azure/azure-service-bus/azure-service-bus-host/).
- [Precios minoristas de Service Bus en Central US](https://prices.azure.com/api/retail/prices?$filter=serviceName%20eq%20'Service%20Bus'%20and%20armRegionName%20eq%20'centralus').

**Colas de Storage y Functions**
- [Disparador de colas de Storage](https://learn.microsoft.com/en-us/azure/azure-functions/functions-bindings-storage-queue-trigger)
  y [sus ajustes](https://learn.microsoft.com/en-us/azure/azure-functions/functions-bindings-storage-queue).
- [Functions en Container Apps](https://learn.microsoft.com/en-us/azure/azure-functions/functions-container-apps-hosting).
- [Precios minoristas de las colas de Storage](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20'centralus'%20and%20contains(meterName,'Operations')%20and%20contains(productName,'Queues')).

**RabbitMQ**
- RabbitMQ: [Consumers](https://www.rabbitmq.com/docs/consumers),
  [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues) y [Runtime](https://www.rabbitmq.com/docs/runtime).
- [rabbitmq-delayed-message-exchange](https://github.com/rabbitmq/rabbitmq-delayed-message-exchange).
- [CloudAMQP: precios](https://www.cloudamqp.com/pricing).
- [Aspire: RabbitMQ](https://aspire.dev/integrations/messaging/rabbitmq/rabbitmq-get-started/).

**Bibliotecas .NET**
- MassTransit:
  - el outbox: [patrón](https://masstransit.massient.com/documentation/patterns/transactional-outbox) y
    [configuración](https://masstransit.massient.com/documentation/configuration/middleware/outbox);
  - el [transporte SQL](https://masstransit.massient.com/documentation/transports/sql);
  - el código del aviso en el proceso: [EntityFrameworkScopedBusContext.cs](https://github.com/masstransit/masstransit/blob/develop/src/Persistence/MassTransit.EntityFrameworkCoreIntegration/EntityFrameworkCoreIntegration/EntityFrameworkScopedBusContext.cs)
    y [EntityFrameworkBusOutboxConfigurator.cs](https://github.com/masstransit/masstransit/blob/develop/src/Persistence/MassTransit.EntityFrameworkCoreIntegration/Configuration/Configuration/EntityFrameworkBusOutboxConfigurator.cs);
  - el [arnés de tests en uso](https://github.com/masstransit/masstransit/blob/develop/tests/MassTransit.EntityFrameworkCoreIntegration.Tests/ReliableMessaging/BusOutbox_Specs.cs);
  - la licencia: [anuncio de v9](https://masstransit.massient.com/introduction/v9-announcement) y
    [Milan Jovanović](https://milanjovanovic.tech/blog/mediatr-and-masstransit-going-commercial-what-this-means-for-you).
- Wolverine:
  - [durabilidad](https://wolverinefx.net/guide/durability/), [EF Core](https://wolverinefx.net/guide/durability/efcore/)
    y [PostgreSQL](https://wolverinefx.net/guide/durability/postgresql.html);
  - [particiones](https://wolverinefx.net/guide/messaging/partitioning.html);
  - [DurabilitySettings.cs](https://raw.githubusercontent.com/JasperFx/wolverine/main/src/Wolverine/DurabilitySettings.cs)
    y la [licencia](https://raw.githubusercontent.com/JasperFx/wolverine/main/LICENSE).
- NServiceBus: [outbox](https://docs.particular.net/nservicebus/outbox/),
  [outbox con SQL](https://docs.particular.net/persistence/sql/outbox),
  [transporte PostgreSQL](https://docs.particular.net/transports/postgresql/) y
  [precios](https://particular.net/pricing).
- Rebus: [outbox](https://github.com/rebus-org/Rebus/wiki/Outbox) y
  [PostgresqlTransport.cs](https://raw.githubusercontent.com/rebus-org/Rebus.PostgreSql/master/Rebus.PostgreSql/PostgreSql/Transport/PostgresqlTransport.cs).
- CAP: [configuración](https://cap.dotnetcore.xyz/user-guide/en/cap/configuration/) y
  [transacciones](https://cap.dotnetcore.xyz/user-guide/en/cap/transactions/).
- Hangfire: [precios](https://www.hangfire.io/pricing/),
  [PostgreSqlStorageOptions.cs](https://raw.githubusercontent.com/hangfire-postgres/Hangfire.PostgreSql/master/src/Hangfire.PostgreSql/PostgreSqlStorageOptions.cs)
  y [PostgreSqlJobQueue.cs](https://raw.githubusercontent.com/hangfire-postgres/Hangfire.PostgreSql/master/src/Hangfire.PostgreSql/PostgreSqlJobQueue.cs).
- [Quartz.NET: referencia de configuración](https://www.quartz-scheduler.net/documentation/quartz-3.x/configuration/reference.html).

**Multitenant y reparto justo**
- Microsoft: [Noisy Neighbor](https://learn.microsoft.com/en-us/azure/architecture/antipatterns/noisy-neighbor/noisy-neighbor)
  y [mensajería en soluciones multitenant](https://learn.microsoft.com/en-us/azure/architecture/guide/multitenant/approaches/messaging).
- Amazon SQS: [fair queues](https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-fair-queues.html)
  y [cómo funcionan](https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-fair-queues-detailed.html).
- Hatchet: [concurrencia](https://docs.hatchet.run/home/concurrency),
  [multi-tenant queues en Postgres](https://hatchet.run/blog/multi-tenant-queues) y
  [postgres-fair-queue](https://github.com/abelanger5/postgres-fair-queue).
- Inngest: [noisy neighbor](https://www.inngest.com/blog/fixing-multi-tenant-queueing-concurrency-problems) y
  [su cola](https://www.inngest.com/blog/building-the-inngest-queue-pt-i-fairness-multi-tenancy).
- [Temporal: Fairness](https://docs.temporal.io/design-patterns/fairness).
- [Trigger.dev: colas y concurrencia](https://trigger.dev/docs/queue-concurrency).
- [Evil Martians: Fair by design](https://evilmartians.com/chronicles/fair-by-design-orchestrating-background-jobs-in-ruby).
- [Holistics: cola multitenant en PostgreSQL](https://www.holistics.io/blog/how-we-built-a-multi-tenant-job-queue-system-with-postgresql-ruby/).

**WhatsApp Cloud API**
- [Overview: límite por par y reintentos](https://developers.facebook.com/docs/whatsapp/cloud-api/overview/).
- [Throughput](https://developers.facebook.com/documentation/business-messaging/whatsapp/throughput).
- [Códigos de error](https://developers.facebook.com/docs/whatsapp/cloud-api/support/error-codes/).
- [Messaging limits](https://developers.facebook.com/docs/whatsapp/messaging-limits/).

## No se pudo verificar

- **Lo estimado y lo pendiente de medir:**
  - las 13 transacciones por segundo son un estimado leído del código, no una medición;
  - cuánto de los 6,56 s del 21/10 es espera de workers;
  - si la Api queda quieta con el aviso (se mide en AV6), y si quedaría quieta con los receptores de Service Bus.
- **Datos de proveedores que no se confirmaron:**
  - el valor por defecto de `QueryDelay` de MassTransit y el precio final de su v9;
  - si una recepción vacía de Service Bus se cobra como operación;
  - la latencia de punta a punta de Service Bus y de RabbitMQ, que se da por milisegundos sin una cifra oficial;
  - si Azure restringe la replicación lógica en Burstable;
  - si la mejora del lock de `NOTIFY` llegó a una versión publicada de PostgreSQL;
  - el corte por inactividad propio de Container Apps: sólo hay hilos de Microsoft Q&A que hablan de 4 minutos;
  - los precios de CloudAMQP, que salen de un resumen de búsqueda;
  - las licencias de CAP y Quartz.NET.
- **Lo que no se leyó:**
  - los arneses de tests de Wolverine y NServiceBus;
  - la integración de cada biblioteca con Aspire 13;
  - el orden por clave de NServiceBus y de CAP.
