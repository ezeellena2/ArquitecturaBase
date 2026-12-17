# SQL MCP Server y el túnel compartido

El [provisionador](provision-azure.sh) admite un contenedor `sql-mcp` por réplica, separado de la API, según el [ADR 0053](../decisions/0053-sql-mcp-en-la-replica-de-la-api.md). Es optativo. La API controla el acceso HTTPS a [Gestión](../features/mcp.md#dos-recursos-publicados-para-claude). Activar un perfil de DAB por sí solo mantiene las lecturas privadas.

## Antes de activar

1. Usá una instalación de prueba con un [túnel verificado](../guides/conectar-base-externa-por-tunel.md). Confirmá el puerto en la réplica con tráfico y la identidad del servidor SQL. Para datos reales sigue vigente el requisito de red del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md), seguido por separado en AB-357.
2. Confirmá que la API sea el primer contenedor y conserve el ingreso en 8080. Reservá 0,5 CPU y 1 GiB adicionales por réplica para DAB. Sumá el resto de los contenedores y revisá el tamaño y el costo de la instalación. La API y DAB comparten red local y ciclo de revisión. No admitas contenedores de terceros en la réplica.
3. Prepará una cuenta SQL de solo lectura con acceso al catálogo que corresponda a la instalación. Verificá los permisos efectivos, el certificado y la visibilidad de objetos. Todos los titulares de `mcp.query` pueden consultar el catálogo completo que exponga DAB. No uses esa cuenta común para datos que requieran segregación personal.
4. Asigná una versión nueva al perfil, por ejemplo `14330-v1`. El primer número es el puerto que ya atiende `cloudflared`. Creá en esa Container App los tres secretos de la tabla con los valores privados de esa instalación. Usá el administrador de secretos o referencias a Key Vault. No guardes los valores en Git, en los argumentos del provisionador ni en su salida.

| Nombre de ejemplo | Valor privado |
|---|---|
| `sql-mcp-config-14330-v1` | Contenido de una copia privada de [sql-mcp.example.json](sql-mcp.example.json), ajustando las entidades y vistas permitidas. Conservá `@env('SQL_MCP_CONNECTION')`, el modo de producción, la lectura y las restricciones de las interfaces. |
| `sql-mcp-cert-14330-v1` | Certificado público PEM exacto de SQL Server, con los saltos de línea originales y sin clave privada. |
| `sql-mcp-db-14330-v1` | Cadena de conexión de la cuenta de lectura para el puerto elegido, con cifrado y certificado fijado. Usá un constructor de cadenas de SqlClient para escapar los valores. |

Formato de referencia de la cadena, con valores ficticios y el puerto del ejemplo.

```text
Server=tcp:127.0.0.1,14330;Database=<base>;User ID=<lector>;Password=<clave>;Encrypt=True;TrustServerCertificate=False;Server Certificate=/etc/ab-sql-mcp/sql.pem;Connect Timeout=3;ConnectRetryCount=0
```

El provisionador valida el puerto local y la existencia de las referencias. No descarga ni inspecciona los valores de estos secretos. Verificá en la configuración privada que coincidan el puerto del perfil y el de la cadena. El contenedor recibe solo su variable de conexión y su [volumen de secretos](https://learn.microsoft.com/azure/container-apps/manage-secrets) con `dab-config.json` y `sql.pem`. No necesita el token de Cloudflare. El ejemplo usa lectura anónima dentro de la réplica. No publiques DAB, no envíes su URL a Claude y no agregues una excepción de loopback a Conexiones MCP.

## Aplicar, comprobar y revertir

En una [reaplicación del provisionador](README.md#cambiar-una-configuración), conservá las variables propias de la instalación. Agregá estas tres al entorno de la corrida autorizada.

```bash
export MODULES_EXTERNAL_DATABASES_ENABLED=true
export MODULES_MCP_ENABLED=true
export SQL_MCP_PROFILE=14330-v1
```

- **Usar el túnel existente.** Omití `EXTERNAL_DB_TUNNELS`. Una lista vacía pide retirar todos los túneles y se rechaza si el perfil todavía necesita uno. Una lista nueva reemplaza el conjunto administrado. Para cambiar el destino del puerto seleccionado prepará antes otro perfil con su certificado.
- **Conservar.** Mantené ambos módulos en `true` y omití `SQL_MCP_PROFILE`. Para cambiar configuración, credencial o certificado, cargá otra versión completa y seleccioná ese perfil. Guardá los secretos anteriores mientras una revisión autorizada pueda necesitarlos. No reutilices una versión rotando sus valores por detrás.
- **Verificar.** Confirmá una única entrada en la API, una sola instancia de DAB en la réplica y el mismo cliente del túnel. El puerto privado de DAB es `http://127.0.0.1:8090/mcp`. Una réplica lista o una lista de herramientas no prueban que SQL esté disponible. Desde un consumidor autorizado en esa réplica, verificá una lectura y un agregado con resultado completo y sin `isError`. Compará con SQL. En laboratorio probá la caída y el regreso del túnel sin afectar a la API.
- **Diagnosticar.** DAB 2.1.7 necesita SQL al arrancar. Si el proceso termina, el contenedor espera 2, 4, 8, 16, 32 y luego 60 segundos entre arranques. Con el proceso activo no hay un sondeo de SQL. Una falla permanente de configuración también se reintenta. Si persiste, retiralo y verificá el perfil antes de volver a activar.
- **Revertir.** Elegí el perfil anterior solo si sigue autorizado. Para retirar únicamente DAB, conservá los dos módulos encendidos, omití `EXTERNAL_DB_TUNNELS` y pasá `SQL_MCP_PROFILE=off`. Se retiran el contenedor y su volumen. Los secretos siguen en la instalación. Apagar MCP también retira DAB. Apagar Bases externas retira además sus túneles administrados.

## Prueba local sin despliegue

Para comprobar la API con SQL real en un laboratorio, usá una base **exclusivamente sintética**. Prepará una entidad de lectura `Products` con clave `Id`, campos `Name` e `InternalNote` y una fila cuyo nombre sea `Synthetic-AB352`. Publicá DAB 2.1.7 únicamente en el loopback del equipo de prueba, puerto 8090. Confirmá que el puerto pertenece a ese laboratorio. Ejecutá la clase `ArquitecturaBase.Api.IntegrationTests.Modules.Mcp.McpAuthorizationTests` con `AB352_SYNTHETIC_DAB=1` en el proceso de prueba. El canje autorizado de Gestión debe respetar la selección explícita del nombre y excluir la columna interna. Sin esa variable la suite prueba las autorizaciones con PostgreSQL y usa dobles para el salto privado. Desarmá los contenedores de laboratorio al terminar.

Desde la raíz del backend, con Python 3 y Bash. El segundo comando usa un doble de Azure CLI.

```bash
python3 tests/ArquitecturaBase.ArchitectureTests/test_sql_mcp_sidecar.py
bash tests/ArquitecturaBase.ArchitectureTests/sql-mcp-deployment-script.test.sh
```
