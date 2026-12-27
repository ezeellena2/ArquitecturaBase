# ADR 0050. RabbitMQ y calendario por eventos

## Estado

Vigente. El 16/12/2026 se retiró el modo de transición del código. El [ADR 0058](0058-nada-se-despierta-solo-sin-gente.md) fija la premisa desde el 2026-12-27 y deja sin efecto los latidos de Hangfire en reposo.

## Decisión

RabbitMQ es el único transporte de la API y el AppHost. El desarrollo local usa 4.4.2. Son obligatorios un identificador estable por instalación y la URI AMQP. El arranque rechaza un transporte desconocido o la falta de configuración. Los avisos de negocio se registran por módulo. Un handler devuelve sólo el plazo de la próxima ronda o termina. La ruta define si la continuación conserva la clave inicial. La falta de conexión degrada la salud y conserva el trabajo confirmado en PostgreSQL. Configuración incoherente, origen equivocado y trabajo anterior sin drenar impiden el corte.

- El caso de uso sigue publicando por `IMessageOutbox`. La misma transacción que guarda el negocio inserta el aviso con sus identificadores en `dispatch.events`. El contenido sensible sigue con la protección que le aplica cada área. PostgreSQL entrega `NOTIFY` al confirmar. Una caída antes del commit revierte ambos.
- Cada host mantiene dos sesiones directas para el transporte. La que recibe alertas de cuarentena queda libre para atenderlas aun cuando la otra espera el liderazgo. Así se evita [retener las notificaciones de PostgreSQL](https://www.postgresql.org/docs/18/sql-notify.html) durante esa espera. Sólo el líder publica. El suplente espera el lock de sesión con una sola llamada a PostgreSQL. Si sigue esperando al minuto, [renueva la transacción](https://www.postgresql.org/docs/18/plpgsql-transactions.html) dentro del bloque para no [retener versiones antiguas](https://www.postgresql.org/docs/18/routine-vacuuming.html). La coordinación no lee trabajo ni ejecuta la recuperación hasta tomar el liderazgo. Al tomar el lock ejecuta `LISTEN`, recupera los avisos sin recibo, procesa páginas de 64 y espera en el socket. También atiende las notificaciones recibidas mientras leía una página. Una reserva de consumo depende de un lock de la sesión y de un token por intento. El procesamiento de negocio abre sus propios scopes.
- El nombre de cola incluye origen y versión. El cuerpo AMQP contiene sólo los 16 bytes de un identificador. Se usan colas quorum durables, mensajes persistentes, publicación obligatoria con confirmación y [entrega diferida de RabbitMQ 4.4](https://www.rabbitmq.com/docs/quorum-queues). El orden secuencial y las particiones de contacto se declaran en el módulo. Para un consumidor apagado la publicación conserva su destino. Un módulo retirado no registra sus consumidores.
- Cada fila completada es también el recibo de ese evento. Se guarda junto con la eventual continuación antes del ACK. El correo usa una cola secuencial de avisos intercambiables. Al cerrar una vuelta puede reutilizar otro aviso inmediato, idéntico, disponible y sin reservar. La entrega puede repetirse. Las reservas e incertidumbres del negocio siguen siendo necesarias cuando el proveedor alcanzó a ejecutar un efecto. La pérdida de la sesión permite retomar una entrega sin esperar la vigencia de un código de acceso. Las fallas inesperadas se reintentan con plazos definidos y al agotarse queda sólo el tipo. Un mensaje incompatible queda en cuarentena sin guardar su cuerpo. Una entrega posterior limpia hasta cuatro recibos de éxito de más de 30 días.
- El servidor pasivo de Hangfire conserva almacenamiento, panel, filtros y ejecución manual. Una tercera sesión por host elige al encargado del calendario. Dos triggers de las tablas del proveedor despiertan la agenda cuando cambia el trabajo. Se consulta la próxima fecha al iniciar, al recibir una señal o al vencer un plazo conocido. Se mantienen las purgas, los latidos y el vencimiento de estados. Los avisos de certificados, los catálogos y la sincronización de tickets sólo habilitan la agenda automática cuando hay demanda. La política guardada se respeta al ejecutar.
- El esquema técnico y sus funciones se versionan por migración. Sólo modifican el estado del transporte. El esquema de Hangfire lo crea su proveedor al iniciar. Se mantienen las rutas, permisos y operaciones de proveedores. Los contratos de seguimiento de IA incorporan el plazo del turno y el aviso SSE `ai.turn` para los cambios de etapa o estado.

- El alta de consumidores de una ruta particionada abre hasta ocho canales independientes por lote. Se declara lista la conexión después de registrar todas las suscripciones. El orden por partición y la capacidad del consumidor se mantienen.

### Espera de operaciones en curso

RabbitMQ entrega el trabajo durable y los vencimientos. Para interrumpir una llamada externa ya tomada por otra réplica se necesita despertar al dueño de esa llamada. La sesión que escucha alertas de PostgreSQL recibe también `dispatch_change` después del commit, incluso mientras AMQP se reconecta. Al recuperar la escucha cada réplica vuelve a validar sus operaciones activas. La señal es efímera. La reserva, la cancelación, el resultado y los plazos siguen en la base. El cierre vuelve a comprobar la reserva.

El navegador lee el estado al aceptar una operación y recibe cambios por SSE. El aviso sólo identifica la solicitud del propietario. Una reconexión, la vuelta a la pestaña o el vencimiento del plazo permite recuperar un cambio perdido. Ningún temporizador vuelve a buscar la respuesta periódicamente.

## Corte desde la versión anterior

El binario anterior queda a cargo de drenar las instalaciones que todavía tienen trabajo previo. La API actual no incluye sus paquetes ni selecciona una ruta de respaldo. El control SQL de la migración reconoce las tablas históricas para rechazar pendientes y bloquear nuevas inserciones por una versión vieja. No se eliminan datos del cliente. Una reversión exige el procedimiento de drenaje y volver al artefacto anterior.

## Nodo privado en la imagen de Azure

Con una réplica permanente por instalación, la imagen arranca un nodo privado junto a la API. Esto permite usar la capacidad existente sin compartir credenciales, colas ni un directorio de datos entre revisiones. El líder publica en su nodo y debe tener todos los consumidores de la instalación. El relevo usa el lock y la recuperación de PostgreSQL. Una revisión compatible espera las suscripciones antes de recibir tráfico, sin exigir liderazgo para declararse lista. El disco del nodo sirve durante el reinicio del proceso. Al reemplazar la réplica se reconstruyen los avisos pendientes desde la base. Esta disposición no aporta alta disponibilidad ni reparte una cola entre varias réplicas.

## Límites

El cambio exige una ventana con escritores detenidos y catálogo compatible entre réplicas. Un nodo descartable no acredita tolerancia a pérdida del clúster. Se necesita validar restauración, capacidad, permisos, retención, desfase de relojes, replicación y conectividad directa a PostgreSQL en cada entorno. Una entrega confirmada cuyo broker desaparece se reconstruye al retomar el liderazgo desde la base conservada. La pérdida simultánea de ambos almacenes requiere restaurar las copias.

[Procedimiento de corte, vuelta y medición](../guides/mensajeria-rabbitmq.md).
