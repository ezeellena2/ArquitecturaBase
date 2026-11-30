# Soporte: módulo opcional

`HelpdeskInfrastructureRegistration` enlaza `HelpdeskOptions` con la sección `Helpdesk` de la configuración del host, que carga el despliegue (el token, como secreto); la validación al arrancar es de Application. [`Persistence`](Persistence/AGENTS.md) guarda el pedido y sus capturas y se registra siempre. Acá van, con su desarrollo, el cliente de Jira (REST v3, sin loggers ni reintentos automáticos de HTTP, como el de ARCA) y el worker del envío. Con el módulo apagado nadie llama a Jira.

Hereda las instrucciones del proyecto. Su decisión es el [ADR 0036](../../../../docs/decisions/0036-soporte-como-modulo-opcional.md); la regla, [Soporte](../../../../docs/features/soporte.md). No importar otros módulos.
