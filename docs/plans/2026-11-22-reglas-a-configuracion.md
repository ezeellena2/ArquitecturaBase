# Reglas fijas a Configuración: lo que queda

Inventario del 2026-11-22, condensado el 2026-11-26. Lo decidido y programado (TO1-A y RC1-A a RC7-B, en `main` el 22 y el
23/11) está en la [regla general](../architecture/backend.md#reglas-de-negocio-en-configuración-2026-11-22) y en cada feature;
el inventario completo y las decisiones se recuperan desde la [procedencia](../history/README.md#cierre-del-2026-11-26).

## Elegido, sin programar

- **Los topes diarios de la IA, en pantalla** (RC5, O35; AB-32): **LU1-A**, elegida por el titular el 2026-12-26
  ([diseño](../../../ArquitecturaBaseFront/docs/design/limites-de-uso-ia.md)). Va después de la segunda publicación de AB-352. Hoy se
  elige sólo el de Inicio (`homeDailyQuota`); los demás salen de `AiAssistantLimits`. En el back:
  - Se guardan cuatro números con la conexión: consultas (10 por persona y 100 de toda la empresa) y fotos y PDF (10 y 50).
  - El valor de `appsettings` pasa a ser el inicial y deja de ser el techo, porque el negocio paga su propia clave. El máximo es de
    1.000 consultas y 500 fotos y PDF por día, y el de cada persona no supera el de la empresa.
  - El de consultas por persona vale igual en Inicio y en los demás canales, que se siguen contando por separado.
  - La lectura de la conexión suma lo que la empresa usó hoy.
  - WhatsApp contesta `AssistantLimitReached` cuando el motor rechaza una consulta por cupo (`Ai.Assistant.QuotaExceeded`). Hoy
    contesta `AssistantRetry`, como si fuera una falla (`WhatsAppAssistantReplyPolicy`).

## Propuestas sin decidir

- **Duraciones fijas en el código: descartada el 2026-12-25 (AB-50).** Los rate limits de Formularios, la cookie de sesión y los
  tokens, y el minuto entre dos invitaciones quedan en el código: son valores técnicos que nadie necesitó cambiar.
- **La moneda de los comprobantes de ARCA** (RC7-B; AB-106, cerrado el 2026-12-26): hoy siempre pesos (`ArcaVoucherRequestPolicy.Pesos`); espera a que un
  cliente la pida, porque necesita la cotización de ARCA y el PDF.
