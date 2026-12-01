# Soporte: piezas de prueba de integración

`copy-helpdesk-http-fixtures.ps1` copia al front (`src/test/fixtures/helpdesk-http`) los ejemplos que exportan `HelpdeskRequestEndpointsTests` (el alta, `helpdesk-request-accepted`, y los topes, `helpdesk-limits`) y `HelpdeskRequestListTests` (`helpdesk-requests-mine` y `helpdesk-requests-all`), con su procedencia (los dos tests fuente con su hash), como `TestFeatures/Files/copy-http-fixtures.ps1`. Se corre después de los tests con `FORM_RESPONSES_HTTP_OUTPUT` apuntando a una carpeta, que se le pasa como `-SourceDirectory`. Retirar junto con el módulo.

Hereda [TestFeatures](../../AGENTS.md) y [las pruebas de Soporte](../../../Modules/Helpdesk/AGENTS.md). Su decisión es el [ADR 0036](../../../../../docs/decisions/0036-soporte-como-modulo-opcional.md). No importar otros módulos.
