# Probar SQL MCP Server con cinco clientes ficticios

El laboratorio funciona en Windows con PowerShell 7.6, .NET 10 y Docker Desktop en modo Linux. Se ejecuta desde la raíz de ArquitecturaBase. Cada ejecución con `-Fixture` inicia un SQL Server de desarrollo, crea la base ficticia y la descarta al terminar. No necesita Aspire, túnel ni acceso a una base comercial.

## 1. Controles sin red

```powershell
./harnesses/sql-mcp/run.ps1 -SelfTest
```

Debe mostrar `SelfTest OK`. Verifica qué solicitudes y resultados se admiten. Rechaza filtros de texto, operaciones distintas de conteo, sustitución del destino, múltiples solicitudes, resultados parciales, duplicados y totales que se presentan como una zona. Ensaya una aclaración sin importe para ventas en dos monedas.

## 2. SQL Server y DAB sin IA

Instalá la herramienta una sola vez si falta. La carpeta de herramientas está excluida de Git.

```powershell
dotnet tool install Microsoft.DataApiBuilder --version 2.1.7 --tool-path .test-artifacts/sql-mcp/tools
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- pwsh -NoProfile -File harnesses/sql-mcp/run.ps1 -Fixture
```

Este modo usa la imagen `mcr.microsoft.com/mssql/server:2022-latest` con la edición Developer y `ACCEPT_EULA=Y`. Usalo en un entorno de desarrollo con licencia aceptada. Si la imagen falta, Docker la descarga. La prueba verifica los resultados de DAB contra SQL y contra las expectativas de [cases.json](cases.json).

| Caso | Resultado esperado |
|---|---|
| Total | 5 clientes, incluido uno sin zona |
| Zona 3 | 2 clientes |
| Vendedor 15 | 0 clientes |
| Vendedor 0 | 1 cliente |

El operador recibe un resumen por caso. Un rechazo, un error o un resultado incompleto deben impedir la aprobación. Los controles de movimientos comprueban por SQL el conjunto ficticio y sus límites. No se exponen los movimientos al modelo.

## 3. Prueba optativa con OpenAI

Requiere la base de configuración local de desarrollo `appdb` en el puerto 5433, una conexión OpenAI habilitada en ArquitecturaBase y los secretos locales de la API. El cliente reutiliza el lector, el protector y el adaptador de la aplicación. Solo lee la conexión guardada. No ejecuta migraciones ni inicia los servicios de la aplicación.

```powershell
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet build harnesses/sql-mcp/SqlMcp.csproj
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- pwsh -NoProfile -File harnesses/sql-mcp/run.ps1 -Fixture -OpenAI
```

El segundo comando consume hasta seis solicitudes de OpenAI. Cada una recibe solo una pregunta ficticia y las definiciones de dos funciones, contar y solicitar aclaración. No recibe ejemplos, historia previa, filas, resultados de SQL ni respuestas esperadas. Las cuatro primeras deben coincidir con los controles. Las dos preguntas comerciales requieren aclaración sin cifra. Una falla de proveedor no es una aclaración.

Para probar una sola pregunta, usá texto ficticio. El argumento puede quedar en el historial de la terminal y en el registro del carril.

```powershell
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- pwsh -NoProfile -File harnesses/sql-mcp/run.ps1 -Fixture -OpenAI -Pregunta "¿Cuántos clientes tiene el vendedor 7?"
```

Se espera un conteo de 2 con el filtro `Vendedor eq 7`. Verificá el filtro impreso. En una pregunta libre el laboratorio no sabe qué quiso decir la persona. La respuesta es la lectura validada de DAB, sin una segunda generación del modelo.

## Qué se prueba

1. El [script SQL](fixture.sql) crea una tabla con una columna ficticia `Privado`. La cuenta de DAB solo recibe SELECT sobre una vista con tres columnas. Los permisos de la tabla base quedan cerrados. Las claves se generan por ejecución y se pasan al proceso que las usa. Los administradores locales de Docker pueden inspeccionar el contenedor mientras vive.
2. La [configuración](dab-config.json) publica únicamente la vista, sin relaciones, con operaciones de lectura y telemetría desactivada. Se verifica la versión y el esquema de las tres herramientas nativas antes de usar el adaptador. El modelo solo propone un conteo o una aclaración. El adaptador fija la entidad y construye la igualdad a partir de un campo aprobado y un entero.
3. DAB corre como subproceso local por stdio y rol simulado, con espera limitada. La conexión SQL usa un puerto aleatorio de loopback y acepta el certificado del contenedor **solo para esta base descartable**. No apuntar este arnés a otra base. Al salir se cierran el proceso y el contenedor.
4. El piloto no habilita Inicio ni valida autenticación de producción. Para el ensayo exploratorio con el catálogo nativo completo, consultá la [receta independiente](../../docs/guides/probar-sql-mcp-server.md).
