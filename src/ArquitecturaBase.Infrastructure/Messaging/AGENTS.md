# Messaging, RabbitMQ y el outbox de la unidad de trabajo

RabbitMQ es el único transporte. Rige el [ADR 0050](../../../docs/decisions/0050-rabbitmq-y-calendario-por-eventos.md). Cada módulo declara sus señales con `AddDispatch`, también si el proveedor está apagado. Preservá el origen, la partición, los identificadores y el recibo antes del ACK. Las únicas lecturas para encontrar avisos se disparan por arranque, reconexión o señal de PostgreSQL. Verificá el [reposo con terceros](../../../docs/guides/mensajeria-rabbitmq.md).

## Al modificar

- Esperá el arranque del host con `WaitForStartupAsync(stoppingToken)`. Si devuelve `false`, la parada llegó primero y el servicio sale sin recuperar pendientes. Cada servicio conserva su propia recuperación.

- Publicá por `IMessageOutbox` dentro de la unidad de trabajo. El commit confirma los datos y el aviso y despierta al publicador. Los arranques de recuperación usan `StartupSignal`.
- Un mensaje lleva sólo ids, enums o números. El handler público sellado recibe una interfaz de servicio. `AddNotification` registra una acción sin continuación. Con `AddDispatch`, el plazo nulo termina la ronda, cero la continúa y un plazo positivo programa la próxima entrega.
- Una ruta particionada mantiene estable la clave. No reutilices una señal lista si los mensajes no son intercambiables. Conservá recibos, confirmaciones y reintentos ante desconexiones.
- La sesión de alertas escucha también `dispatch_change`. Los módulos registran `IDispatchSignalReceiver` para despertar esperas activas después del commit. Mantenela independiente de los reintentos AMQP. Una señal efímera nunca sustituye una entrega durable.
- El cliente AMQP pertenece a esta carpeta. Los errores nunca incluyen texto de terceros. Los controles están en `MessagingBoundaryTests` y la integración de mensajería.
