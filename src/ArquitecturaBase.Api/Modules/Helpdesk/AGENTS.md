# Soporte: borde HTTP

`HelpdeskApiRegistration` suma `Routing/ConditionalHelpdeskRouteConvention`, que con la conexión apagada saca del registro todos los controllers del namespace del módulo, como las rutas de WhatsApp: responden 404. Las rutas (`api/helpdesk/requests` y `api/helpdesk/limits`, con `helpdesk.request`) llegan con sus controllers en `Controllers` y sus contratos en `Contracts`, y cada una entra al inventario de `HelpdeskTestModule`.

Hereda las instrucciones de la Api. Su decisión es el [ADR 0036](../../../../docs/decisions/0036-soporte-como-modulo-opcional.md); las rutas, [Soporte](../../../../docs/features/soporte.md). No importar otros módulos.
