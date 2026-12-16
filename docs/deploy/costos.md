# Gasto por proyecto de OpenAI

El [servicio de costos](../../costs/AGENTS.md) es opcional, independiente de la imagen de las instalaciones. Responde a la API de cada instalación sólo por demanda. Para la pantalla y los permisos, ver [Consumo](../features/inteligencia-artificial.md).

## Alta

1. En OpenAI Platform, reservá un proyecto exclusivo por instalación. Guardá su clave de inferencia en la conexión de IA de esa instalación. Los cargos anteriores siguen en el proyecto original. La clave de consumo de la organización se crea una vez en Admin keys, Restricted, con sólo Usage API Scope en Read. Guardala directamente en un Key Vault dedicado.
2. En Entra registrá una aplicación de inquilino único, con URI de aplicación `api://<appId>`, tokens v1 y su entidad de servicio. No necesita permisos de Graph ni secreto. Cada API cliente debe tener una identidad administrada de sistema distinta.
3. Desde `costs/` ejecutá `npm ci`, `npm test` y construí con Docker usando sólo esta carpeta como contexto. Publicá la imagen por huella en Container Apps con HTTPS, puerto 8080 y escala de cero a dos réplicas. Asignale una identidad propia para leer el registro y únicamente el secreto de consumo mediante referencia a Key Vault.
4. Configurá en el servicio `TENANT` (GUID del inquilino), `AUDIENCE` (URI de aplicación completa), `OPENAI_USAGE_KEY` (referencia al secreto) y `PROJECTS` (pares `<principalId>:<project_id>` separados por coma). Usá el **object ID** de la identidad administrada de cada Container App. Verificá el mapeo al incorporar o recrear una instalación. No compartas proyectos ni uses el proyecto por defecto para repartir historial.
5. En el environment de GitHub de cada instalación, definí las variables públicas `AI_COSTS_ENDPOINT` (origen HTTPS sin barra final) y `AI_COSTS_AUDIENCE` (sólo el GUID de la aplicación). La próxima publicación las lleva a la API como `ArtificialIntelligence__Costs__Endpoint` y `ArtificialIntelligence__Costs__Audience`. Para desactivar la integración, retiralas juntas de GitHub y de la Container App. Las claves de administración y los identificadores de proyecto quedan fuera de las instalaciones.

## Verificación y rotación

Desde una instalación autorizada, la API obtiene con su identidad un token para `api://<appId>/.default`. El servicio valida firma, emisor, audiencia, vencimiento, inquilino e identidad. Sólo admite `GET /costs/yyyy-MM`. Sin token devuelve 401, con identidad ajena 403. Un pedido válido responde con `month`, `amountUsd` y `checkedAtUtc`. Contrastá el mes UTC y el filtro de proyecto con Platform. El proveedor puede publicar los cargos con demora.

La consulta a [Costs](https://developers.openai.com/api/reference/resources/admin/subresources/organization/subresources/usage/methods/costs) filtra y agrupa por proyecto. Un importe de otro proyecto, una página incompleta o un fallo de lectura dejan el gasto como no disponible. Nunca se usan los precios manuales para completar el reporte.

Para rotar, cargá la nueva versión del secreto en Key Vault, verificá que el servicio reciba la nueva versión y consultá desde una instalación antes de revocar la anterior. Al dar de baja una instalación, quitá su par del mapeo y revocá su clave de inferencia.
