# Soporte: módulo opcional

Permisos y, desde el pedido, entidades y errores puros del módulo `Helpdesk`. `HelpdeskPermissions` declara `helpdesk.request` y `helpdesk.readall`, que incluye al primero (`Includes`). Sin dependencias, reloj global ni eventos. Los errores llevan el prefijo `Helpdesk.`.

Hereda las instrucciones del proyecto. Su decisión es el [ADR 0036](../../../../docs/decisions/0036-soporte-como-modulo-opcional.md); la regla, [Soporte](../../../../docs/features/soporte.md). No se llama `Support`, que ya usan los tests. No importar otros módulos. Actualizar mapa y fuentes con un cambio de responsabilidad.
