# Preguntas en lenguaje natural sobre SQL Server con Microsoft DAB

Prueba exploratoria del 16/12/2026. [Pedido para evaluar el caso multitenant](2026-12-16-prompt-evaluar-sql-mcp-multitenant.md).

**El asistente pudo contar clientes y resolver un filtro sin consultas predefinidas. También presentó el total general como si correspondiera a un subconjunto.** Una ejecución SQL correcta no alcanza para dar por válida la respuesta.

## Resultados

Con Qwen3.5-2B y los cuatro nombres físicos de columna publicados en `fields`, sin descripciones, se observaron estos resultados. Cada fila corresponde a una conversación independiente.

| Pregunta literal | Qué hizo el modelo | Verificación |
|---|---|---|
| ¿Cuántos clientes tenemos? | Pidió el listado de entidades y después `count` sobre Clientes. | Correcta. El conteo coincidió con las filas y con los códigos distintos. |
| ¿Cuántos clientes tenemos en la zona 3? | DAB rechazó `zona = 3`. El modelo pidió los campos y se corrigió a `zona eq 3`. | Correcta sin intervención del operador. |
| ¿Cuántos clientes activos tenemos? | Solicitó el conteo sin filtro y contestó con el total general. | Incorrecta para el pedido. El control independiente aplicó el código de activo conocido por el operador. |
| ¿Cuántos clientes hay por zona? | Agrupó por `zona` y agregó un total general al redactar. | Parcial. Todos los grupos, incluido el grupo sin zona, coincidieron con SQL. Confundió la cantidad de la zona más numerosa con el total. |
| ¿Cuántos clientes tiene el vendedor 15? | Llegó a ver `viajante`, pero pidió `count(*)` sin filtro y atribuyó el total al vendedor. | Incorrecta. El control para ese vendedor no encontró filas. |

**Qué cambia al omitir los nombres.** Se repitieron las cinco preguntas con el mismo Qwen3.5-2B, retirando solo la sección `entities.Clientes.fields` y conservando la lista de permisos. Esta vez `describe_entities` devolvió `fields: []`. El total salió bien. En la consulta de zona 3, el modelo repitió el descubrimiento sin poder corregir el filtro. Para activos y vendedor volvió a omitir el filtro. Para agrupar acertó el nombre `zona` y obtuvo los grupos correctos, pero escribió dos totales distintos, ambos incorrectos. Fue una ejecución por variante. Estos resultados describen el comportamiento observado con este modelo.

**Por qué importa.** En la prueba con nombres, el cliente envió a DAB los mismos argumentos para «clientes» y «clientes activos». En ambos casos la respuesta de la herramienta fue correcta para lo que se le pidió. Para una prueba de producto conviene mostrar los filtros efectivamente aplicados, pedir aclaración ante códigos desconocidos y verificar totales con la fuente. El caso de vendedor muestra que conocer los nombres físicos tampoco asegura que el modelo use el campo correcto.

**Exploración inicial.** Qwen3-4B recibió el esquema de las herramientas y la tabla sin metadatos descriptivos. El modelo pidió solo nombres de entidades. El conteo llegó a DAB con argumentos opcionales incompatibles con la operación, entre ellos `first` y `having` sin agrupación. Tras cuatro rechazos, DAB devolvió el total correcto en la sexta ronda, incluida la de descubrimiento. El cliente cortó antes de obtener una respuesta en lenguaje natural. Para la zona 3 el modelo intentó usar `zone` dos veces y no contestó la cantidad. Se interrumpió esa corrida durante la tercera pregunta. Se excluyen los casos incompletos.

## Qué se probó

Se probó si un modelo podía contestar preguntas nuevas sobre una tabla real sin que el equipo escribiera SQL por pregunta, ejemplos, sinónimos, instrucciones de negocio ni una definición de cliente activo. Los conteos de control se hicieron por separado y quedaron fuera del contexto del modelo. Se omiten datos de la instalación, cantidades de negocio, credenciales y filas.

```text
Persona ↔ modelo local ↔ cliente MCP de prueba ↔ DAB ↔ túnel ↔ SQL Server
```

El cliente pasó al modelo las definiciones recibidas de `tools/list`. El modelo eligió las llamadas y argumentos. El cliente los transmitió por MCP y devolvió los resultados al modelo. El servidor generó el SQL. Las descripciones nativas de las herramientas de Microsoft sí incluyen instrucciones técnicas de uso.

## Condiciones para repetir la prueba

1. Usar un entorno aislado con SQL Server de solo lectura, una tabla con una fila por cliente y clave primaria, y controles conocidos. En la prueba real se verificaron el túnel, el certificado fijado y los permisos efectivos con el conector del proyecto. Mantener la cadena de conexión en una variable de entorno del proceso.
2. Instalar `Microsoft.DataApiBuilder` 2.1.7 con `dotnet tool install Microsoft.DataApiBuilder --version 2.1.7 --tool-path ./tools`. Inicializar DAB para `mssql` con una referencia a la variable de entorno. Autorizar únicamente lectura de la entidad `Clientes` para el rol local `reader`. Limitar los campos a `numero`, `zona`, `viajante` y `motivo_baja`. Prescindir de nombres, teléfonos y documentos.
3. Desactivar REST, GraphQL, telemetría, escritura y ejecución de procedimientos. Iniciar `dab start --mcp-stdio role:reader` solo en el laboratorio. Verificar `initialize` y `tools/list`. Las herramientas ofrecidas fueron `describe_entities`, `aggregate_records` y `read_records`. El cliente limitó las lecturas de filas a pedidos explícitos de hasta diez registros.
4. Usar llama.cpp b13399 en loopback, con autenticación efímera, cuantización Q4_K_M, contexto de 8192 tokens, temperatura 0, semilla 42, razonamiento desactivado y máximo de 350 tokens por generación. Iniciar un historial nuevo por pregunta. Conservar los errores que devuelve DAB sin corregir argumentos a mano.
5. Con Qwen3.5-2B permitir hasta siete rondas y frenar al tercer intento idéntico. Probar las cinco preguntas primero con los cuatro nombres de campo en `entities.Clientes.fields` y después sin esa propiedad. En ambas corridas mantener los permisos de columna. El cliente pasó los resultados de las herramientas a la conversación de la pregunta correspondiente.
6. Verificar por separado el total de filas, los códigos distintos, los filtros y las agrupaciones. Evaluar tanto el resultado de la herramienta como la respuesta final. Si falta una regla de negocio, distinguir una aclaración de una suposición que acertó de casualidad.

## Alcance

Se seleccionó una tabla de antemano. La prueba no mide descubrimiento automático de toda la base, selección entre entidades, cruces ni aislamiento entre empresas. El rol de stdio pertenece al laboratorio. No se desplegó DAB ni se conectó a Inicio o WhatsApp.

El cliente de [Conexiones MCP](../features/mcp.md) del proyecto usa HTTPS público, parámetros simples y una sola tanda externa. Los esquemas observados contienen arreglos y objetos, y descubrir primero y consultar después requiere dos llamadas dependientes. La verificación de lectura usó el conector de [Bases externas](../features/bases-externas.md). El commit `9b62ccf71` retiró el lector interno de consultas del asistente durante esta evaluación. Los resultados provienen de DAB por stdio y un cliente temporal independiente.

Referencias de Microsoft sobre [SQL MCP Server](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/overview) y [parámetros de las herramientas](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/data-manipulation-language-tools).
