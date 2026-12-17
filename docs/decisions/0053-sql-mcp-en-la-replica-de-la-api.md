# ADR 0053 · SQL MCP Server en la réplica de la API

## Estado

Aceptada el 17/12/2026 por el titular para el despliegue de [AB-352](../plans/2026-12-17-ab-352-herramientas-del-asistente.md). La publicación de herramientas y el acceso por usuario siguen pendientes.

## Contexto

La API ya usa un cliente de Cloudflare por destino SQL, ligado a la interfaz local de su réplica. [Azure Container Apps](https://learn.microsoft.com/azure/container-apps/containers) comparte la red entre contenedores de una misma réplica. El [piloto anterior](0052-piloto-sql-mcp-server.md) iniciaba DAB en la API por consulta y fue retirado.

## Decisión

Ejecutar la imagen oficial de SQL MCP Server de Microsoft (DAB) en un contenedor opcional y persistente en la misma Container App que la API y el cliente del túnel elegido. Conservar un único ingreso HTTPS a la API y limitar DAB a `127.0.0.1:8090` dentro de la réplica.

## Consecuencias

- Cada réplica que se inicia tiene su propio DAB y reutiliza el puerto del túnel. Comparten escalado y revisión. La API conserva su imagen, sus comprobaciones de salud y su puerto.
- La réplica es el límite de confianza. Solo se admiten contenedores de confianza. DAB solo debe poder leer los datos aprobados. La API tendrá que exigir autorización por recurso y herramienta antes de ofrecer el acceso de gestión. El cliente remoto genérico mantiene el [ADR 0042](0042-conexiones-mcp-gobernadas-para-el-asistente.md).
- Si el túnel tarda, DAB reintenta el arranque sin depender de una consulta de usuario. La salud de la API no certifica la disponibilidad de SQL. Ver [operación y reversión](../deploy/sql-mcp.md).
- AB-357 se gestiona aparte. Se conserva el requisito de red del [ADR 0041](0041-bases-externas-de-solo-lectura-por-tunel.md) para conectar datos reales.

## Alternativas descartadas

Una Container App separada exigiría otra entrada local al túnel. Abrir un puerto TCP compartido ampliaría la exposición de SQL. Incluir DAB en la imagen de la API volvería a acoplar ambas distribuciones.
