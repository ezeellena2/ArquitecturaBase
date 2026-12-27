# ADR 0058. Sin gente usando la app, nada se despierta solo

## Estado

**Aceptada**, 2026-12-27 (AB-373). Reemplaza al [ADR 0049](0049-cero-consultas-de-descubrimiento-en-reposo.md) y deja sin efecto los latidos de Hangfire en reposo que conservaba el [ADR 0050](0050-rabbitmq-y-calendario-por-eventos.md). El código todavía tiene [desvíos](../architecture/backend.md#trabajo-en-reposo).

## Contexto

El 0049 prohibía las consultas periódicas que buscan trabajo pendiente, y las pruebas lo cuidan mirando las esperas del código propio y el SQL en reposo. Por ahí se coló un reloj que no consulta nada: cada limitador de pedidos de .NET se despierta diez veces por segundo, haya o no gente, para reponer cupos y olvidar direcciones. Un servidor vacío con seis limitadores se despierta unas 59 veces por segundo; sin ellos, menos de 3. Así, una instalación sin gente no baja a la tarifa de reposo de Azure.

## Decisión

**Sin gente usando la app, nada se despierta solo: ni una consulta, ni una evaluación, ni un reloj, tampoco el que trae adentro una dependencia.** Lo que haya que reponer, vencer o limpiar se hace al entrar un pedido o al llegar un evento.

Queda sólo lo que la mantiene lista para el próximo pedido: la pregunta de salud de la plataforma, el pulso del servidor web y el de las conexiones abiertas con PostgreSQL, Redis y RabbitMQ.

Ninguna protección se saca para cumplirla. Un límite conserva sus números y su respuesta; cambia sólo cuándo repone.

## Consecuencias

- Al elegir o actualizar una dependencia se mira qué despierta en reposo, aunque no consulte nada.
- Un trabajo con horario corre solo si un administrador lo dejó en Automático.
- Antes de retirar un mecanismo de recuperación, comprobá que el último trabajo confirmado se procese tras una caída aunque no haya otra solicitud.
- Cambiar un límite toca la puerta del ingreso: lleva una prueba de que cada ruta limitada sigue limitada y un ataque simulado con el mismo resultado que antes.
- Se comprueba con la app entera y sin gente. El techo es la tarifa de reposo de Azure: menos de 0,01 vCPU.

## Alternativas descartadas

- Sacar los límites deja sin freno a quien prueba códigos o inunda la app.
- Espaciar los relojes o las consultas los mantiene en cada instalación.
- Bajar sólo la espera activa de los hilos (`UnfairSemaphoreSpinLimit`): se midió y no alcanza sin sacar los relojes.
- Mirar sólo el código propio o sólo el SQL es lo que dejó pasar estos relojes.
