# Gasto por instalación y proveedor

El [servicio de costos](../../costs/AGENTS.md) es opcional, independiente de la imagen de las instalaciones. Responde a la API de cada instalación sólo por demanda. Para la pantalla y los permisos, ver [Consumo](../features/inteligencia-artificial.md).

## Alta

1. Para el adaptador directo de OpenAI, en OpenAI Platform, reservá un proyecto exclusivo por instalación. Guardá su clave de inferencia en la conexión de IA de esa instalación. Los cargos anteriores siguen en el proyecto original. La clave de consumo de la organización se crea una vez en Admin keys, Restricted, con sólo Usage API Scope en Read. Guardala directamente en un Key Vault dedicado.
2. En Entra registrá una aplicación de inquilino único, con URI de aplicación `api://<appId>`, tokens v1 y su entidad de servicio. No necesita permisos de Graph ni secreto. Cada API cliente debe tener una identidad administrada de sistema distinta.
3. Desde `costs/` ejecutá `npm ci`, `npm test` y construí con Docker usando sólo esta carpeta como contexto. Publicá la imagen por huella en Container Apps con HTTPS, puerto 8080 y escala de cero a dos réplicas. Después de cinco minutos sin pedidos queda sin réplica y el primero tarda unos 21 s en despertarlo (medido el 2026-12-21); la Api lo espera hasta 45 s, y Consumo muestra la tabla de la IA mientras tanto (AB-441). Asignale una identidad propia para leer el registro y únicamente el secreto de consumo mediante referencia a Key Vault.
4. Configurá en el servicio `TENANT` (GUID del inquilino), `AUDIENCE` (URI de aplicación completa), `OPENAI_USAGE_KEY` (referencia al secreto) y `PROJECTS` (pares `<principalId>:<project_id>` separados por coma). Usá el **object ID** de la identidad administrada de cada Container App. Verificá el mapeo al incorporar o recrear una instalación. No compartas proyectos ni uses el proyecto por defecto para repartir historial.
5. En el environment de GitHub de cada instalación, definí las variables públicas `AI_COSTS_ENDPOINT` (origen HTTPS sin barra final) y `AI_COSTS_AUDIENCE` (sólo el GUID de la aplicación). La próxima publicación las lleva a la API como `ArtificialIntelligence__Costs__Endpoint` y `ArtificialIntelligence__Costs__Audience`. Para desactivar la integración, retiralas juntas de GitHub y de la Container App. Las claves de administración y los identificadores de proyecto quedan fuera de las instalaciones.

## OpenRouter con créditos

Activá cada adaptador por separado o ambos para la misma identidad. Para usar únicamente OpenRouter omití `PROJECTS` y `OPENAI_USAGE_KEY`. Los datos de clientes van en configuración privada.

1. Creá un workspace independiente por instalación. Mantené separado el predeterminado. Las claves normales del espacio sirven para inferencia. En la configuración de IA seleccioná el proveedor compatible con OpenAI, la base `https://openrouter.ai/api/v1` y un modelo que admita las herramientas del asistente. Probá catálogo, respuesta y capacidades específicas antes de migrar el tráfico. El tipo de modelo no determina el origen del gasto.
2. En la organización generá una Management Key con sólo `analytics:read`. Guardala en el vault y concedé al servicio central lectura únicamente sobre ese secreto. Usá su referencia como `OPENROUTER_USAGE_KEY`. No colocar esa clave en las empresas.
3. En el servicio central definí `OPENROUTER_WORKSPACES` como objeto JSON por identidad. La forma de ejemplo es `{"00000000-0000-4000-8000-000000000001":{"id":"00000000-0000-4000-8000-000000000002","name":"Ejemplo"}}`. Cada ID y cada etiqueta se usa una sola vez. Al renombrar el espacio, actualizá el mapeo. El filtro usa el UUID y el lector comprueba la etiqueta o el UUID de las filas.
4. Validá el gasto con el panel de ese espacio y el mismo período UTC. El [contrato de Analytics](https://openrouter.ai/openapi.json) permite consultar `credits_usage` en `POST /api/v1/analytics/query`. Excluí BYOK, recargas, impuestos y comisiones de compra. El saldo corresponde al titular. La rotación de la clave de inferencia en el mismo espacio conserva la atribución del historial.
5. Para construir el servicio usá `docker build -t project-costs:local costs` desde la raíz. Antes de cambiar la revisión conservá la huella anterior y su configuración para revertir. Si falla un reporte, comprobá permisos, fecha y mapeo en el panel. No imprimas la respuesta completa ni las claves.

## Verificación y rotación

Desde una instalación autorizada, la API obtiene con su identidad un token para `api://<appId>/.default`. El servicio valida firma, emisor, audiencia, vencimiento, inquilino e identidad. Sólo admite `GET /costs/yyyy-MM`. Sin token devuelve 401, con identidad ajena 403. Un pedido válido responde con `month`, `reports` y `checkedAtUtc`. Cada reporte identifica `provider` y `amountUsd`. El campo superior `amountUsd` conserva únicamente el importe de OpenAI. Contrastá el mes UTC y el filtro de proyecto con Platform. El proveedor puede publicar los cargos con demora.

La consulta a [Costs](https://developers.openai.com/api/reference/resources/admin/subresources/organization/subresources/usage/methods/costs) filtra y agrupa por proyecto. Un importe de otro proyecto, una página incompleta o un fallo de lectura dejan el gasto como no disponible. Nunca se usan los precios manuales para completar el reporte.

Para rotar, cargá la nueva versión del secreto en Key Vault, verificá que el servicio reciba la nueva versión y consultá desde una instalación antes de revocar la anterior. Al dar de baja una instalación, quitá su par del mapeo y revocá su clave de inferencia.
