# Servicio de costos

Proceso independiente del producto. Sólo acepta la identidad de una instalación autorizada en Entra y un mes UTC. El servidor resuelve los adaptadores de cada identidad en `reports.mjs`. OpenAI filtra por proyecto y OpenRouter por UUID de workspace. Ante una falla parcial se conserva el otro reporte. Nunca se usa el saldo general como consumo. La credencial de lectura pertenece al servicio y nunca se registra. Probá con `npm ci` y `npm test` en esta carpeta, sin llamadas a proveedores. Ver [operación](../docs/deploy/costos.md).
