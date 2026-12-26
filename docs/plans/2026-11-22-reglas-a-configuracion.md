# Reglas fijas a Configuración: lo que queda

Inventario del 2026-11-22, condensado el 2026-11-26. Lo decidido y programado (TO1-A y RC1-A a RC7-B, en `main` el 22 y el
23/11) está en la [regla general](../architecture/backend.md#reglas-de-negocio-en-configuración-2026-11-22) y en cada feature;
el inventario completo y las decisiones se recuperan desde la [procedencia](../history/README.md#cierre-del-2026-11-26).

## Para decidir

- **Los cupos de la IA por persona, en pantalla** (RC5, O35): consultas y lecturas por persona y día (10 y 10; por
  instalación, 100 y 50, `AiAssistantLimits`) siguen en `appsettings`. Propuesta: Configuración › IA con el valor de
  `appsettings` como techo, porque el negocio paga su propia clave.

## Propuestas sin decidir

- **Duraciones fijas en el código: descartada el 2026-12-25 (AB-50).** Los rate limits de Formularios, la cookie de sesión y los
  tokens, y el minuto entre dos invitaciones quedan en el código: son valores técnicos que nadie necesitó cambiar.
- **La moneda de los comprobantes de ARCA** (RC7-B; AB-106, cerrado el 2026-12-26): hoy siempre pesos (`ArcaVoucherRequestPolicy.Pesos`); espera a que un
  cliente la pida, porque necesita la cotización de ARCA y el PDF.
