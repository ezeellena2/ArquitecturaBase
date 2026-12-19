# Delivery: reserva, vueltas y finalización

Cada método que escribe abre un límite `IUnitOfWork`. La reserva y limpieza vencida usan el repositorio; no se llama al proveedor externo dentro del límite. `EmailDeliveryRoundService` conduce una vuelta por aviso de RabbitMQ (`EmailDeliveryPending`): invoca `IEmailDeliveryProcessor`, consulta la próxima entrega con `IDeliveryReader`, espera en memoria sólo los tramos cortos (≤ 5 s) y devuelve los mayores para que el handler los programe. `EmailDeliveryService` anota en la invitación lo que el procesador hizo con su correo, bajo el lock de invitaciones de la cuenta (N5 y N8); un correo sin invitación no abre nada.

`DeliveryRoundTiming.Calculate` calcula cuánto esperar en memoria y qué plazo devolver al despachador. Cada servicio define su umbral y realiza la espera cancelable con su `TimeProvider`.

Referencia: [colas transaccionales](../../../../docs/architecture/backend.md#colas-transaccionales).
