# Soporte: pruebas de dominio

Reglas puras del módulo: los permisos y lo que incluye `helpdesk.readall`, y el pedido (`HelpdeskRequestTests`): largos, tipo, texto guardable y el título en una sola línea, capturas repetidas, lo que manda la pantalla (400) y lo que pone el servidor (lanza), la reserva vigente de otro dueño, la vencida que cuenta un intento incierto o un fallo y lleva a «No se pudo enviar» a un host que se cae siempre, la forma de la clave de Jira, la clave que no se pisa, la espera creciente con «No se pudo enviar» desde el 5.º intento y la recepción que suelta la reserva. Fechas explícitas, sin reloj. Sin EF, base ni proveedores.

Hereda las instrucciones del proyecto. Su decisión es el [ADR 0036](../../../../docs/decisions/0036-soporte-como-modulo-opcional.md). No importar otros módulos.
