# ADR 0049. Cero consultas de descubrimiento en reposo

## Estado

**Reemplazada por el [ADR 0058](0058-nada-se-despierta-solo-sin-gente.md) el 2026-12-27**, que la extiende de las consultas a todo lo que se despierta solo. Había sido aceptada el 2026-12-15 y reemplaza el criterio de sondeo en reposo de los puntos 6 y 8 del [ADR 0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md).

## Contexto

Cada instalación mantiene actividad periódica aun con las colas vacías. Los controles sobre el código propio dejan fuera las consultas internas de las bibliotecas.

## Decisión

**En ausencia de trabajo, deben existir cero consultas periódicas destinadas a descubrir trabajo pendiente, incluidas las realizadas internamente por dependencias de terceros.**

## Consecuencias

Al elegir o actualizar una dependencia, verificá qué consultas ejecuta en reposo. Antes de retirar un mecanismo de recuperación, comprobá que el último trabajo confirmado se procese tras una caída aunque no haya otra solicitud. La [arquitectura del backend](../architecture/backend.md#trabajo-en-reposo) detalla el alcance y los desvíos actuales.

## Alternativas descartadas

- Espaciar las consultas mantiene el sondeo en cada instalación.
- Revisar sólo los servicios propios deja sin verificar las consultas de terceros.
